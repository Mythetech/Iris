using Bunit;
using FluentAssertions;
using Iris.Components.Templates;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Iris.Components.Test.Templates;

public class AddFieldDialogTests : IrisTestContext
{
    [Theory(DisplayName = "A field can only be added under a name the template doesn't have yet")]
    [InlineData("orderId", false)]
    [InlineData("OrderId", true)]
    [InlineData("total", true)]
    public async Task Taken_names_are_refused(string name, bool allowed)
    {
        AddPopoverProvider();
        var provider = Render<MudDialogProvider>();
        var parameters = new DialogParameters<AddFieldDialog> { { d => d.ExistingNames, ["orderId"] } };
        await provider.InvokeAsync(() => Services.GetRequiredService<IDialogService>().ShowAsync<AddFieldDialog>("Add Field", parameters));

        await provider.Find("input").InputAsync(new() { Value = name });

        provider.Find("button.mud-button-filled").HasAttribute("disabled").Should().Be(!allowed);
        provider.Markup.Contains("already has a field").Should().Be(!allowed);
    }
}
