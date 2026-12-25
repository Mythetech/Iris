using FluentAssertions;
using Iris.Brokers.Models;
using Iris.Brokers.RabbitMQ;
using Xunit;

namespace Iris.Brokers.Test;

/// <summary>RabbitMQ accepts a message no queue is bound for and drops it, so the answer to a publish matters.</summary>
public class RabbitMqPublishTests
{
    private readonly StubManagementApi _broker = new();

    private Task SendAsync(string type) =>
        new RabbitMqConnection(new ConnectionMetadata { Connector = new RabbitMqConnector() }, _broker.Client()).SendAsync(
            new EndpointDetails { Address = "http://localhost:15672", Provider = "RabbitMq", Name = "orders", Type = type },
            MessageRequest.Create("orders", "{}", generateIrisHeaders: false));

    [Theory(DisplayName = "A message no queue took is a failed send")]
    [InlineData("Queue")]
    [InlineData("Exchange")]
    public async Task Unrouted_message_fails(string type)
    {
        _broker.Routed = false;
        _broker.Exchange("orders", "direct");

        (await ((Func<Task>)(() => SendAsync(type))).Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("'orders'");
    }

    [Theory(DisplayName = "A message a queue took is sent")]
    [InlineData("Queue")]
    [InlineData("Exchange")]
    public async Task Routed_message_is_sent(string type) => await SendAsync(type);

    [Fact(DisplayName = "A delayed-message exchange reports a message it will deliver later as unrouted")]
    public async Task Delayed_message_is_sent()
    {
        _broker.Routed = false;
        _broker.Exchange("orders", "x-delayed-message");

        await SendAsync("Exchange");
    }
}
