using System;
using System.Text.Json;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using Iris.Brokers.Models;
using ConnectorTransports = Iris.Contracts.Brokers.Models.ConnectorTransports;

namespace Iris.Brokers.Amazon
{
    public partial class AmazonSimpleQueueServiceConnection : IConnection, IHeaderCarrier, IMessageReceiver, IDeadLetterReceiver, IDeadLetterLocator
    {
        // SQS ReceiveMessage API hard-caps at 10 messages per call.
        public int MaxReceiveBatchSize => 10;

        private readonly ConnectionMetadata _metadata;
        private readonly AmazonSQSClient _client;
        private List<EndpointDetails> _endpoints;

        public AmazonSimpleQueueServiceConnection(ConnectionMetadata metadata, AmazonSQSClient client)
        {
            Connector = metadata.Connector;
            _metadata = metadata;
            _client = client;
            _endpoints = new();
        }

        public IConnector Connector { get; set; }

        public Guid Id { get; } = Guid.NewGuid();

        public string Name => ConnectorTransports.SimpleQueueService;

        public int EndpointCount => _endpoints.Count;

        public string Address => _metadata.Address;

        public async Task<List<EndpointDetails>> GetEndpointsAsync()
        {
            var queueResponse = await _client.ListQueuesAsync("");

            // The SDK leaves the collection null rather than empty when the response carries no
            // entries, so an account with no queues is a null here, not an empty list.
            var endpoints = (queueResponse.QueueUrls ?? []).Select(x => new EndpointDetails()
            {
                Address = x.LastIndexOf('/') > 0 ? x[..x.LastIndexOf('/')] : x,
                Name = x.LastIndexOf('/') > 0 ? x[(x.LastIndexOf('/')+1)..] : x,
                Provider = Connector.Provider,
                Type = "Queue"
            });

            return _endpoints = endpoints.ToList();
        }

        // SQS allows ten message attributes per message, names of letters, digits,
        // underscore, hyphen and period, and reserves the AWS. and Amazon. prefixes.
        public int MaxHeaderCount => 10;

        public bool IsValidHeaderKey(string key)
            => AttributeName().IsMatch(key)
               && !key.StartsWith("AWS.", StringComparison.OrdinalIgnoreCase)
               && !key.StartsWith("Amazon.", StringComparison.OrdinalIgnoreCase);

        public IReadOnlySet<HeaderDataType> SupportedDataTypes { get; } = new HashSet<HeaderDataType>
        {
            HeaderDataType.String,
            HeaderDataType.Integer,
        };

        public async Task SendAsync(EndpointDetails endpoint, MessageRequest message)
        {
            var queueUrl = (await _client.GetQueueUrlAsync(endpoint.Name)).QueueUrl;

            var request = new SendMessageRequest
            {
                QueueUrl = queueUrl,
                MessageBody = message.Json,
                MessageAttributes = new Dictionary<string, MessageAttributeValue>(),
            };

            foreach (var header in message.Headers)
            {
                request.MessageAttributes[header.Key] = new MessageAttributeValue
                {
                    DataType = message.HeaderTypeOf(header.Key) == HeaderDataType.Integer ? "Number" : "String",
                    StringValue = header.Value,
                };
            }

            await _client.SendMessageAsync(request, CancellationToken.None);
        }

        [GeneratedRegex(@"^[A-Za-z0-9_.\-]{1,256}$")]
        private static partial Regex AttributeName();

        public async Task<IReadOnlyList<ReceivedMessage>> ReceiveAsync(
            EndpointDetails endpoint, int count, CancellationToken cancellationToken = default)
        {
            var queueUrl = (await _client.GetQueueUrlAsync(endpoint.Name, cancellationToken)).QueueUrl;
            return await ReceiveFromUrlAsync(queueUrl, count, ReadSource.Main, cancellationToken);
        }

        public async Task<IReadOnlyList<ReceivedMessage>> ReceiveDeadLetterAsync(
            EndpointDetails endpoint, int count, CancellationToken cancellationToken = default)
        {
            var dlqName = await FindDeadLetterQueueAsync(endpoint, cancellationToken);

            // No DLQ configured for this queue, so the honest answer to
            // "what's in the DLQ?" is "nothing, because there isn't one."
            // This is a runtime state, not an architectural limitation.
            if (dlqName is null)
                return Array.Empty<ReceivedMessage>();

            var dlqUrl = (await _client.GetQueueUrlAsync(dlqName, cancellationToken)).QueueUrl;
            return await ReceiveFromUrlAsync(dlqUrl, count, ReadSource.DeadLetter, cancellationToken);
        }

        public async Task<string?> FindDeadLetterQueueAsync(
            EndpointDetails endpoint, CancellationToken cancellationToken = default)
        {
            var mainUrl = (await _client.GetQueueUrlAsync(endpoint.Name, cancellationToken)).QueueUrl;
            var attrs = await _client.GetQueueAttributesAsync(
                mainUrl, new List<string> { "RedrivePolicy" }, cancellationToken);

            // Same null-for-empty behaviour as above: a queue with no redrive policy comes back
            // with no attributes at all, so Attributes itself is null.
            if (attrs.Attributes is null
                || !attrs.Attributes.TryGetValue("RedrivePolicy", out var policyJson)
                || string.IsNullOrWhiteSpace(policyJson))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(policyJson);
            var arn = doc.RootElement.GetProperty("deadLetterTargetArn").GetString();
            if (string.IsNullOrWhiteSpace(arn))
                return null;

            // ARN format: arn:aws:sqs:region:account:queuename; the queue
            // name is after the last ':'.
            return arn[(arn.LastIndexOf(':') + 1)..];
        }

        private async Task<IReadOnlyList<ReceivedMessage>> ReceiveFromUrlAsync(
            string queueUrl, int count, ReadSource source, CancellationToken cancellationToken)
        {
            var request = new ReceiveMessageRequest
            {
                QueueUrl = queueUrl,
                MaxNumberOfMessages = Math.Min(count, MaxReceiveBatchSize),
                WaitTimeSeconds = 1,
                MessageAttributeNames = new List<string> { "All" },
                MessageSystemAttributeNames = new List<string> { "All" },
            };

            var response = await _client.ReceiveMessageAsync(request, cancellationToken);
            var messages = response.Messages ?? new List<Message>();

            // Synthesize ReceiveAndDelete semantics by deleting each message
            // we pulled. SQS has no atomic receive-and-delete.
            if (messages.Count > 0)
            {
                await Task.WhenAll(messages.Select(m =>
                    _client.DeleteMessageAsync(queueUrl, m.ReceiptHandle, cancellationToken)));
            }

            return messages.Select(m => Map(m, source)).ToList();
        }

        private ReceivedMessage Map(Message m, ReadSource source)
        {
            var headers = new Dictionary<string, string>();
            if (m.Attributes is not null)
            {
                foreach (var kvp in m.Attributes)
                    headers[kvp.Key] = kvp.Value ?? string.Empty;
            }

            var properties = new Dictionary<string, string>();
            if (m.MessageAttributes is not null)
            {
                foreach (var kvp in m.MessageAttributes)
                {
                    properties[kvp.Key] = kvp.Value.StringValue
                        ?? kvp.Value.BinaryValue?.ToString()
                        ?? string.Empty;
                }
            }

            int? deliveryCount = null;
            if (headers.TryGetValue("ApproximateReceiveCount", out var rc)
                && int.TryParse(rc, out var parsed))
            {
                deliveryCount = parsed;
            }

            DateTimeOffset? enqueuedTime = null;
            if (headers.TryGetValue("SentTimestamp", out var ts)
                && long.TryParse(ts, out var epochMs))
            {
                enqueuedTime = DateTimeOffset.FromUnixTimeMilliseconds(epochMs);
            }

            return new ReceivedMessage
            {
                Body = m.Body ?? string.Empty,
                MessageId = m.MessageId,
                Headers = headers,
                Properties = properties,
                DeliveryCount = deliveryCount,
                EnqueuedTimeUtc = enqueuedTime,
                Provider = "AmazonSQS",
                Source = source,
                Native = new NativeMessageMetadata
                {
                    ReceiptHandle = m.ReceiptHandle,
                },
            };
        }
    }
}

