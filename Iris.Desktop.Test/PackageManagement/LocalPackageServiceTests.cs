using System.Reflection;
using System.Reflection.Emit;
using FluentAssertions;
using Iris.Assemblies;
using Iris.Assemblies.Messages;
using Iris.Components.PackageManagement;
using Iris.Desktop.PackageManagement;
using Microsoft.Extensions.Logging.Abstractions;
using Mythetech.Framework.Infrastructure.MessageBus;
using NSubstitute;

namespace Iris.Desktop.Test.PackageManagement;

public sealed class LocalPackageServiceTests : IDisposable
{
    private readonly TempDatabase _database = new();
    private readonly string _directory = Directory.CreateTempSubdirectory("iris-packages-").FullName;

    private readonly IMessageBus _bus = Substitute.For<IMessageBus>();

    private PackageRepository Repository => new(_database.Context, NullLogger<PackageRepository>.Instance);

    private LocalPackageService CreateService() => new(
        new AssemblyLoader(NullLogger<AssemblyLoader>.Instance), new AssemblySettings(), Repository, _bus);

    [Theory(DisplayName = "A rebuilt package with a new version takes the place of the old one")]
    [InlineData("Orders.dll", "Orders.dll")]
    [InlineData("v1/Orders.dll", "v2/Orders.dll")]
    public async Task New_version_replaces_the_old_one(string firstFile, string secondFile)
    {
        using var service = CreateService();

        await service.UploadAssemblyAsync(EmitVersion(firstFile, "1.0.0.0"));
        var rebuilt = EmitVersion(secondFile, "2.0.0.0");
        await service.UploadAssemblyAsync(rebuilt);

        service.GetLoadedTypes().Should().ContainSingle()
            .Which.Assembly.GetName().Version.Should().Be(new Version(2, 0, 0, 0));
        Repository.GetAll().Should().ContainSingle().Which.FilePath.Should().Be(rebuilt);
        await _bus.Received(1).PublishAsync(Arg.Is<AssemblyUnloaded>(m => m.FullName.Contains("Version=1.0.0.0")));
    }

    [Fact(DisplayName = "Packages with different names are kept side by side")]
    public async Task Other_packages_stay_loaded()
    {
        using var service = CreateService();

        await service.UploadAssemblyAsync(EmitVersion("Orders.dll", "1.0.0.0"));
        await service.UploadAssemblyAsync(EmitVersion("Billing.dll", "1.0.0.0"));

        service.GetLoadedTypes().Should().HaveCount(2);
        Repository.GetAll().Should().HaveCount(2);
    }

    private string EmitVersion(string file, string version)
    {
        var path = Path.Combine(_directory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var name = Path.GetFileNameWithoutExtension(file);
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = new Version(version) }, typeof(object).Assembly);
        assembly.DefineDynamicModule(name).DefineType($"{name}.Placed", TypeAttributes.Public).CreateType();
        assembly.Save(path);
        return path;
    }

    [Fact(DisplayName = "An internal type with a missing dependency does not hide the types that loaded")]
    public async Task Missing_dependency_keeps_the_other_types()
    {
        using var service = CreateService();

        var upload = await service.UploadAssemblyAsync(EmitContracts());

        upload.Error.Should().BeFalse();
        service.GetLoadedTypes().Select(t => t.Name).Should().Equal("OrderPlaced");
    }

    // The dependency is never written to disk, so only the internal type fails to load.
    private string EmitContracts()
    {
        var dependency = new PersistedAssemblyBuilder(new AssemblyName("Emitted.Missing"), typeof(object).Assembly);
        var handlerBase = dependency.DefineDynamicModule("Emitted.Missing").DefineType("Emitted.Missing.Handler", TypeAttributes.Public);
        handlerBase.CreateType();

        var contracts = new PersistedAssemblyBuilder(new AssemblyName("Emitted.Contracts"), typeof(object).Assembly);
        var module = contracts.DefineDynamicModule("Emitted.Contracts");
        module.DefineType("Emitted.Contracts.OrderPlaced", TypeAttributes.Public).CreateType();
        module.DefineType("Emitted.Contracts.OrderHandler", TypeAttributes.NotPublic, handlerBase).CreateType();

        var path = Path.Combine(_directory, "Emitted.Contracts.dll");
        contracts.Save(path);
        return path;
    }

    public void Dispose()
    {
        _database.Dispose();
        Directory.Delete(_directory, recursive: true);
    }
}
