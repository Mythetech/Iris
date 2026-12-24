using FluentAssertions;
using Iris.Components.Messaging;
using Mythetech.Editor.Core;

namespace Iris.Components.Test.Messaging;

public class MessageJsonTests
{
    private static async Task<IReadOnlyList<Diagnostic>> CheckAsync(string text)
    {
        using var document = new EditorDocument(text);
        return await new MessageJson().GetDiagnosticsAsync(document.Snapshot(), CancellationToken.None);
    }

    [Theory(DisplayName = "A message a consumer can parse has nothing marked")]
    [InlineData("""{"id": 1, "tags": ["a", "b"], "note": "a, // b"}""")]
    [InlineData("""{"a": "],}"}""")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    public async Task Valid_json_is_left_alone(string text)
    {
        (await CheckAsync(text)).Should().BeEmpty();
    }

    [Theory(DisplayName = "An empty message has nothing marked")]
    [InlineData("")]
    [InlineData(" \n ")]
    public async Task An_empty_message_is_left_alone(string text)
    {
        (await CheckAsync(text)).Should().BeEmpty();
    }

    [Fact(DisplayName = "A syntax error is marked where it is")]
    public async Task A_syntax_error_is_marked()
    {
        var error = (await CheckAsync("""{"a": }""")).Should().ContainSingle().Subject;

        error.Severity.Should().Be(DiagnosticSeverity.Error);
        error.From.Should().Be(6);
    }

    [Theory(DisplayName = "A comma after the last item is marked")]
    [InlineData("""{"a": 1,}""", 7)]
    [InlineData("""{"a": [1, 2 , ]}""", 12)]
    [InlineData("""{"é": "😀",}""", 10)]
    public async Task A_trailing_comma_is_marked(string text, int at)
    {
        var error = (await CheckAsync(text)).Should().ContainSingle().Subject;

        (error.From, error.To).Should().Be((at, at + 1));
        error.Severity.Should().Be(DiagnosticSeverity.Error);
        error.Message.Should().Contain("comma");
    }

    [Theory(DisplayName = "A comment is marked")]
    [InlineData("{\n  // note\n  \"a\": 1\n}", "// note")]
    [InlineData("""{"é": /* why */ 1}""", "/* why */")]
    [InlineData("""{"a": 1} // end""", "// end")]
    public async Task A_comment_is_marked(string text, string comment)
    {
        var error = (await CheckAsync(text)).Should().ContainSingle().Subject;

        text[error.From..error.To].Should().Be(comment);
        error.Severity.Should().Be(DiagnosticSeverity.Error);
        error.Message.Should().Contain("omment");
    }

    [Fact(DisplayName = "Only the first problem is marked")]
    public async Task Only_the_first_problem_is_marked()
    {
        var error = (await CheckAsync("""{"a": [1,], /* b */ "c": 1,}""")).Should().ContainSingle().Subject;

        error.From.Should().Be(8);
    }

    [Theory(DisplayName = "Only a syntax error keeps a message from being formatted")]
    [InlineData("""{"a": }""", true)]
    [InlineData("""{"a": 1,} // end""", false)]
    [InlineData("", false)]
    public async Task Only_a_syntax_error_blocks_formatting(string text, bool blocked)
    {
        using var document = new EditorDocument(text);

        (await MessageJson.HasSyntaxErrorAsync(document.Snapshot(), CancellationToken.None)).Should().Be(blocked);
    }
}
