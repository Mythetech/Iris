using Mythetech.Editor.Core;

namespace Iris.Components.Messaging;

internal static class DocumentClosing
{
    // Dispose throws on the UI thread, where the editor showing the document disconnects before Dispose is done.
    public static Task CloseAsync(this EditorDocument document) => Task.Run(document.Dispose);
}
