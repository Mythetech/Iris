using System.Text.RegularExpressions;
using FluentAssertions;

namespace Iris.Desktop.Test.Layout;

public class IndexPageTests
{
    [Fact(DisplayName = "The app's page loads only scripts that ship with it")]
    public void Scripts_are_local()
    {
        var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"));

        var sources = Regex.Matches(page, "<script[^>]*\\ssrc=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();

        sources.Should().Contain("_framework/blazor.webview.js");
        sources.Should().NotContain(s => s.Contains("//"));
    }
}
