using System.Text;
using System.Text.Json;
using Mythetech.Editor.Core;

namespace Iris.Components.Messaging;

/// <summary>
/// Marks the first thing in a message that isn't JSON. An empty message has nothing to mark.
/// </summary>
public sealed class MessageJson : IDiagnosticsProvider
{
    private static readonly JsonLanguageService Syntax = new();

    // As deep as the editor's own check reads.
    private static readonly JsonReaderOptions Extras = new()
    {
        CommentHandling = JsonCommentHandling.Allow,
        AllowTrailingCommas = true,
        MaxDepth = 1_000,
    };

    public async ValueTask<IReadOnlyList<Diagnostic>> GetDiagnosticsAsync(DocumentSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(snapshot.Text))
            return [];

        var errors = await Syntax.GetDiagnosticsAsync(snapshot, cancellationToken);
        if (errors.Count > 0)
            return errors;

        return FindExtra(Encoding.UTF8.GetBytes(snapshot.Text)) is { } extra ? [extra] : [];
    }

    /// <summary>
    /// Whether the message has an error that keeps it from being formatted.
    /// </summary>
    public static async ValueTask<bool> HasSyntaxErrorAsync(DocumentSnapshot snapshot, CancellationToken cancellationToken)
        => !string.IsNullOrWhiteSpace(snapshot.Text)
           && (await Syntax.GetDiagnosticsAsync(snapshot, cancellationToken)).Count > 0;

    // The editor's check allows comments and trailing commas, which consumers and some messaging frameworks refuse.
    private static Diagnostic? FindExtra(byte[] json)
    {
        var reader = new Utf8JsonReader(json, Extras);
        var previousEnd = 0;

        while (reader.Read())
        {
            var start = (int)reader.TokenStartIndex;

            if (reader.TokenType == JsonTokenType.Comment)
                return Error(json, start, CommentEnd(json, start, reader.ValueSpan.Length), "JSON can't have comments");

            var comma = json.AsSpan(previousEnd, start - previousEnd).IndexOf((byte)',');
            if (comma >= 0 && reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
                return Error(json, previousEnd + comma, previousEnd + comma + 1, "JSON can't have a comma after the last item");

            previousEnd = (int)reader.BytesConsumed;
        }

        return null;
    }

    private static int CommentEnd(byte[] json, int start, int length) =>
        start + length + (json[start + 1] == (byte)'/' ? "//" : "/**/").Length;

    private static Diagnostic Error(byte[] json, int from, int to, string message) =>
        new(Encoding.UTF8.GetCharCount(json, 0, from), Encoding.UTF8.GetCharCount(json, 0, to), DiagnosticSeverity.Error, message);
}
