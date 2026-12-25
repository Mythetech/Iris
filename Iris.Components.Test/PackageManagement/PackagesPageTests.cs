using Bunit;
using FluentAssertions;
using Iris.Components.PackageManagement;
using Iris.Contracts.Assemblies.Models;
using Iris.Contracts.Results;
using Microsoft.Extensions.DependencyInjection;
using Mythetech.Framework.Infrastructure.Files;
using NSubstitute;
using Xunit;

namespace Iris.Components.Test.PackageManagement;

public class PackagesPageTests : IrisTestContext
{
    private readonly IPackageService _packages = Substitute.For<IPackageService>();
    private readonly IFileOpenService _files = Substitute.For<IFileOpenService>();

    public PackagesPageTests()
    {
        Services.AddSingleton(_packages);
        Services.AddSingleton(_files);

        AddPopoverProvider();
    }

    private static AssemblyData Uploaded(string version = "1.0.0.0") => new()
    {
        Name = "Contracts",
        Version = version,
        FullyQualifiedName = $"Contracts, Version={version}",
        ExportedTypes = [new TypeData { Name = "OrderPlaced", FullyQualifiedName = "Contracts.OrderPlaced" }],
    };

    [Fact(DisplayName = "An upload that lands before the initial load still shows up")]
    public async Task Upload_before_the_first_load_completes()
    {
        // Assemblies and Types are only assigned in OnInitializedAsync, so an upload that
        // finished first threw NullReferenceException out of the upload handler and the
        // package silently never appeared.
        var firstLoad = new TaskCompletionSource<List<AssemblyData>>();
        _packages.GetLoadedAssembliesAsync().Returns(firstLoad.Task);

        _files.OpenFileAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<FileFilter[]?>())
            .Returns(["/tmp/Contracts.dll"]);
        _packages.UploadAssemblyAsync(Arg.Any<string>())
            .Returns(new Success<AssemblyData>(Uploaded()));

        var cut = Render<Packages>();

        await cut.Find("button").ClickAsync(new());

        cut.Markup.Should().Contain("Contracts");

        firstLoad.SetResult([]);
    }

    [Fact(DisplayName = "Uploading a new version of a package lists it once")]
    public async Task New_version_takes_the_old_ones_row()
    {
        _packages.GetLoadedAssembliesAsync().Returns([Uploaded()]);
        _files.OpenFileAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<FileFilter[]?>())
            .Returns(["/tmp/Contracts.dll"]);
        _packages.UploadAssemblyAsync(Arg.Any<string>())
            .Returns(new Success<AssemblyData>(Uploaded("2.0.0.0")));

        var cut = Render<Packages>();
        await cut.Find("button").ClickAsync(new());

        cut.FindComponent<PackageTreeView>().Instance.Assemblies.Should().ContainSingle()
            .Which.Version.Should().Be("2.0.0.0");
    }

    [Fact(DisplayName = "The page says that a package's code can run")]
    public void Says_that_package_code_runs()
    {
        _packages.GetLoadedAssembliesAsync().Returns([Uploaded()]);

        Render<Packages>().Markup.Should().Contain("Iris can run code from a package");
    }
}
