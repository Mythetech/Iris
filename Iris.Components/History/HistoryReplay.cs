using System.Text.Json;
using Iris.Contracts.Audit.Models;
using Iris.Contracts.Messaging.Models;

namespace Iris.Components.History;

/// <summary>Turns a recorded send back into the message that was sent.</summary>
public static class HistoryReplay
{
    public static Message ToMessage(this HistoryRecord record, bool generateIrisHeaders) => new()
    {
        Address = Text(record, "Address")!,
        MessageType = Text(record, "Endpoint")!,
        EndpointType = Text(record, "EndpointType"),
        Data = Text(record, "Message"),
        Headers = Map(record, "Headers") ?? new(),
        Properties = Map(record, "Properties") ?? new(),
        TransportProperties = Map(record, "TransportProperties"),
        HeaderTypes = Map(record, "HeaderTypes"),
        GenerateIrisHeaders = generateIrisHeaders
    };

    private static string? Text(HistoryRecord record, string key) =>
        record.EventParameters?.TryGetValue(key, out var value) == true ? value?.ToString() : null;

    private static Dictionary<string, string>? Map(HistoryRecord record, string key) =>
        Text(record, key) is { } json ? JsonSerializer.Deserialize<Dictionary<string, string>>(json) : null;
}
