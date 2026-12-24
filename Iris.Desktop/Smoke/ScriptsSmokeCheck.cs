using Microsoft.JSInterop;
using Mythetech.Framework.Infrastructure.Smoke;

namespace Iris.Desktop.Smoke;

/// <summary>
/// Passes when the editor's module and the Chart.js scripts load in the WebView. Neither renders on the home page
/// of a fresh install: the message editor is behind a navigation and the charts need a connection. A publish
/// that drops or clobbers one of them, as the Chart.js publish layout once did, would otherwise pass the
/// smoke run and break the first time someone opened the editor or connected a broker.
/// </summary>
public sealed class ScriptsSmokeCheck(IJSRuntime js) : ISmokeCheck
{
    private const string EditorModule = "./_content/Mythetech.Editor/js/mt-editor.js";

    public string Name => "iris/scripts";

    public TimeSpan Timeout => TimeSpan.FromSeconds(20);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var editor = await js.InvokeAsync<IJSObjectReference>("import", cancellationToken, EditorModule);
        }
        catch (JSException ex)
        {
            throw new InvalidOperationException("The editor's module did not load, so the message editor cannot open", ex);
        }

        string[] missing;
        try
        {
            missing = await js.InvokeAsync<string[]>("irisSmoke.missingChartScripts", cancellationToken);
        }
        catch (JSException ex)
        {
            throw new InvalidOperationException("The Iris smoke helper in index.html did not load", ex);
        }

        if (missing.Length > 0)
            throw new InvalidOperationException($"Chart.js scripts did not load: {string.Join(", ", missing)}");
    }
}
