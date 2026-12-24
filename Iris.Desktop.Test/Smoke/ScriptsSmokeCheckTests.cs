using FluentAssertions;
using Iris.Desktop.Smoke;
using Microsoft.JSInterop;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Iris.Desktop.Test.Smoke;

public class ScriptsSmokeCheckTests
{
    private readonly IJSRuntime _js = Substitute.For<IJSRuntime>();

    public ScriptsSmokeCheckTests()
    {
        _js.InvokeAsync<IJSObjectReference>("import", Arg.Any<CancellationToken>(), Arg.Any<object?[]?>())
            .Returns(Substitute.For<IJSObjectReference>());
        _js.InvokeAsync<string[]>("irisSmoke.missingChartScripts", Arg.Any<CancellationToken>(), Arg.Any<object?[]?>())
            .Returns([]);
    }

    private Func<Task> Running => () => new ScriptsSmokeCheck(_js).RunAsync(CancellationToken.None);

    [Fact(DisplayName = "Passes when the editor and the charts load")]
    public async Task Everything_loads()
    {
        await Running.Should().NotThrowAsync();
    }

    [Fact(DisplayName = "Fails when the editor's module does not import")]
    public async Task The_editor_is_missing()
    {
        _js.InvokeAsync<IJSObjectReference>("import", Arg.Any<CancellationToken>(), Arg.Any<object?[]?>())
            .ThrowsAsync(new JSException("Importing a module script failed."));

        await Running.Should().ThrowAsync<InvalidOperationException>().WithMessage("*editor*");
    }

    [Fact(DisplayName = "Fails and names the chart scripts that are missing")]
    public async Task A_chart_script_is_missing()
    {
        _js.InvokeAsync<string[]>("irisSmoke.missingChartScripts", Arg.Any<CancellationToken>(), Arg.Any<object?[]?>())
            .Returns(["chart.js"]);

        await Running.Should().ThrowAsync<InvalidOperationException>().WithMessage("*chart.js*");
    }
}
