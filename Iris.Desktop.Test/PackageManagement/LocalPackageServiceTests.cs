using System.Reflection;
using System.Reflection.Emit;
using FluentAssertions;
using Iris.Assemblies;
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

    [Fact(DisplayName = "An internal type with a missing dependency does not hide the types that loaded")]
    public async Task Missing_dependency_keeps_the_other_types()
    {
        using var service = new LocalPackageService(
            new AssemblyLoader(NullLogger<AssemblyLoader>.Instance),
            new AssemblySettings(),
            new PackageRepository(_database.Context, NullLogger<PackageRepository>.Instance),
            Substitute.For<IMessageBus>());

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
