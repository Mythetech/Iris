using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Azure;
using Azure.Core.Amqp;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using FluentAssertions;
using Iris.Brokers.Amazon;
using Iris.Brokers.Azure;
using Iris.Brokers.Models;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Iris.Brokers.Test;

/// <summary>
/// A message Iris removes from a broker is a message Iris shows. The SDK clients are substituted
/// because an emulator does not produce the failures that would break that.
/// </summary>
public class DestructiveReadTests
{
    private readonly ServiceBusReceiver _receiver = Substitute.For<ServiceBusReceiver>();
    private readonly ServiceBusClient _serviceBus = Substitute.For<ServiceBusClient>();
    private ServiceBusReceiverOptions? _options;

    public DestructiveReadTests()
    {
        _serviceBus
            .CreateReceiver(Arg.Any<string>(), Arg.Do<ServiceBusReceiverOptions>(o => _options = o))
            .Returns(_receiver);
    }

    private static ConnectionMetadata Metadata()
    {
        var connector = Substitute.For<IConnector>();
        connector.Provider.Returns("test");
        return new ConnectionMetadata { Connector = connector, Address = "test" };
    }

    private static EndpointDetails Orders { get; } = new()
    {
        Address = "test",
        Provider = "test",
        Name = "orders",
        Type = "Queue",
    };

    private AzureServiceBusConnection ServiceBus() =>
        new(Metadata(), Substitute.For<ServiceBusAdministrationClient>(), _serviceBus);

    private static ServiceBusReceivedMessage Amqp(AmqpMessageBody body) =>
        ServiceBusReceivedMessage.FromAmqpMessage(
            new AmqpAnnotatedMessage(body) { Header = { DeliveryCount = 1 } },
            BinaryData.FromBytes(Guid.NewGuid().ToByteArray()));

    private static ServiceBusReceivedMessage Bytes(string body) =>
        Amqp(AmqpMessageBody.FromData([BinaryData.FromString(body).ToMemory()]));

    private void QueueHolds(params ServiceBusReceivedMessage[] messages)
    {
        _receiver
            .ReceiveMessagesAsync(Arg.Any<int>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
            .Returns(messages);
        _receiver
            .PeekMessagesAsync(Arg.Any<int>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(messages);
    }

    public static TheoryData<AmqpMessageBody, string> BodiesThatAreNotBytes() => new()
    {
        { AmqpMessageBody.FromValue("{\"from\":\"jms\"}"), "{\"from\":\"jms\"}" },
        { AmqpMessageBody.FromValue(42), "42" },
        { AmqpMessageBody.FromValue(double.NaN), "\"NaN\"" },
        { AmqpMessageBody.FromValue(new Dictionary<string, object> { ["id"] = 7 }), "{\"id\":7}" },
        { AmqpMessageBody.FromSequence([new List<object> { "a", 1 }]), "[[\"a\",1]]" },
    };

    [Theory(DisplayName = "A body that is not bytes is shown, along with the rest of its batch")]
    [MemberData(nameof(BodiesThatAreNotBytes))]
    public async Task Value_and_sequence_bodies_are_shown(AmqpMessageBody body, string shown)
    {
        QueueHolds(Bytes("first"), Amqp(body), Bytes("last"));

        var received = await ServiceBus().ReceiveAsync(Orders, 10, TestContext.Current.CancellationToken);
        var dead = await ServiceBus().ReceiveDeadLetterAsync(Orders, 10, TestContext.Current.CancellationToken);
        var peeked = await ServiceBus().PeekAsync(Orders, 10, TestContext.Current.CancellationToken);

        received.Select(m => m.Body).Should().Equal("first", shown, "last");
        dead.Select(m => m.Body).Should().Equal("first", shown, "last");
        peeked.Select(m => m.Body).Should().Equal("first", shown, "last");
    }

    [Fact(DisplayName = "Service Bus messages are removed one by one, after they have been read")]
    public async Task Service_bus_completes_what_it_read()
    {
        var messages = new[] { Bytes("first"), Bytes("last") };
        QueueHolds(messages);

        await ServiceBus().ReceiveAsync(Orders, 10, TestContext.Current.CancellationToken);

        // The SDK deletes before it converts in the other mode, so one bad message there
        // loses the batch before Iris sees any of it.
        _options!.ReceiveMode.Should().Be(ServiceBusReceiveMode.PeekLock);
        foreach (var message in messages)
            await _receiver.Received(1).CompleteMessageAsync(message, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "A Service Bus removal that fails does not hide the messages that were removed")]
    public async Task Service_bus_shows_everything_when_a_removal_fails()
    {
        var stuck = Bytes("stuck");
        QueueHolds(Bytes("gone"), stuck);
        _receiver
            .CompleteMessageAsync(stuck, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceBusException("lock lost", ServiceBusFailureReason.MessageLockLost));

        var received = await ServiceBus().ReceiveAsync(Orders, 10, TestContext.Current.CancellationToken);

        received.Select(m => m.Body).Should().Equal("gone", "stuck");
        received[0].Headers.Should().NotContainKey("iris.not_removed");
        received[1].Headers.Should().ContainKey("iris.not_removed");
    }

    [Fact(DisplayName = "A receive cancelled before removal starts removes nothing")]
    public async Task Cancelling_early_removes_nothing()
    {
        using var closed = new CancellationTokenSource();
        var message = Bytes("kept");
        _receiver
            .ReceiveMessagesAsync(Arg.Any<int>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                closed.Cancel();
                return [message];
            });

        var act = () => ServiceBus().ReceiveAsync(Orders, 10, closed.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await _receiver.DidNotReceiveWithAnyArgs().CompleteMessageAsync(default!, default);
    }

    [Fact(DisplayName = "A receive cancelled once removal has started still shows everything")]
    public async Task Cancelling_late_shows_everything()
    {
        using var closed = new CancellationTokenSource();
        QueueHolds(Bytes("first"), Bytes("last"));
        _receiver.CompleteMessageAsync(default!, default).ReturnsForAnyArgs(async call =>
        {
            await closed.CancelAsync();
            call.Arg<CancellationToken>().ThrowIfCancellationRequested();
        });

        var received = await ServiceBus().ReceiveAsync(Orders, 10, closed.Token);

        received.Select(m => m.Body).Should().Equal("first", "last");
        received.Should().OnlyContain(m => !m.Headers.ContainsKey("iris.not_removed"));
    }

    [Fact(DisplayName = "An SQS delete that fails does not hide the messages that were deleted")]
    public async Task Sqs_shows_everything_when_a_delete_fails()
    {
        using var client = new QueueWithAStuckMessage();

        var received = await new AmazonSimpleQueueServiceConnection(Metadata(), client)
            .ReceiveAsync(Orders, 10, TestContext.Current.CancellationToken);

        received.Select(m => m.Body).Should().Equal("gone", "stuck");
        received[1].Headers.Should().ContainKey("iris.not_removed");
    }

    [Fact(DisplayName = "SQS binary attributes are shown as base64, next to the text ones")]
    public async Task Sqs_attributes_are_readable()
    {
        using var client = new QueueWithAStuckMessage(new Message
        {
            MessageId = "1",
            Body = "body",
            ReceiptHandle = "ok",
            MessageAttributes = new()
            {
                ["tenant"] = new() { DataType = "String", StringValue = "acme" },
                ["signature"] = new() { DataType = "Binary", BinaryValue = new MemoryStream([1, 2, 255]) },
            },
        });

        var received = await new AmazonSimpleQueueServiceConnection(Metadata(), client)
            .ReceiveAsync(Orders, 10, TestContext.Current.CancellationToken);

        received.Single().Properties.Should().Contain("tenant", "acme").And.Contain("signature", "AQL/");
    }

    [Fact(DisplayName = "A Queue Storage delete that fails does not hide the messages that were deleted")]
    public async Task Queue_storage_shows_everything_when_a_delete_fails()
    {
        var queue = Substitute.For<QueueClient>();
        var service = Substitute.For<QueueServiceClient>();
        service.GetQueueClient("orders").Returns(queue);
        queue.ReceiveMessagesAsync(Arg.Any<int?>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
            .Returns(Response.FromValue<QueueMessage[]>(
            [
                QueuesModelFactory.QueueMessage("1", "ok", BinaryData.FromString("gone"), 1),
                QueuesModelFactory.QueueMessage("2", "bad", BinaryData.FromString("stuck"), 1),
            ], Substitute.For<Response>()));
        queue.DeleteMessageAsync("2", "bad", Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestFailedException("pop receipt did not match"));

        var received = await new AzureQueueStorageConnection(
                Metadata(), service, NullLogger<AzureQueueStorageConnection>.Instance)
            .ReceiveAsync(Orders, 10, TestContext.Current.CancellationToken);

        received.Select(m => m.Body).Should().Equal("gone", "stuck");
        received[1].Headers.Should().ContainKey("iris.not_removed");
    }

    [Theory(DisplayName = "A Queue Storage body is decoded only when it is base64 text")]
    [InlineData("eyJpZCI6MX0=", "{\"id\":1}")]
    [InlineData("{\"id\":1}", "{\"id\":1}")]
    [InlineData("order", "order")]
    // Valid base64, but the bytes are not text.
    [InlineData("test", "test")]
    [InlineData("", "")]
    public async Task Queue_storage_decodes_each_message(string stored, string shown)
    {
        var queue = Substitute.For<QueueClient>();
        var service = Substitute.For<QueueServiceClient>();
        service.GetQueueClient("orders").Returns(queue);
        queue.PeekMessagesAsync(Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(Response.FromValue<PeekedMessage[]>(
                [QueuesModelFactory.PeekedMessage("1", stored, 0)], Substitute.For<Response>()));

        var peeked = await new AzureQueueStorageConnection(
                Metadata(), service, NullLogger<AzureQueueStorageConnection>.Instance)
            .PeekAsync(Orders, 10, TestContext.Current.CancellationToken);

        peeked.Should().ContainSingle().Which.Body.Should().Be(shown);
    }

    // A subclass because the client's constructor calls virtual members a substitute cannot answer.
    private sealed class QueueWithAStuckMessage(params Message[] messages) : AmazonSQSClient(
        new BasicAWSCredentials("test", "test"), new AmazonSQSConfig { ServiceURL = "http://localhost:9324" })
    {
        public override Task<GetQueueUrlResponse> GetQueueUrlAsync(string queueName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GetQueueUrlResponse { QueueUrl = $"http://localhost:9324/000000000000/{queueName}" });

        public override Task<ReceiveMessageResponse> ReceiveMessageAsync(
            ReceiveMessageRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ReceiveMessageResponse
            {
                Messages = messages is not [] ? [.. messages] :
                [
                    new Message { MessageId = "1", Body = "gone", ReceiptHandle = "ok" },
                    new Message { MessageId = "2", Body = "stuck", ReceiptHandle = "bad" },
                ],
            });

        public override Task<DeleteMessageResponse> DeleteMessageAsync(
            string queueUrl, string receiptHandle, CancellationToken cancellationToken = default) =>
            receiptHandle == "bad"
                ? throw new ReceiptHandleIsInvalidException("expired")
                : Task.FromResult(new DeleteMessageResponse());
    }
}
