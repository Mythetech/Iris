using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Iris.Components.Test.Infrastructure;

/// <summary>
/// Shows its content until it is told not to, as a page the user leaves does.
/// </summary>
internal sealed class RemovableContent : ComponentBase
{
    [Parameter] public RenderFragment? ChildContent { get; set; }

    [Parameter] public bool Shown { get; set; } = true;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (Shown)
            builder.AddContent(0, ChildContent);
    }
}
