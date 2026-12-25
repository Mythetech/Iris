using System;
using Azure.Storage.Queues;
using FluentAssertions;
using Iris.Brokers;
using Iris.Brokers.Azure;
using Iris.Brokers.Models;
using Iris.Integration.Tests.Fixtures;
using Microsoft.Extensions.Logging;

namespace Iris.Integration.Tests.Brokers
{
    [Collection("Azurite")]
    [Trait("Category", TestCategories.Container)]
    public class AzureStorageQueueServiceContainerTests
    {
        private const string QueueName = "integration-test";
        private const string AzuriteAccountName = "devstoreaccount1";
        private const string AzuriteAccountKey =
            "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";

        private readonly string ConnectionString;
        private readonly ILogger<AzureQueueStorageConnection> _logger;

        public AzureStorageQueueServiceContainerTests(AzuriteContainerFixture fixture)
        {
            _logger = new LoggerFactory().CreateLogger<AzureQueueStorageConnection>();
            ConnectionString = fixture.ConnectionString;
        }

        [Fact(DisplayName = "Can connect to Azure Queue Storage")]
        public async Task Can_ConnectTo_AzureQueueStorage()
        {
            // Arrange
            var queueClient = new QueueClient(ConnectionString, QueueName);
            await queueClient.CreateIfNotExistsAsync(cancellationToken: TestContext.Current.CancellationToken);

            var connectionData = new ConnectionData()
            {
                ConnectionString = ConnectionString
            };

            var azureConnector = new AzureConnector(new LoggerFactory());


            // Act
            var connection = await azureConnector.ConnectAsync(connectionData, true);

            // Assert
            connection.Should().NotBeNull();
            connection!.EndpointCount.Should().BeGreaterThanOrEqualTo(1);
        }

        [Fact(DisplayName = "Can send message to Azure Storage Queue")]
        public async Task Can_SendMessageTo_AzureQueueStorage()
        {
            // Arrange
            var queueClient = new QueueClient(ConnectionString, QueueName);
            await queueClient.CreateIfNotExistsAsync(cancellationToken: TestContext.Current.CancellationToken);

            var messageText = "{\"Red\": 0, \"Green\": 20, \"Blue\": 30}";

            var connection = new AzureQueueStorageConnection(new()
            {
                Connector = new AzureConnector(new LoggerFactory()),
                Address = ConnectionString
            },
            new QueueServiceClient(ConnectionString),
            _logger
            );

            // Act
            Func<Task> send = () => connection.SendAsync(new() { Name = QueueName, Address = ConnectionString, Provider = "Azure", Type = "Queue" },
                MessageRequest.Create(messageType: QueueName, json: messageText, generateIrisHeaders: false));

            // Assert
            await send.Should().NotThrowAsync();
        }

        private async Task<AzureQueueStorageConnection> CreateAndSeedAsync(string queueName, int count)
        {
            var queueClient = new QueueClient(ConnectionString, queueName);
            await queueClient.CreateIfNotExistsAsync();
            // Drain anything left from prior tests in the same fixture run.
            await queueClient.ClearMessagesAsync();

            var connection = new AzureQueueStorageConnection(
                new ConnectionMetadata
                {
                    Connector = new AzureConnector(new LoggerFactory()),
                    Address = ConnectionString
                },
                new QueueServiceClient(ConnectionString),
                _logger);

            for (var i = 0; i < count; i++)
            {
                await connection.SendAsync(
                    new EndpointDetails { Name = queueName, Address = ConnectionString, Provider = "Azure", Type = "Queue" },
                    MessageRequest.Create(messageType: queueName, json: $"{{\"index\":{i}}}", generateIrisHeaders: false));
            }

            return connection;
        }

        private EndpointDetails Endpoint(string name) => new()
        {
            Name = name,
            Address = ConnectionString,
            Provider = "Azure",
            Type = "Queue",
        };

        [Fact(DisplayName = "AzureQueueStorageConnection implements IMessagePeeker and IMessageReceiver")]
        public async Task Connection_implements_reader_interfaces()
        {
            var connection = await CreateAndSeedAsync("iris-iface-probe", 0);

            connection.Should().BeAssignableTo<IMessagePeeker>();
            connection.Should().BeAssignableTo<IMessageReceiver>();
            connection.Should().NotBeAssignableTo<IDeadLetterPeeker>();
            connection.Should().NotBeAssignableTo<IDeadLetterReceiver>();
        }

        [Fact(DisplayName = "AQS Peek returns sent messages without removing them")]
        public async Task Peek_is_non_destructive()
        {
            const string queue = "iris-aqs-peek-test";
            var connection = await CreateAndSeedAsync(queue, 3);
            var peeker = (IMessagePeeker)connection;

            var first = await peeker.PeekAsync(Endpoint(queue), 10, TestContext.Current.CancellationToken);
            var second = await peeker.PeekAsync(Endpoint(queue), 10, TestContext.Current.CancellationToken);

            first.Should().HaveCount(3);
            second.Should().HaveCount(3);
            first.Select(m => m.Body).Should().BeEquivalentTo(second.Select(m => m.Body));
        }

        [Fact(DisplayName = "AQS Receive removes messages")]
        public async Task Receive_is_destructive()
        {
            const string queue = "iris-aqs-receive-test";
            var connection = await CreateAndSeedAsync(queue, 3);
            var receiver = (IMessageReceiver)connection;
            var peeker = (IMessagePeeker)connection;

            var received = await receiver.ReceiveAsync(Endpoint(queue), 10, TestContext.Current.CancellationToken);
            var afterPeek = await peeker.PeekAsync(Endpoint(queue), 10, TestContext.Current.CancellationToken);

            received.Should().HaveCount(3);
            afterPeek.Should().BeEmpty();
        }

        [Fact(DisplayName = "AQS Received messages carry provider and metadata")]
        public async Task Receive_maps_metadata()
        {
            const string queue = "iris-aqs-metadata-test";
            var connection = await CreateAndSeedAsync(queue, 1);
            var receiver = (IMessageReceiver)connection;

            var msgs = await receiver.ReceiveAsync(Endpoint(queue), 1, TestContext.Current.CancellationToken);

            msgs.Should().HaveCount(1);
            var m = msgs[0];
            m.Provider.Should().Be("AzureQueueStorage");
            m.Body.Should().Contain("\"index\":0");
            m.Native.Should().NotBeNull();
            m.Native!.PopReceipt.Should().NotBeNullOrWhiteSpace();
            m.DeliveryCount.Should().NotBeNull();
        }

        [Fact(DisplayName = "Headers on a request are ignored by Queue Storage and the body still enqueues")]
        public async Task Send_with_headers_still_enqueues_body()
        {
            var queueClient = new QueueClient(ConnectionString, QueueName);
            await queueClient.CreateIfNotExistsAsync(cancellationToken: TestContext.Current.CancellationToken);
            await queueClient.ClearMessagesAsync(TestContext.Current.CancellationToken);

            var connection = new AzureQueueStorageConnection(
                new ConnectionMetadata { Connector = new AzureConnector(new LoggerFactory()), Address = ConnectionString },
                new QueueServiceClient(ConnectionString), _logger);

            var request = MessageRequest.Create(QueueName, "{\"Red\":1}", generateIrisHeaders: true);
            await connection.SendAsync(new EndpointDetails { Provider = "AzureQueueStorage", Address = ConnectionString, Name = QueueName, Type = "Queue" }, request);

            var peeked = await queueClient.PeekMessageAsync(TestContext.Current.CancellationToken);
            peeked.Value.Body.ToString().Should().Be("{\"Red\":1}");
        }

        [Fact(DisplayName = "A queue holding plain text and base64 messages is read whole")]
        public async Task Reads_both_encodings()
        {
            const string queue = "iris-aqs-encodings";
            await CreateAndSeedAsync(queue, 0);
            await new QueueClient(ConnectionString, queue).SendMessageAsync("plain {text}", TestContext.Current.CancellationToken);
            var connection = await new AzureConnector(new LoggerFactory()).ConnectAsync(
                new ConnectionData { ConnectionString = ConnectionString }, TestContext.Current.CancellationToken);
            await connection!.SendAsync(Endpoint(queue), MessageRequest.Create(queue, "{\"id\":1}", generateIrisHeaders: false));

            var peeked = await ((IMessagePeeker)connection).PeekAsync(Endpoint(queue), 10, TestContext.Current.CancellationToken);
            var received = await ((IMessageReceiver)connection).ReceiveAsync(Endpoint(queue), 10, TestContext.Current.CancellationToken);

            peeked.Select(m => m.Body).Should().BeEquivalentTo("plain {text}", "{\"id\":1}");
            received.Select(m => m.Body).Should().BeEquivalentTo("plain {text}", "{\"id\":1}");
        }

        [Fact(DisplayName = "A connection made in Iris still sends base64")]
        public async Task Sends_base64()
        {
            const string queue = "iris-aqs-send-encoding";
            await CreateAndSeedAsync(queue, 0);
            var connection = await new AzureConnector(new LoggerFactory()).ConnectAsync(
                new ConnectionData { ConnectionString = ConnectionString }, TestContext.Current.CancellationToken);

            await connection!.SendAsync(Endpoint(queue), MessageRequest.Create(queue, "{\"name\":\"é\"}", generateIrisHeaders: false));

            var consumer = new QueueClient(ConnectionString, queue, new QueueClientOptions { MessageEncoding = QueueMessageEncoding.Base64 });
            var message = await consumer.PeekMessageAsync(TestContext.Current.CancellationToken);
            message.Value.Body.ToString().Should().Be("{\"name\":\"é\"}");
        }
    }
}

