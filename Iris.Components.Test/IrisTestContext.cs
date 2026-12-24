using System.Reflection;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Mythetech.Editor;

namespace Iris.Components.Test
{
    /// <summary>
    /// Iris BUnit test context to make common component initialization easier for test setup
    /// </summary>
    public class IrisTestContext : BunitContext
    {
        private const string EditorModule = "http://localhost/_content/Mythetech.Editor/js/mt-editor.js";
        private const string AttachResult = "Mythetech.Editor.Interop.AttachResult";

        public IrisTestContext()
        {
            Services.AddMudServices();
            JSInterop.Mode = JSRuntimeMode.Loose;
        }

        /// <summary>
        /// Opt in from a test class whose component renders a MudSelect, MudMenu or
        /// MudTooltip. MudBlazor builds the popover during initialization and throws
        /// without a provider in the tree, and it renders popover content into that
        /// fragment rather than under the component itself.
        ///
        /// SetResult is not optional. An explicit Setup takes precedence over Loose mode,
        /// so a handler without a result matches the call and then hangs rather than
        /// returning a default, which surfaced as a five second timeout in whichever test
        /// happened to await MudPopoverProvider.OnAfterRenderAsync under load.
        /// </summary>
        protected IRenderedComponent<MudPopoverProvider> AddPopoverProvider()
        {
            JSInterop.Setup<int>("mudpopoverHelper.countProviders", _ => true).SetResult(1);
            return Render<MudPopoverProvider>();
        }

        /// <summary>
        /// Opt in from a test class whose component renders a code editor. Call it before
        /// AddPopoverProvider, which locks service registration.
        /// </summary>
        /// <returns>The editor's side in the browser, for a test to answer its calls.</returns>
        protected BunitJSInterop AddEditor()
        {
            Services.AddMythetechEditor();

            var view = JSInterop.SetupModule(EditorModule).SetupModule("createView", _ => true);
            typeof(IrisTestContext).GetMethod(nameof(AnswerAttach), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(typeof(MtCodeEditor).Assembly.GetType(AttachResult, throwOnError: true)!)
                .Invoke(null, [view]);
            return view;
        }

        // The result type is internal, and Loose mode would answer with a null the real script never returns.
        private static void AnswerAttach<TResult>(BunitJSInterop view) =>
            view.Setup<TResult>("attachDocument", _ => true)
                .SetResult(JsonSerializer.Deserialize<TResult>("""{"Reused":false,"ClientId":"view","Version":0}""")!);
    }
}

