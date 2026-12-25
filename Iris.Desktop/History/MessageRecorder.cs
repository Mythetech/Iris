using System.Text.Json;
using Iris.Components.History;
using Mythetech.Framework.Infrastructure.MessageBus;
using Iris.Contracts.Audit;
using Iris.Contracts.Messaging.Events;
using Iris.Desktop.Infrastructure;
using Iris.History;

namespace Iris.Desktop.History;

public class MessageRecorder : IConsumer<MessageSent>
{
    private readonly HistoryState _state;
    private readonly HistoryRepository _db;
    public MessageRecorder(HistoryState state, HistoryRepository db)
    {
        _state = state;
        _db = db;
    }
    public async Task Consume(MessageSent message)
    {
        var details = ToDetailsDictionary(message);

        var record = new HistoryRecord(Actions.MessageSent, "Local")
        {
            Action = Actions.MessageSent,
            Details = JsonSerializer.Serialize(details),
            EventAction = "SendMessage",
            Target = message.Address,
            Timestamp = DateTimeOffset.Now,
            Source = "Local"
        };
        
        // Loaded before the write: a load after it would already hold this record, and add it twice.
        if (_state.History is null)
            await _state.GetUserHistoryAsync();

        _db.AddHistoryRecord(record);
        
        // A replay reads its message back from these, and only stored records have them filled in.
        var shown = record.ToContract();
        shown.EventParameters = details.ToDictionary(x => x.Key, object (x) => x.Value);

        await _state.AddHistoryRecord(shown);
    }

    private Dictionary<string, string> ToDetailsDictionary(MessageSent message)
    {
        var details = new Dictionary<string, string>
        {
            ["Message"] = message.Message,
            ["Address"] = message.Address,
            ["Provider"] = message.Provider,
            ["Endpoint"] = message?.Endpoint ?? "--",
            ["Headers"] = JsonSerializer.Serialize(message.Headers),
            ["Properties"] = JsonSerializer.Serialize(message.Properties)
        };

        if (message?.EndpointType is { } endpointType)
            details["EndpointType"] = endpointType;

        if (message?.TransportProperties is { Count: > 0 } transportProperties)
            details["TransportProperties"] = JsonSerializer.Serialize(transportProperties);

        if (message?.HeaderTypes is { Count: > 0 } headerTypes)
            details["HeaderTypes"] = JsonSerializer.Serialize(headerTypes);

        return details;
    }
}