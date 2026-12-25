using Bunit;
using FluentAssertions;
using Iris.Components.Shared.JsonTreeView;
using Xunit;

namespace Iris.Components.Test.Shared;

public class JsonTreeViewTests : IrisTestContext
{
    [Fact(DisplayName = "Re-parses when the parent hands it different JSON")]
    public void Reparses_on_a_new_json_parameter()
    {
        // The tree parsed only in OnInitialized. Blazor reuses a component instance when
        // the same position in the render tree gets new parameters, so the message list in
        // MessageReaderDialog showed the first batch's bodies after every later read.
        var cut = Render<JsonTreeView>(p => p.Add(x => x.Json, """{"orderId":"first"}"""));

        cut.Markup.Should().Contain("first");

        cut.Render(p => p.Add(x => x.Json, """{"orderId":"second"}"""));

        cut.Markup.Should().Contain("second").And.NotContain("first");
    }

    private IReadOnlyList<(string Key, string Value)> Rows(string json) =>
        Render<JsonTreeView>(p => p.Add(x => x.Json, json))
            .FindComponents<JsonTreeViewItem>()
            .Select(i => (i.Instance.Key, i.Instance.Value))
            .ToList();

    [Theory(DisplayName = "A value is shown as it is written in the JSON")]
    [InlineData("9007199254740993")]
    [InlineData("4294967296")]
    [InlineData("0.1234567890123456789")]
    [InlineData("1.50")]
    [InlineData("1e300")]
    [InlineData("true")]
    public void Values_are_shown_as_written(string value)
    {
        Rows($$"""{"a":{{value}}}""").Should().Equal(("a", value));
        Rows($$"""{"a":[{{value}}]}""").Should().Equal(("a", "Array 1"), ("0", value));
    }

    [Theory(DisplayName = "Text is shown as it was sent, whatever it looks like")]
    [InlineData("2024-07-05T08:43:12.373729-04:00")]
    [InlineData("1/2/2024")]
    [InlineData("Object moved to here")]
    [InlineData("null")]
    public void Text_is_not_reformatted(string text)
    {
        var cut = Render<JsonTreeView>(p => p.Add(x => x.Json, $$"""{"a":"{{text}}"}"""));

        cut.Find(".mud-text-secondary").TextContent.Should().Be(text);
    }

    [Fact(DisplayName = "Every item of an array is shown, whatever its type")]
    public void Array_items_are_all_shown()
    {
        Rows("""{"a":[1,"x",false,null,[2],{"b":3},[],{}]}""").Should().Equal(
            ("a", "Array 8"), ("0", "1"), ("1", "x"), ("2", "false"), ("3", "null"),
            ("4", "Array 1"), ("0", "2"),
            ("5", "Object 1"), ("b", "3"),
            ("6", "Array Empty"), ("7", "Object Empty"));
    }

    [Fact(DisplayName = "A body that is an array is shown")]
    public void Root_array_is_shown() =>
        Rows("""[1,{"a":2}]""").Should().Equal(("0", "1"), ("1", "Object 1"), ("a", "2"));

    [Fact(DisplayName = "A repeated property is shown each time")]
    public void Repeated_property_is_shown() =>
        Rows("""{"a":1,"a":2}""").Should().Equal(("a", "1"), ("a", "2"));

    [Fact(DisplayName = "Text that is not JSON is shown as it is")]
    public void Text_that_is_not_json_is_shown() =>
        Render<JsonTreeView>(p => p.Add(x => x.Json, "plain <text>")).Markup.Should().Contain("plain &lt;text&gt;");

    [Theory(DisplayName = "Text cut off inside an emoji is shown escaped instead of failing")]
    [InlineData("""{"a":"x\ud83d"}""", "a", "\"x\\ud83d\"")]
    [InlineData("""{"x\ud83d":"b"}""", "x\\ud83d", "b")]
    public void Broken_text_is_shown_raw(string json, string key, string value) =>
        Rows(json).Should().Equal((key, value));
}
