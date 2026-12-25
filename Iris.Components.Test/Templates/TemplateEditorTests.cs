using Bunit;
using FluentAssertions;
using Iris.Components.PackageManagement;
using Iris.Components.Templates;
using Iris.Contracts.Assemblies;
using Iris.Contracts.Templates.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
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

    [Theory(DisplayName = "A template the field list can't show keeps its JSON when it is renamed")]
    [InlineData("[1,2]")]
    [InlineData("{ not json")]
    public async Task Unrepresentable_template_keeps_its_json(string json)
    {
        _first.Json = json;
        var cut = Render<TemplateEditor>(p => p.Add(c => c.TemplateIdParam, _first.TemplateId.ToString()));

        cut.Find("pre").TextContent.Should().Be(json);
        cut.FindComponents<MudAlert>().Should().ContainSingle();

        await cut.Find("input").ChangeAsync(new() { Value = "Renamed" });
        await SaveAsync(cut);

        await _service.Received(1).UpdateTemplateAsync(Arg.Is<Template>(t => t.Name == "Renamed" && t.Json == json));
    }

    [Theory(DisplayName = "Editing a loaded value keeps its type")]
    [InlineData("""{"n":12}""", "9007199254740993", "9007199254740993")]
    [InlineData("""{"n":1e300}""", "5", "5")]
    [InlineData("""{"n":"12"}""", "13", "\"13\"")]
    public async Task Edited_value_keeps_its_type(string json, string typed, string expected)
    {
        _first.Json = json;
        var cut = Render<TemplateEditor>(p => p.Add(c => c.TemplateIdParam, _first.TemplateId.ToString()));

        await cut.FindComponent<TemplateField>().Find(".mud-input-slot").ChangeAsync(new() { Value = typed });

        cut.Find("pre").TextContent.Should().Contain($"\"n\": {expected}\n".TrimEnd());
    }

    [Fact(DisplayName = "Add Field refuses the name of a field the template has")]
    public async Task Add_field_knows_the_existing_names()
    {
        var dialogs = Render<MudDialogProvider>();
        var cut = Render<TemplateEditor>(p => p.Add(c => c.TemplateIdParam, _first.TemplateId.ToString()));

        var opened = cut.FindAll("button").Single(b => b.TextContent.Contains("Add Field")).ClickAsync(new());
        await dialogs.Find("input").InputAsync(new() { Value = "a" });

        dialogs.Find("button.mud-button-filled").HasAttribute("disabled").Should().BeTrue();
        await dialogs.FindAll("button").Single(b => b.TextContent.Trim() == "Cancel").ClickAsync(new());
        await opened;
    }

    [Fact(DisplayName = "A loaded boolean is edited as a checkbox")]
    public async Task Loaded_boolean_is_a_checkbox()
    {
        _first.Json = """{"on":true}""";
        var cut = Render<TemplateEditor>(p => p.Add(c => c.TemplateIdParam, _first.TemplateId.ToString()));

        await cut.Find("input[type=checkbox]").ChangeAsync(new() { Value = false });

        cut.Find("pre").TextContent.Should().Contain("\"on\": false");
    }
}
