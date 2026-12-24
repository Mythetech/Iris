using FluentAssertions;
using Iris.Components.Templates;
using Iris.Contracts.Templates.Models;
using Iris.Desktop.Templates;
using Microsoft.Extensions.Logging.Abstractions;

namespace Iris.Desktop.Test.Templates;

/// <summary>
/// Templates through the real state, service and database together. The service assigns the id,
/// so whatever the state holds afterwards has to be the copy that carries it.
/// </summary>
public class LocalTemplateServiceTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly TemplatesState _state;

    public LocalTemplateServiceTests()
    {
        _state = new TemplatesState(Service(), NullLogger<TemplatesState>.Instance);
    }

    public void Dispose() => _db.Dispose();

    private LocalTemplateService Service() =>
        new(new TemplateRepository(_db.Context, NullLogger<TemplateRepository>.Instance));

    private Task<List<Template>> AfterARestartAsync() => Service().GetTemplatesAsync();

    // No id, which is how the editor, Save As Template and Duplicate all create one.
    private async Task<Template> CreateAsync(string name)
    {
        await _state.CreateTemplateAsync(new Template { Name = name, Json = "{}" });
        return _state.Templates!.Single(t => t.Name == name);
    }

    [Fact(DisplayName = "A template created in this session can be edited")]
    public async Task A_new_template_can_be_edited()
    {
        var created = await CreateAsync("Order");

        created.Name = "Renamed";
        created.Json = """{"id":1}""";
        await _state.UpdateTemplateAsync(created);

        var stored = (await AfterARestartAsync()).Should().ContainSingle().Subject;
        stored.Name.Should().Be("Renamed");
        stored.Json.Should().Be("""{"id":1}""");
    }

    [Fact(DisplayName = "A template created in this session can be deleted")]
    public async Task A_new_template_can_be_deleted()
    {
        var created = await CreateAsync("Order");

        await _state.DeleteTemplateAsync(created);

        _state.Templates.Should().BeEmpty();
        (await AfterARestartAsync()).Should().BeEmpty();
    }

    [Fact(DisplayName = "Two templates created in one session are told apart by id")]
    public async Task New_templates_have_their_own_ids()
    {
        var first = await CreateAsync("First");
        var second = await CreateAsync("Second");

        first.TemplateId.Should().NotBe(Guid.Empty);
        second.TemplateId.Should().NotBe(Guid.Empty).And.NotBe(first.TemplateId);
        (await AfterARestartAsync()).Select(t => t.TemplateId)
            .Should().BeEquivalentTo([first.TemplateId, second.TemplateId]);
    }

    [Fact(DisplayName = "A duplicate can be edited without a restart")]
    public async Task A_duplicate_can_be_edited()
    {
        var copy = await _state.DuplicateTemplateAsync(await CreateAsync("Order"));

        copy.Name = "Renamed copy";
        await _state.UpdateTemplateAsync(copy);

        (await AfterARestartAsync()).Select(t => t.Name).Should().BeEquivalentTo("Order", "Renamed copy");
    }
}
