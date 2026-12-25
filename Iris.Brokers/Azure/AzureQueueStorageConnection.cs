using System;
using System.Text;
using Azure.Storage.Queues;
using Iris.Brokers.Models;
using Microsoft.Extensions.Logging;
using ConnectorTransports = Iris.Contracts.Brokers.Models.ConnectorTransports;

namespace Iris.Brokers.Azure
{
    public class AzureQueueStorageConnection : IConnection, IMessagePeeker, IMessageReceiver
    {
        // Azure Queue Storage hard-caps peek/receive at 32 messages per call.
        public int MaxPeekBatchSize => 32;
        public int MaxReceiveBatchSize => 32;

        private readonly QueueServiceClient _queueClient;
        private List<EndpointDetails> _endpoints;
        private ILogger<AzureQueueStorageConnection> _logger;
        private readonly QueueMessageEncoding _sendEncoding;

        private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        /// <param name="queueClient">Must not decode messages itself: it fails a whole read on one it can't decode.</param>
        public AzureQueueStorageConnection(
            ConnectionMetadata metadata, QueueServiceClient queueClient, ILogger<AzureQueueStorageConnection> logger,
            QueueMessageEncoding sendEncoding = QueueMessageEncoding.None)
        {
            _sendEncoding = sendEncoding;
            _queueClient = queueClient;
            Connector = metadata.Connector;
            _logger = logger;
            _endpoints = new();
        }

        public IConnector Connector { get; set; }

        public Guid Id { get; } = Guid.NewGuid();

        public string Name => ConnectorTransports.AzureQueueStorage;

        public string Address => _queueClient.Uri.GetLeftPart(UriPartial.Authority);

        public int EndpointCount => _endpoints.Count;

        public async Task<List<EndpointDetails>> GetEndpointsAsync()
        {
            var endpoints = await _queueClient.GetQueuesAsync().ToListAsync();

            return _endpoints = endpoints.Select(x => new EndpointDetails()
            {
                Address = Address,
                Name = x.Name,
                Provider = Connector.Provider,
                Type = "Queue",
            }).ToList();
        }

        public async Task SendAsync(EndpointDetails endpoint, MessageRequest message)
        {
            var sender = _queueClient.GetQueueClient(endpoint.Name);

            try
            {
                var response = await sender.SendMessageAsync(Encode(message.Json));
                _logger.LogInformation("{MessageId} message sent successfully to {Endpoint}", response.Value.MessageId, endpoint.Name);
            }
            catch (Exception ex)
            {
                // Swallowing here reported failed sends to the user as successes and wrote
                // them to history. Every other provider lets the caller map the failure.
                _logger.LogError(ex, "Error sending message to Azure Queue Storage {Endpoint}", endpoint.Name);
                throw;
            }
        }

        public async Task<IReadOnlyList<ReceivedMessage>> PeekAsync(
            EndpointDetails endpoint, int count, CancellationToken cancellationToken = default)
        {
            var queue = _queueClient.GetQueueClient(endpoint.Name);
            var response = await queue.PeekMessagesAsync(
                maxMessages: Math.Min(count, MaxPeekBatchSize), cancellationToken);

            return response.Value.Select(m => Map(
                messageId: m.MessageId,
                body: Decode(m.Body?.ToString()),
                insertedOn: m.InsertedOn,
                expiresOn: m.ExpiresOn,
                dequeueCount: null,
                popReceipt: null)).ToList();
        }

        public async Task<IReadOnlyList<ReceivedMessage>> ReceiveAsync(
            EndpointDetails endpoint, int count, CancellationToken cancellationToken = default)
        {
            // Azure Queue Storage has no atomic ReceiveAndDelete, so synthesize it
            // by receiving with a 30s visibility window, then deleting each
            // message once it has been read. The visibility window is the "honor
            // visibility timeout" requirement: during the delete window, a
            // competing consumer cannot re-dequeue the same message.
            var queue = _queueClient.GetQueueClient(endpoint.Name);
            var response = await queue.ReceiveMessagesAsync(
                maxMessages: Math.Min(count, MaxReceiveBatchSize),
                visibilityTimeout: TimeSpan.FromSeconds(30),
                cancellationToken: cancellationToken);

            return await DestructiveRead.CompleteAsync(
                response.Value,
                m => Map(
                    messageId: m.MessageId,
                    body: Decode(m.Body?.ToString()),
                    insertedOn: m.InsertedOn,
                    expiresOn: m.ExpiresOn,
                    dequeueCount: (int?)m.DequeueCount,
                    popReceipt: m.PopReceipt),
                m => queue.DeleteMessageAsync(m.MessageId, m.PopReceipt, CancellationToken.None),
                cancellationToken);
        }

        private string Encode(string body) => _sendEncoding == QueueMessageEncoding.Base64
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(body))
            : body;

        // A queue does not say how its messages are encoded, and may hold both kinds.
        private static string Decode(string? body)
        {
            if (string.IsNullOrEmpty(body))
                return string.Empty;

            try
            {
                return StrictUtf8.GetString(Convert.FromBase64String(body));
            }
            catch (Exception ex) when (ex is FormatException or DecoderFallbackException)
            {
                return body;
            }
        }

        private ReceivedMessage Map(
            string messageId,
            string body,
            DateTimeOffset? insertedOn,
            DateTimeOffset? expiresOn,
            int? dequeueCount,
            string? popReceipt)
        {
            return new ReceivedMessage
            {
                Body = body,
                MessageId = messageId,
                DeliveryCount = dequeueCount,
                EnqueuedTimeUtc = insertedOn,
                ExpiresAtUtc = expiresOn,
                Provider = "AzureQueueStorage",
                Source = ReadSource.Main,
                Native = new NativeMessageMetadata
                {
                    PopReceipt = popReceipt,
                },
            };
        }
    }
}

