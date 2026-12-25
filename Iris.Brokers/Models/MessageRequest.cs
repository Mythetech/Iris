using Iris.Brokers.Frameworks;
using Iris.Contracts.Messaging;

namespace Iris.Brokers.Models;

public class MessageRequest : IMessageRequest
{
    private readonly Dictionary<string, HeaderDataType> _headerTypes = new();

    public required string MessageType { get; set; }

    public string? MessageFullyQualifiedName { get; set; }

    public string? MessageAssemblyName { get; set; }

    public required string Json { get; set; }

    public string? Framework { get; set; }

    public Dictionary<string, string> Properties { get; set; } = new();

    public Dictionary<string, string> Headers { get; set; } = new();

    public TransportProperties TransportProperties { get; set; } = new();

    public HeaderDataType HeaderTypeOf(string key)
        => _headerTypes.TryGetValue(key, out var type) ? type : HeaderDataType.String;

    /// <summary>The declared types of the headers this message carries, leaving out plain text.</summary>
    public Dictionary<string, string> TypedHeaders() => _headerTypes
        .Where(x => x.Value != HeaderDataType.String && Headers.ContainsKey(x.Key))
        .ToDictionary(x => x.Key, x => x.Value.ToString());

    /// <summary>Reads back what <see cref="TypedHeaders"/> returned, ignoring types it doesn't know.</summary>
    public void RestoreHeaderTypes(IReadOnlyDictionary<string, string> types)
    {
        foreach (var (key, name) in types)
        {
            if (Enum.TryParse<HeaderDataType>(name, out var type))
                DeclareHeaderType(key, type);
        }
    }

    internal void DeclareHeaderType(string key, HeaderDataType type) => _headerTypes[key] = type;

    public void WrapMessage(IFramework framework)
    {
        foreach (var key in framework.Keys.Where(k => k.Location == KeyLocation.Header))
        {
            DeclareHeaderType(key.Name, key.DataType);
        }

        Json = framework.CreateWrappedMessage(this);
    }

    public static MessageRequest Create(string messageType,
        string json,
        bool generateIrisHeaders,
        string? messageFullyQualifiedName = default,
        string? framework = default,
        Dictionary<string, string>? headers = default,
        Dictionary<string, string>? properties = default,
        string? messageAssemblyName = default)
    {
        var message = new MessageRequest()
        {
            MessageType = messageType,
            MessageFullyQualifiedName = messageFullyQualifiedName,
            MessageAssemblyName = messageAssemblyName,
            Json = json,
            Framework = framework,
            Headers = headers is null ? new Dictionary<string, string>() : new Dictionary<string, string>(headers),
            Properties = properties is null ? new Dictionary<string, string>() : new Dictionary<string, string>(properties),
        };

        if (generateIrisHeaders)
        {
            message.Headers[IrisHeaders.Key] = Guid.NewGuid().ToString();
        }

        return message;
    }
}