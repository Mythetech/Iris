using FluentAssertions;
using Iris.Components.History;
using Iris.Components.Messaging;
using Iris.Contracts.Brokers.Models;
using Iris.Contracts.Messaging.Events;
using Iris.Contracts.Messaging.Models;
using Iris.Contracts.Results;
using Iris.Desktop.History;
using Iris.Desktop.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using BrokerEndpoint = Iris.Brokers.EndpointDetails;

namespace Iris.Desktop.Test.Brokers;

/// <summary>
/// Whether a target is a queue or an exchange decides where RabbitMQ publishes, and getting it
/// wrong loses the message without an error.
/// </summary>
public class EndpointTypeRoutingTests
{
    private static EndpointDetails Target(RecordingConnection connection, string name, string type) => new()
    {
        Address = connection.Address,
        Provider = connection.Connector.Provider,
        Name = name,
        Type = type,
    };

    private static SendContext To(EndpointDetails endpoint, bool isolated = false) => new()
    {
        Json = "{}",
        Provider = new Provider { Address = endpoint.Address, Name = endpoint.Provider },
        Endpoint = endpoint,
        IsolateFromMessageState = isolated,
    };

    [Fact(DisplayName = "A side panel send to an exchange reaches the exchange")]
    public async Task Isolated_send_carries_the_type()
    {
        using var harness = new ConnectionManagerHarness();
        var connection = harness.AtItsAddress(new RecordingConnection("RabbitMq"));
        var orchestrator = new MessageSendOrchestrator(harness.Manager, harness.State);

        await orchestrator.SendAsync(
            To(Target(connection, "orders", "Exchange"), isolated: true),
            cancellationToken: TestContext.Current.CancellationToken);

        connection.SentTo!.Type.Should().Be("Exchange");
    }

    [Fact(DisplayName = "A send with no endpoint chosen is refused, not reported as sent")]
    public async Task Send_without_an_endpoint_is_refused()
    {
        using var harness = new ConnectionManagerHarness();
        var connection = harness.AtItsAddress(new RecordingConnection("RabbitMq"));
        var orchestrator = new MessageSendOrchestrator(harness.Manager, harness.State);

        var result = await orchestrator.SendAsync(
            new SendContext { Json = "{}", Provider = new Provider { Address = connection.Address, Name = "RabbitMq" } },
            cancellationToken: TestContext.Current.CancellationToken);

        result.Error.Should().BeTrue();
        connection.SentTo.Should().BeNull();
    }

    [Theory(DisplayName = "A send goes to the type of its own target, not of the one before it")]
    [InlineData("Queue", "Exchange")]
    [InlineData("Exchange", "Queue")]
    public async Task Second_send_uses_its_own_type(string first, string second)
    {
        using var harness = new ConnectionManagerHarness();
        var connection = harness.AtItsAddress(new RecordingConnection("RabbitMq"));
        var orchestrator = new MessageSendOrchestrator(harness.Manager, harness.State);

        await orchestrator.SendAsync(
            To(Target(connection, "first", first)), cancellationToken: TestContext.Current.CancellationToken);
        await orchestrator.SendAsync(
            To(Target(connection, "second", second)), cancellationToken: TestContext.Current.CancellationToken);

        connection.SentTo!.Name.Should().Be("second");
        connection.SentTo.Type.Should().Be(second);
    }

    [Fact(DisplayName = "A send recorded in this session keeps what a replay needs")]
    public async Task History_keeps_the_type()
    {
        using var harness = new ConnectionManagerHarness();
        using var database = new TempDatabase();
        var connection = harness.AtItsAddress(new RecordingConnection("RabbitMq"));
        var service = Substitute.For<IHistoryService>();
        service.GetUserHistoryAsync(Arg.Any<int>(), Arg.Any<int>()).Returns([]);
        var history = new HistoryState(service);
        var recorder = new MessageRecorder(
            history,
            new HistoryRepository(database.Context, new HistorySettings(), NullLogger<HistoryRepository>.Instance));

        await harness.Manager.SendMessageAsync(new Message
        {
            MessageType = "orders",
            Address = connection.Address,
            Data = "{}",
            EndpointType = "Exchange",
        });
        await recorder.Consume(harness.Published<MessageSent>().Single());

        history.History!.Single().EventParameters.Should()
            .Contain("Address", connection.Address)
            .And.Contain("Endpoint", "orders")
            .And.Contain("EndpointType", "Exchange");
    }

    [Fact(DisplayName = "A replay recorded without a type asks the broker what the target is")]
    public async Task Unknown_type_is_looked_up()
    {
        using var harness = new ConnectionManagerHarness();
        var connection = harness.AtItsAddress(new RecordingConnection("RabbitMq")
        {
            Endpoints =
            [
                new BrokerEndpoint { Address = "fake://broker", Provider = "RabbitMq", Name = "billing", Type = "Queue" },
                new BrokerEndpoint { Address = "fake://broker", Provider = "RabbitMq", Name = "orders", Type = "Exchange" },
            ],
        });

        var result = await harness.Manager.SendMessageAsync(
            new Message { MessageType = "orders", Address = connection.Address, Data = "{}" });

        result.Should().BeOfType<Success<bool>>();
        connection.SentTo!.Type.Should().Be("Exchange");
    }
}
