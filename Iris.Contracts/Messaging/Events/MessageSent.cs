namespace Iris.Contracts.Messaging.Events
{
    public class MessageSent
    {
        public required string Address { get; set; }

        public required string Provider { get; set; }
        
        public string? Endpoint { get; set; }

        /// <summary>What <see cref="Endpoint"/> names on the broker: a queue, an exchange, a topic.</summary>
        public string? EndpointType { get; set; }

        public string Message { get; set; } = "";
        
        public Dictionary<string, string>? Headers { get; set; }
        
        public Dictionary<string, string>? Properties { get; set; } 

        /// <summary>The native message properties that were set, by name.</summary>
        public Dictionary<string, string>? TransportProperties { get; set; }

        /// <summary>The type of each header that isn't plain text, by header name.</summary>
        public Dictionary<string, string>? HeaderTypes { get; set; }
    }
}

