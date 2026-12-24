using System.Diagnostics;
using Bunit;
using FluentAssertions;
using Iris.Components.Messaging;
using Iris.Components.Shared;
using Iris.Components.Test.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Mythetech.Editor;
using Mythetech.Editor.Core;
using NSubstitute;

namespace Iris.Components.Test.Messaging;

public class MessageEditorTests : IrisTestContext
{
    private const string Start = "{\n\n}";

    private readonly IJsApiService _browser = Substitute.For<IJsApiService>();
    private readonly BunitJSInterop _view;

    public MessageEditorTests()
    {
        _view = AddEditor();
        Services.AddSingleton(_browser);
        AddPopoverProvider();
    }

    private static EditorDocument Document(IRenderedComponent<MessageEditor> cut) =>
        cut.FindComponent<MtCodeEditor>().Instance.Document!;

    private static Task ClickAsync(IRenderedComponent<MessageEditor> cut, string title) =>
        cut.InvokeAsync(() => cut.FindComponents<IconButton>()
            .Single(b => b.Instance.Title == title).Instance.ButtonClicked.InvokeAsync());

    // What a document holds changes without a render, which is all bUnit's own waiting goes by.
    private static async Task EventuallyAsync(Action assertion)
    {
        for (var waited = Stopwatch.StartNew(); ; await Task.Delay(20))
        {
            try
            {
                assertion();
                return;
            }
            catch (Exception) when (waited.Elapsed < TimeSpan.FromSeconds(15))
            {
            }
        }
    }

    [Fact(DisplayName = "The editor starts with an empty object to fill in")]
    public async Task Starts_with_an_empty_object()
    {
        var cut = Render<MessageEditor>();

        Document(cut).Text.Should().Be(Start);
        (await cut.Instance.GetTextAsync()).Should().Be(Start);
    }

    [Fact(DisplayName = "Text put in the editor is indented, with its characters readable")]
    public async Task Loaded_text_is_indented()
    {
        var cut = Render<MessageEditor>();

        await cut.Instance.SetTextAsync("""{"name":"Zo\u00eb \u003cb\u003e","total":1.50}""");

        Document(cut).Text.Should().Be("{\n  \"name\": \"Zoë <b>\",\n  \"total\": 1.50\n}");
    }

    [Theory(DisplayName = "Text that can't be read as JSON leaves the message as it is")]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("{not json")]
    [InlineData("""{"half a character": "\ud800"}""")]
    public async Task Text_that_is_not_json_is_ignored(string? text)
    {
        var cut = Render<MessageEditor>();

        await cut.Instance.SetTextAsync(text);

        Document(cut).Text.Should().Be(Start);
    }

    [Fact(DisplayName = "Text with half a character leaves the message as it is")]
    public async Task Half_a_character_is_ignored()
    {
        var cut = Render<MessageEditor>();

        await cut.Instance.SetTextAsync($$"""{"half": "{{(char)0xD800}}"}""");

        Document(cut).Text.Should().Be(Start);
    }

    [Fact(DisplayName = "Messages that were replaced are closed, and the one on screen is not")]
    public async Task Replaced_messages_are_closed()
    {
        var cut = Render<MessageEditor>();
        var first = Document(cut);

        await cut.Instance.SetTextAsync("""{"a":1}""");
        var second = Document(cut);
        await cut.Instance.SetTextAsync("[]");

        await EventuallyAsync(() => (first.IsClosed, second.IsClosed).Should().Be((true, true)));
        Document(cut).Text.Should().Be("[]");
        Document(cut).IsClosed.Should().BeFalse();
    }

    [Fact(DisplayName = "The message is closed with the editor")]
    public async Task Message_is_closed_with_the_editor()
    {
        var page = Render<RemovableContent>(p => p.AddChildContent<MessageEditor>());
        var document = page.FindComponent<MtCodeEditor>().Instance.Document!;

        page.Render(p => p.Add(x => x.Shown, false));

        await EventuallyAsync(() => document.IsClosed.Should().BeTrue());
    }

    [Fact(DisplayName = "Typing still on its way from the page is waited for")]
    public async Task Late_typing_is_read()
    {
        var typing = _view.Setup<int>("flush", _ => true);
        var cut = Render<MessageEditor>();

        var read = cut.Instance.GetTextAsync();
        Document(cut).ReplaceAll("typing", "[1]");
        typing.SetResult(1);

        (await read).Should().Be("[1]");
    }

    [Fact(DisplayName = "What was typed is what is read, copied and saved")]
    public async Task Typed_text_is_used_everywhere()
    {
        const string typed = """{"typed": true}""";
        string? saved = null;
        var cut = Render<MessageEditor>(p => p.Add(x => x.OnTemplateSaved, json => saved = json));
        Document(cut).ReplaceAll("typing", typed);

        await ClickAsync(cut, "Copy to Clipboard");
        await ClickAsync(cut, "Save As Template");

        (await cut.Instance.GetTextAsync()).Should().Be(typed);
        await _browser.Received(1).CopyToClipboardAsync(typed);
        saved.Should().Be(typed);
    }

    [Fact(DisplayName = "A problem in the message is marked, in loaded text too")]
    public async Task Problems_are_marked()
    {
        var cut = Render<MessageEditor>();
        await cut.Instance.SetTextAsync("""{"a":1}""");

        Document(cut).ReplaceAll("typing", """{"a":}""");

        await EventuallyAsync(() => Document(cut).GetDiagnostics().Values.SelectMany(d => d.Items).Should().ContainSingle());
    }

    [Theory(DisplayName = "Formatting a message with a syntax error says why nothing changed")]
    [InlineData("""{"a": }""", 1)]
    [InlineData("""{"a": 1}""", 0)]
    public async Task Formatting_broken_json_says_why(string text, int warnings)
    {
        var cut = Render<MessageEditor>();
        Document(cut).ReplaceAll("typing", text);

        await ClickAsync(cut, "Format Json");

        cut.Services.GetRequiredService<ISnackbar>().ShownSnackbars
            .Count(s => s.Severity == Severity.Warning).Should().Be(warnings);
    }
}
