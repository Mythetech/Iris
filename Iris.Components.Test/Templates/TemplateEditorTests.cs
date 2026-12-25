using Bunit;
using FluentAssertions;
using Iris.Components.PackageManagement;
using Iris.Components.Templates;
using Iris.Contracts.Assemblies;
using Iris.Contracts.Templates.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Iris.Components.Test.Templates;

/// <summary>The template editor page: which template it shows, and which one Save writes.</summary>
public class TemplateEditorTests : IrisTestContext
{
    private readonly ITemplateService _service = Substitute.For<ITemplateService>();

    private readonly Template _first = new() { TemplateId = Guid.NewGuid(), Name = "First", Json = """{"a":"one"}""" };
    private readonly Template _second = new() { TemplateId = Guid.NewGuid(), Name = "Second", Json = """{"b":"two"}""" };

    public TemplateEditorTests()
    {
        _service.GetTemplatesAsync().Returns(_ => new List<Template> { _first, _second });
        Services.AddSingleton(new TemplatesState(_service, NullLogger<TemplatesState>.Instance));
        Services.AddSingleton(Substitute.For<ISampleJsonGenerator>());
        Services.AddSingleton(Substitute.For<IPackageService>());
        AddPopoverProvider();
    }

    private static async Task SaveAsync(IRenderedComponent<TemplateEditor> cut) =>
        await cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save").ClickAsync(new());

    [Fact(DisplayName = "Opening another template while the editor is open edits that template")]
    public async Task Changing_the_id_loads_the_other_template()
    {
        var cut = Render<TemplateEditor>(p => p.Add(c => c.TemplateIdParam, _first.TemplateId.ToString()));

        cut.Render(p => p.Add(c => c.TemplateIdParam, _second.TemplateId.ToString()));
        await SaveAsync(cut);

        await _service.Received(1).UpdateTemplateAsync(Arg.Is<Template>(t =>
            t.TemplateId == _second.TemplateId && t.Name == "Second" && t.Json.Contains("\"b\"")));
        _first.Json.Should().Be("""{"a":"one"}""");
    }

    [Fact(DisplayName = "Starting a new template while the editor is open clears the previous one")]
    public void Clearing_the_id_starts_an_empty_template()
    {
        var cut = Render<TemplateEditor>(p => p.Add(c => c.TemplateIdParam, _first.TemplateId.ToString()));

        cut.Render(p => p.Add(c => c.TemplateIdParam, null));

        cut.Find("pre").TextContent.Should().NotContain("\"a\"");
        cut.Find("input").GetAttribute("value").Should().Be("Untitled");
    }

    [Fact(DisplayName = "A re-render with the same id keeps unsaved edits")]
    public async Task Rendering_again_keeps_edits()
    {
        var cut = Render<TemplateEditor>(p => p.Add(c => c.TemplateIdParam, _first.TemplateId.ToString()));

        await cut.Find("input").ChangeAsync(new() { Value = "Renamed" });
        cut.Render(p => p.Add(c => c.TemplateIdParam, _first.TemplateId.ToString()));

        cut.Find("input").GetAttribute("value").Should().Be("Renamed");
    }
}
