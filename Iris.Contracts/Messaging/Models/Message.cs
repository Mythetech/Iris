namespace Iris.Contracts.Messaging.Models;

public class Message
{
    public required string MessageType { get; set; }
    
    public string? Data { get; set; }
    
    public required string Address { get; set; }

    /// <summary>
    /// What <see cref="MessageType"/> names on the broker: a queue, an exchange, a topic.
    /// Null when the caller does not know, and the send then looks it up.
    /// </summary>
    public string? EndpointType { get; set; }

    public string? Framework { get; set; } = default!;
    
    public Dictionary<string, string> Headers { get; set; } = new();
    
    public Dictionary<string, string>? Properties { get; set; } = default!;

    /// <summary>
    /// Native message properties to send as they are, by name. Only a replay sets these; for a new
    /// message the framework adapter writes them.
    /// </summary>
    public Dictionary<string, string>? TransportProperties { get; set; }

    /// <summary>The type of each header that isn't plain text, by header name.</summary>
    public Dictionary<string, string>? HeaderTypes { get; set; }
    
    public DateTimeOffset Timestamp { get; private set; } = DateTimeOffset.UtcNow;

    public bool GenerateIrisHeaders { get; set; } = true;
}