using FluentAssertions;
using Iris.Contracts.Templates.Models;

namespace Iris.Components.Test.Templates;

public class TemplateTests
{
    [Fact(DisplayName = "Formatted JSON follows an edit made after it was first read")]
    public void Formatted_json_follows_edits()
    {
        var template = new Template { Json = """{"a":1}""" };
        template.FormattedJson.Should().Contain("\"a\": 1");

        template.Json = """{"b":2}""";

        template.FormattedJson.Should().Contain("\"b\": 2").And.NotContain("\"a\"");
    }
}
