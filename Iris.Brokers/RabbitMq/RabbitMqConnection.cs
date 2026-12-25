using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using EasyNetQ.Management.Client;
using EasyNetQ.Management.Client.Model;
using Iris.Brokers.Extensions;
using Iris.Brokers.Models;
using ConnectorTransports = Iris.Contracts.Brokers.Models.ConnectorTransports;

namespace Iris.Brokers.RabbitMQ
{
    public class RabbitMqConnection : IConnection, IHeaderCarrier, ITransportPropertyCarrier, IMessagePeeker, IMessageReceiver, IDeadLetterPeeker, IDeadLetterReceiver, IDeadLetterLocator, IEndpointInspector
    {
        // The RabbitMQ HTTP management API's GET-messages endpoint accepts
        // arbitrary counts; 100 is a sane UI cap.
        public int MaxPeekBatchSize => 100;
        public int MaxReceiveBatchSize => 100;

        private readonly EasyNetQ.Management.Client.ManagementClient _client;
        private readonly string _address = "";
        private readonly string _vhost;
        private readonly Vhost _vhostRef;
        private List<EndpointDetails> _endpoints;

        public RabbitMqConnection(ConnectionMetadata metadata,
            EasyNetQ.Management.Client.ManagementClient client,
            string vhost = RabbitMqConnector.DefaultVHost)
        {
            Connector = metadata.Connector;
            _vhost = string.IsNullOrWhiteSpace(vhost) ? RabbitMqConnector.DefaultVHost : vhost;

            // Built here rather than fetched with GetVhostAsync on every operation. That call
            // hits GET /api/vhosts/{name}, which the management plugin restricts to users with
            // the administrator tag, so a plain management user could not peek, read, inspect or
            // discover anything. The client only ever uses the name to build its request path.
            _vhostRef = new Vhost(_vhost, Tracing: false);
            _address = RabbitMqConnector.AddressFor(client.Endpoint, _vhost);
            _client = client;
            _endpoints = new();

            // The host alone, because the address also carries the name of the virtual host.
            if (client.Endpoint.Host.Contains("localhost"))
                Name = "Docker";
            else if (client.Endpoint.Host.Contains("cloudamqp", StringComparison.OrdinalIgnoreCase))
                Name = "CloudAmpq";
        }

        public IConnector Connector { get; set; }

        public Guid Id { get; } = Guid.NewGuid();

        /// <summary>The virtual host every operation on this connection is scoped to.</summary>
        public string VHost => _vhost;

        public string Name { get; set; } = ConnectorTransports.RabbitMq;

        public string Address => _address;

        public int EndpointCount => _endpoints.Count;

        /// <summary>
        /// Scoped to this connection's virtual host. Listing across every vhost showed queues
        /// that no send, read or inspect on this connection could reach.
        /// </summary>
        public async Task<List<EndpointDetails>> GetEndpointsAsync()
        {
            var queues = await _client.GetQueuesAsync(_vhostRef);

            var endpoints = queues.Select(x => new EndpointDetails
            {
                Address = _address,
                Name = x.Name,
                Type = "Queue",
                Provider = Connector.Provider,
            })
             .ToList();

            var exchanges = await _client.GetExchangesAsync(_vhostRef);

            endpoints.AddRange(exchanges.Select(x => new EndpointDetails
            {
                Address = _address,
                Name = x.Name.Length > 0 ? x.Name : "/",
                Type = "Exchange",
                Provider = Connector.Provider,
            }));

            _endpoints = endpoints;

            return endpoints;
        }

        public int MaxHeaderCount => int.MaxValue;

        public bool IsValidHeaderKey(string key) => !string.IsNullOrWhiteSpace(key);

        public IReadOnlySet<HeaderDataType> SupportedDataTypes { get; } =
            new HashSet<HeaderDataType>(Enum.GetValues<HeaderDataType>());

        public IReadOnlySet<TransportProperty> SupportedProperties { get; } =
            new HashSet<TransportProperty>(Enum.GetValues<TransportProperty>());

        private const string DefaultExchange = "amq.default";

        public async Task SendAsync(EndpointDetails endpoint, MessageRequest message)
        {
            // The management API honours only the standard AMQP basic-property names at the
            // top level of `properties`; anything else there is silently dropped. Application
            // headers therefore go under `properties.headers`, and the typed transport
            // properties are lifted to the top level where consumers such as EasyNetQ and
            // Wolverine read them.
            var headers = message.Headers.ToDictionary(
                kvp => kvp.Key,
                kvp => EncodeForManagementApi(kvp.Value, message.HeaderTypeOf(kvp.Key)));

            var properties = new Dictionary<string, object?>
            {
                ["headers"] = headers,
            };

            var transport = message.TransportProperties;
            if (transport.MessageId is not null) properties["message_id"] = transport.MessageId;
            if (transport.CorrelationId is not null) properties["correlation_id"] = transport.CorrelationId;
            if (transport.ContentType is not null) properties["content_type"] = transport.ContentType;
            if (transport.Type is not null) properties["type"] = transport.Type;
            if (transport.Timestamp is not null) properties["timestamp"] = transport.Timestamp.Value.ToUnixTimeSeconds();
            if (transport.Persistent is not null) properties["delivery_mode"] = transport.Persistent.Value ? 2 : 1;

            var exchange = endpoint?.Type?.Equals("queue", StringComparison.OrdinalIgnoreCase) ?? true
                ? DefaultExchange
                : endpoint!.Name;

            var routingKey = endpoint?.Name ?? "/";
            var result = await _client.PublishAsync(_vhost, exchange,
                new PublishInfo(routingKey, message.Json, Properties: properties));

            // The broker accepts a message no queue is bound for, and drops it.
            if (!result.Routed && !await DelaysMessagesAsync(exchange))
                throw new InvalidOperationException(exchange == DefaultExchange
                    ? $"There is no queue named '{routingKey}'."
                    : $"No queue on exchange '{exchange}' takes messages with the routing key '{routingKey}', so RabbitMQ dropped it.");
        }

        // The delayed-message plugin reports a message it holds back as unrouted.
        private async Task<bool> DelaysMessagesAsync(string exchange) =>
            exchange != DefaultExchange
            && (await _client.GetExchangeAsync(_vhostRef, exchange)).Type == "x-delayed-message";

        // AMQP has no timestamp header type the management API will accept from JSON, so
        // timestamps stay ISO 8601 strings; numbers and booleans become native JSON values.
        private static object? EncodeForManagementApi(string value, HeaderDataType type)
            => type == HeaderDataType.Timestamp ? value : HeaderValueEncoder.Encode(value, type);

        public Task<IReadOnlyList<ReceivedMessage>> PeekAsync(
            EndpointDetails endpoint, int count, CancellationToken cancellationToken = default)
            => GetMessagesAsync(endpoint, count, AckMode.AckRequeueTrue, cancellationToken);

        public Task<IReadOnlyList<ReceivedMessage>> ReceiveAsync(
            EndpointDetails endpoint, int count, CancellationToken cancellationToken = default)
            => GetMessagesAsync(endpoint, count, AckMode.AckRequeueFalse, cancellationToken);

        public async Task<IReadOnlyList<ReceivedMessage>> PeekDeadLetterAsync(
            EndpointDetails endpoint, int count, CancellationToken cancellationToken = default)
        {
            var dlqEndpoint = await BuildDlqEndpointAsync(endpoint, cancellationToken);
            if (dlqEndpoint is null)
                return Array.Empty<ReceivedMessage>();

            return await GetMessagesAsync(
                dlqEndpoint, count, AckMode.AckRequeueTrue, cancellationToken, ReadSource.DeadLetter);
        }

        public async Task<IReadOnlyList<ReceivedMessage>> ReceiveDeadLetterAsync(
            EndpointDetails endpoint, int count, CancellationToken cancellationToken = default)
        {
            var dlqEndpoint = await BuildDlqEndpointAsync(endpoint, cancellationToken);
            if (dlqEndpoint is null)
                return Array.Empty<ReceivedMessage>();

            return await GetMessagesAsync(
                dlqEndpoint, count, AckMode.AckRequeueFalse, cancellationToken, ReadSource.DeadLetter);
        }

        private async Task<EndpointDetails?> BuildDlqEndpointAsync(
            EndpointDetails source, CancellationToken cancellationToken)
        {
            var dlqName = await ResolveDlqNameAsync(source.Name, cancellationToken);
            if (dlqName is null)
                return null;

            return new EndpointDetails
            {
                Address = source.Address,
                Provider = source.Provider,
                Type = source.Type,
                Name = dlqName,
            };
        }

        public Task<string?> FindDeadLetterQueueAsync(
            EndpointDetails endpoint, CancellationToken cancellationToken = default)
            => ResolveDlqNameAsync(endpoint.Name, cancellationToken);

        /// <summary>
        /// Finds the one queue the broker routes <paramref name="sourceQueueName"/>'s dead letters
        /// to. Null means dead-lettering is not set up for the queue.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// No queue, or more than one, matches. A receive deletes what it reads, so guessing
        /// would delete dead letters that belong to another queue.
        /// </exception>
        private async Task<string?> ResolveDlqNameAsync(
            string sourceQueueName, CancellationToken cancellationToken)
        {
            var queue = await _client.GetQueueAsync(
                _vhostRef, sourceQueueName, cancellationToken: cancellationToken);

            var dlxName = DeadLetterSetting(queue, "dead-letter-exchange");
            if (dlxName is null)
                return null;

            // An empty name is the default exchange, which delivers to the queue the key names.
            if (dlxName.Length == 0)
            {
                return DeadLetterSetting(queue, "dead-letter-routing-key") is { Length: > 0 } queueName
                    ? queueName
                    : throw new InvalidOperationException(
                        $"Iris cannot tell which queue holds the dead letters of '{sourceQueueName}'. "
                        + "They go to the default exchange, and no dead-letter routing key names a queue.");
            }

            var allBindings = await _client.GetBindingsWithSourceAsync(_vhostRef, dlxName, cancellationToken);
            var bindings = allBindings
                .Where(b => string.Equals(b.DestinationType, "queue", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (bindings.Count == 0)
            {
                return allBindings.Count == 0
                    ? null
                    : throw new InvalidOperationException(
                        $"Iris cannot tell which queue holds the dead letters of '{sourceQueueName}'. Its dead-letter exchange "
                        + $"'{dlxName}' passes them on to: {string.Join(", ", allBindings.Select(b => b.Destination))}.");
            }

            var exchange = await _client.GetExchangeAsync(
                _vhostRef, dlxName, cancellationToken: cancellationToken);
            var keys = await DeadLetterRoutingKeysAsync(queue, cancellationToken);

            var targets = bindings
                .Where(b => keys is null
                    ? RoutesEverything(exchange.Type, b.RoutingKey)
                    : keys.Any(key => Routes(exchange.Type, b.RoutingKey, key)))
                .Select(b => b.Destination)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var bound = bindings.Select(b => b.Destination).Distinct(StringComparer.Ordinal).ToList();

            // With unknown keys, any other queue on the exchange may hold some of the dead letters.
            if (targets.Count == 1 && (keys is not null || bound.Count == 1))
                return targets[0];

            throw new InvalidOperationException(
                $"Iris cannot tell which queue holds the dead letters of '{sourceQueueName}'. "
                + $"Its dead-letter exchange '{dlxName}' is bound to: {string.Join(", ", bound)}. Read the one you want directly.");
        }

        // A dead letter keeps the key it was published with unless the queue or its policy sets one.
        // Null when the queue's bindings do not say what the published keys are.
        private async Task<IReadOnlyCollection<string>?> DeadLetterRoutingKeysAsync(
            Queue queue, CancellationToken cancellationToken)
        {
            if (DeadLetterSetting(queue, "dead-letter-routing-key") is { } key)
                return [key];

            var bindings = await _client.GetBindingsForQueueAsync(_vhostRef, queue.Name, cancellationToken);
            var keys = new HashSet<string>(StringComparer.Ordinal);

            foreach (var source in bindings.GroupBy(b => b.Source ?? string.Empty))
            {
                var sourceKeys = source.Select(b => b.RoutingKey ?? string.Empty).ToList();

                if (source.Key.Length > 0)
                {
                    var exchange = await _client.GetExchangeAsync(
                        _vhostRef, source.Key, cancellationToken: cancellationToken);
                    if (!sourceKeys.TrueForAll(k => IsPublishedKey(exchange.Type, k)))
                        return null;
                }

                keys.UnionWith(sourceKeys);
            }

            return keys;
        }

        // A queue's own argument wins over a policy. Null when neither sets it.
        private static string? DeadLetterSetting(Queue queue, string name) =>
            queue.Arguments.TryGetValue($"x-{name}", out var argument) && argument is not null
                ? argument.ToString()
                : PolicySetting(queue, name);

        private static string? PolicySetting(Queue queue, string name) =>
            queue.JsonExtensionData?.TryGetValue("effective_policy_definition", out var policy) == true
            && policy.ValueKind == JsonValueKind.Object
            && policy.TryGetProperty(name, out var value)
                ? value.GetString()
                : null;

        // Fanout and headers exchanges ignore the binding key, and a topic pattern stands for many.
        private static bool IsPublishedKey(string exchangeType, string bindingKey) => exchangeType switch
        {
            "direct" => true,
            "topic" => !Words(bindingKey).Any(word => word is "*" or "#"),
            _ => false,
        };

        private static bool RoutesEverything(string exchangeType, string? bindingKey) =>
            exchangeType == "fanout" || (exchangeType == "topic" && bindingKey == "#");

        // Headers exchanges and plugin types route on things a binding key does not show.
        private static bool Routes(string exchangeType, string? bindingKey, string routingKey) => exchangeType switch
        {
            "fanout" => true,
            "direct" => string.Equals(bindingKey, routingKey, StringComparison.Ordinal),
            "topic" => TopicMatches(Words(bindingKey), Words(routingKey)),
            _ => false,
        };

        private static string[] Words(string? key) => string.IsNullOrEmpty(key) ? [] : key.Split('.');

        /// <summary>AMQP topic matching: <c>*</c> stands for one word, <c>#</c> for any number.</summary>
        private static bool TopicMatches(ReadOnlySpan<string> pattern, ReadOnlySpan<string> words)
        {
            if (pattern.IsEmpty)
                return words.IsEmpty;

            if (pattern[0] == "#")
                return TopicMatches(pattern[1..], words) || (!words.IsEmpty && TopicMatches(pattern, words[1..]));

            return !words.IsEmpty
                && (pattern[0] == "*" || string.Equals(pattern[0], words[0], StringComparison.Ordinal))
                && TopicMatches(pattern[1..], words[1..]);
        }

        private async Task<IReadOnlyList<ReceivedMessage>> GetMessagesAsync(
            EndpointDetails endpoint,
            int count,
            AckMode ackMode,
            CancellationToken cancellationToken,
            ReadSource source = ReadSource.Main)
        {
            var criteria = new GetMessagesFromQueueInfo(count, ackMode, "auto");
            var messages = await _client.GetMessagesFromQueueAsync(
                _vhostRef, endpoint.Name, criteria, cancellationToken);
            return messages.Select(m => Map(m) with { Source = source }).ToList();
        }

        private ReceivedMessage Map(Message msg)
        {
            // Message.Properties is IReadOnlyDictionary<string, object>, a loosely
            // typed bag of AMQP basic-properties. Pull well-known fields out into
            // strongly-typed slots; keep the rest as headers.
            var allProperties = msg.Properties;

            string? messageId = null;
            string? correlationId = null;
            string? contentType = null;
            var headers = new Dictionary<string, string>();

            foreach (var kvp in allProperties)
            {
                switch (kvp.Key)
                {
                    case "message_id":
                        messageId = kvp.Value?.ToString();
                        break;
                    case "correlation_id":
                        correlationId = kvp.Value?.ToString();
                        break;
                    case "content_type":
                        contentType = kvp.Value?.ToString();
                        break;
                    case "headers" when kvp.Value is IReadOnlyDictionary<string, object?> nested:
                        foreach (var header in nested)
                            headers[header.Key] = header.Value?.ToString() ?? string.Empty;
                        break;
                    case "headers" when kvp.Value is IDictionary<string, object?> nestedMut:
                        foreach (var header in nestedMut)
                            headers[header.Key] = header.Value?.ToString() ?? string.Empty;
                        break;
                    default:
                        if (kvp.Value is not null)
                            headers[kvp.Key] = kvp.Value.ToString() ?? string.Empty;
                        break;
                }
            }

            var properties = new Dictionary<string, string>
            {
                ["routing_key"] = msg.RoutingKey ?? string.Empty,
                ["exchange"] = msg.Exchange ?? string.Empty,
                ["redelivered"] = msg.Redelivered.ToString(),
            };

            if (string.Equals(msg.PayloadEncoding, "base64", StringComparison.OrdinalIgnoreCase))
                headers["iris.payload_encoding"] = "base64";

            return new ReceivedMessage
            {
                Body = msg.Payload ?? string.Empty,
                MessageId = messageId,
                CorrelationId = correlationId,
                ContentType = contentType,
                Headers = headers,
                Properties = properties,
                SizeInBytes = msg.PayloadBytes,
                Provider = "RabbitMQ",
                Source = Models.ReadSource.Main,
                Native = new NativeMessageMetadata
                {
                    RoutingKey = msg.RoutingKey,
                    Exchange = msg.Exchange,
                },
            };
        }

        public async Task<Iris.Contracts.Brokers.Models.EndpointPropertiesDto> InspectAsync(
            string endpointName,
            string? type,
            CancellationToken cancellationToken = default)
        {
            var entries = new List<Iris.Contracts.Brokers.Models.EndpointPropertyEntry>();

            if (string.Equals(type, "Exchange", StringComparison.OrdinalIgnoreCase))
            {
                var exchange = await _client.GetExchangeAsync(
                    _vhostRef, endpointName, cancellationToken: cancellationToken);

                entries.Add(new("Type", exchange.Type));
                entries.Add(new("Vhost", exchange.Vhost));
                entries.Add(new("Durable", exchange.Durable.ToString()));
                entries.Add(new("Auto Delete", exchange.AutoDelete.ToString()));
                entries.Add(new("Internal", exchange.Internal.ToString()));

                if (exchange.Arguments is { Count: > 0 })
                    entries.Add(new("Arguments", FormatArguments(exchange.Arguments)));

                var bindings = await _client.GetBindingsWithSourceAsync(
                    _vhostRef, endpointName, cancellationToken);
                entries.Add(new("Bindings", FormatBindings(bindings, fromExchange: true)));
            }
            else
            {
                var queue = await _client.GetQueueAsync(
                    _vhostRef, endpointName, cancellationToken: cancellationToken);

                entries.Add(new("Vhost", queue.Vhost));
                entries.Add(new("State", queue.State));
                entries.Add(new("Node", queue.Node));
                entries.Add(new("Messages", queue.Messages.ToString()));
                entries.Add(new("Messages Ready", queue.MessagesReady.ToString()));
                entries.Add(new("Messages Unacknowledged", queue.MessagesUnacknowledged.ToString()));
                entries.Add(new("Consumers", queue.Consumers.ToString()));
                entries.Add(new("Durable", queue.Durable.ToString()));
                entries.Add(new("Auto Delete", queue.AutoDelete.ToString()));
                entries.Add(new("Exclusive", queue.Exclusive.ToString()));
                entries.Add(new("Memory", queue.Memory.ToString()));

                if (!string.IsNullOrWhiteSpace(queue.Policy))
                    entries.Add(new("Policy", queue.Policy));

                if (queue.Arguments is not null)
                {
                    if (queue.Arguments.TryGetValue("x-dead-letter-exchange", out var dlx) && dlx is not null)
                        entries.Add(new("Dead Letter Exchange", dlx.ToString()));
                    if (queue.Arguments.TryGetValue("x-dead-letter-routing-key", out var dlrk) && dlrk is not null)
                        entries.Add(new("Dead Letter Routing Key", dlrk.ToString()));
                    if (queue.Arguments.TryGetValue("x-message-ttl", out var ttl) && ttl is not null)
                        entries.Add(new("Message TTL (ms)", ttl.ToString()));
                    if (queue.Arguments.TryGetValue("x-max-length", out var maxLen) && maxLen is not null)
                        entries.Add(new("Max Length", maxLen.ToString()));
                }

                var bindings = await _client.GetBindingsForQueueAsync(
                    _vhostRef, endpointName, cancellationToken);
                entries.Add(new("Bindings", FormatBindings(bindings, fromExchange: false)));
            }

            return new Iris.Contracts.Brokers.Models.EndpointPropertiesDto(entries);
        }

        private static string FormatBindings(IReadOnlyList<Binding> bindings, bool fromExchange)
        {
            if (bindings is null || bindings.Count == 0)
                return "(none)";

            // For an exchange we list its destinations; for a queue we list its sources.
            return string.Join("; ", bindings.Select(b =>
            {
                var label = fromExchange
                    ? $"→ {b.DestinationType}:{b.Destination}"
                    : $"{b.Source} →";
                return string.IsNullOrEmpty(b.RoutingKey)
                    ? label
                    : $"{label} ({b.RoutingKey})";
            }));
        }

        private static string FormatArguments(IReadOnlyDictionary<string, object> args)
            => string.Join(", ", args.Select(kvp => $"{kvp.Key}={kvp.Value}"));
    }
}


