using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Iris.Components.Messaging;
using MudBlazor;

namespace Iris.Components.Test.Messaging;

public class IrisSplitterTests : IrisTestContext
{
    // An editor in a custom element's slot loses its styles and its focus to that element's shadow root.
    [Fact(DisplayName = "Both panels sit in plain elements, where an editor works")]
    public void Panels_are_not_in_a_custom_element()
    {
        var cut = Render<IrisSplitter>(p => p
            .Add(x => x.Panel1, "<p>first</p>")
            .Add(x => x.Panel2, "<p>second</p>"));

        var panels = cut.FindAll("p");

        panels.Select(p => p.TextContent).Should().Equal("first", "second");
        panels.SelectMany(p => p.Ancestors().OfType<IElement>()).Should().NotContain(e => e.LocalName.Contains('-'));
    }

    [Theory(DisplayName = "The second panel sits beside the first unless the splitter is horizontal")]
    [InlineData(false)]
    [InlineData(true)]
    public void Panels_are_side_by_side_unless_horizontal(bool horizontal)
    {
        var cut = Render<IrisSplitter>(p => p.Add(x => x.Horizontal, horizontal));

        cut.FindComponent<MudSplitPanel>().Instance.Horizontal.Should().Be(horizontal);
    }
}
