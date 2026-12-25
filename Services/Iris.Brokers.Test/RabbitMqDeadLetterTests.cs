using FluentAssertions;
using Iris.Brokers.Models;
using Iris.Brokers.RabbitMQ;
using Xunit;

namespace Iris.Brokers.Test;

/// <summary>
/// A dead-letter receive deletes what it reads, so the queue it reads has to be one the source
/// queue's dead letters are known to reach. Several queues commonly share one exchange.
/// </summary>
public class RabbitMqDeadLetterTests
{
    private readonly StubManagementApi _broker = new();

    private RabbitMqConnection Connection() =>
        new(new ConnectionMetadata { Connector = new RabbitMqConnector() }, _broker.Client());

    private static EndpointDetails Payments { get; } = new()
    {
        Address = "http://localhost:15672",
        Provider = "RabbitMq",
        Name = "payments",
        Type = "Queue",
    };

    private Task<IReadOnlyList<ReceivedMessage>> ReceiveAsync() =>
        Connection().ReceiveDeadLetterAsync(Payments, 10, TestContext.Current.CancellationToken);

    private StubManagementApi WithTwoDeadLetterQueues() => _broker
        .Queue("orders.dlq", messages: "an order")
        .Queue("payments.dlq", messages: "a payment");

    [Theory(DisplayName = "When the dead-letter queue is ambiguous nothing is read, and the candidates are named")]
    [InlineData("direct", null)]
    [InlineData("direct", "unmatched")]
    [InlineData("topic", null)]
    [InlineData("headers", null)]
    public async Task Ambiguous_target_is_refused(string exchangeType, string? routingKey)
    {
        WithTwoDeadLetterQueues()
            .Queue("payments", "dlx", routingKey)
            .Exchange("dlx", exchangeType, ("o", "orders.dlq"), ("p", "payments.dlq"));

        var act = ReceiveAsync;

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("orders.dlq").And.Contain("payments.dlq");
        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
        _broker.MessagesIn("payments.dlq").Should().ContainSingle();
    }

    [Fact(DisplayName = "A fanout exchange that copies dead letters to several queues is refused")]
    public async Task Fanout_to_several_queues_is_refused()
    {
        WithTwoDeadLetterQueues()
            .Queue("payments", "dlx", "payments.dlq")
            .Exchange("dlx", "fanout", ("", "orders.dlq"), ("", "payments.dlq"));

        await ((Func<Task>)ReceiveAsync).Should().ThrowAsync<InvalidOperationException>();

        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
        _broker.MessagesIn("payments.dlq").Should().ContainSingle();
    }

    [Theory(DisplayName = "The only queue on the exchange is refused when this queue's dead letters cannot reach it")]
    [InlineData("payments-dead")]
    [InlineData(null)]
    public async Task Single_queue_bound_for_someone_else_is_refused(string? routingKey)
    {
        _broker
            .Queue("orders.dlq", messages: "an order")
            .Queue("payments", "dlx", routingKey)
            .Exchange("dlx", "direct", ("orders-dead", "orders.dlq"));

        await ((Func<Task>)ReceiveAsync).Should().ThrowAsync<InvalidOperationException>();

        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
    }

    [Theory(DisplayName = "The queue the dead letters are routed to is read, and no other")]
    [InlineData("direct", "p", "p")]
    [InlineData("topic", "payments.failed", "payments.*")]
    [InlineData("topic", "payments.failed.twice", "payments.#")]
    [InlineData("topic", "payments", "payments.#")]
    public async Task Routing_key_picks_the_queue(string exchangeType, string routingKey, string bindingKey)
    {
        WithTwoDeadLetterQueues()
            .Queue("payments", "dlx", routingKey)
            .Exchange("dlx", exchangeType, ("orders.#", "orders.dlq"), (bindingKey, "payments.dlq"));

        var received = await ReceiveAsync();

        received.Should().ContainSingle().Which.Body.Should().Be("a payment");
        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
    }

    [Fact(DisplayName = "Without a dead-letter routing key the queue's own keys decide")]
    public async Task Original_routing_keys_pick_the_queue()
    {
        WithTwoDeadLetterQueues()
            .Queue("payments", "dlx", boundWith: ["payment-taken"])
            .Exchange("dlx", "direct", ("order-placed", "orders.dlq"), ("payment-taken", "payments.dlq"));

        var received = await ReceiveAsync();

        received.Should().ContainSingle().Which.Body.Should().Be("a payment");
        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
    }

    [Theory(DisplayName = "A single catch-all dead-letter queue is read")]
    [InlineData("fanout", "")]
    [InlineData("topic", "#")]
    public async Task Catch_all_queue_is_read(string exchangeType, string bindingKey)
    {
        _broker
            .Queue("payments.dlq", messages: "a payment")
            .Queue("payments", "dlx")
            .Exchange("dlx", exchangeType, (bindingKey, "payments.dlq"));

        (await ReceiveAsync()).Should().ContainSingle().Which.Body.Should().Be("a payment");
    }

    [Theory(DisplayName = "Keys that say nothing about the messages are not used to pick a queue")]
    [InlineData("fanout", "order-placed")]
    [InlineData("topic", "orders.*")]
    [InlineData("topic", "*")]
    [InlineData("headers", "order-placed")]
    public async Task Unknowable_keys_are_refused(string sourceType, string boundWith)
    {
        _broker
            .Exchange("events", sourceType)
            .Queue("orders.dlq", messages: "an order")
            .Queue("payments", "dlx", boundWith: [boundWith])
            .Exchange("dlx", "direct", (boundWith, "orders.dlq"));

        await ((Func<Task>)ReceiveAsync).Should().ThrowAsync<InvalidOperationException>();

        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
    }

    [Fact(DisplayName = "A catch-all queue is read whatever the messages' keys are")]
    public async Task Catch_all_needs_no_keys()
    {
        _broker
            .Exchange("events", "fanout")
            .Queue("payments.dlq", messages: "a payment")
            .Queue("payments", "dlx", boundWith: [""])
            .Exchange("dlx", "topic", ("#", "payments.dlq"));

        (await ReceiveAsync()).Should().ContainSingle().Which.Body.Should().Be("a payment");
    }

    [Fact(DisplayName = "A dead-letter routing key set by a policy decides")]
    public async Task Policy_routing_key_picks_the_queue()
    {
        WithTwoDeadLetterQueues()
            .Queue("payments", "dlx", boundWith: ["order-placed"], policyRoutingKey: "p")
            .Exchange("dlx", "direct", ("order-placed", "orders.dlq"), ("p", "payments.dlq"));

        (await ReceiveAsync()).Should().ContainSingle().Which.Body.Should().Be("a payment");
        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
    }

    [Fact(DisplayName = "An empty key has no words for a wildcard to stand for")]
    public async Task Empty_key_does_not_match_a_one_word_wildcard()
    {
        _broker
            .Queue("orders.dlq", messages: "an order")
            .Queue("payments", "dlx", "")
            .Exchange("dlx", "topic", ("*", "orders.dlq"));

        await ((Func<Task>)ReceiveAsync).Should().ThrowAsync<InvalidOperationException>();

        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
    }

    [Fact(DisplayName = "The default exchange dead-letters straight to the queue the routing key names")]
    public async Task Default_exchange_uses_the_key_as_queue_name()
    {
        WithTwoDeadLetterQueues().Queue("payments", deadLetterExchange: "", deadLetterRoutingKey: "payments.dlq");

        (await ReceiveAsync()).Should().ContainSingle().Which.Body.Should().Be("a payment");
        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
    }

    [Fact(DisplayName = "The default exchange without a dead-letter routing key is refused")]
    public async Task Default_exchange_without_a_key_is_refused()
    {
        _broker.Queue("payments", deadLetterExchange: "");

        await ((Func<Task>)ReceiveAsync).Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory(DisplayName = "A dead-letter exchange set by a policy is followed")]
    [InlineData("dlx")]
    [InlineData("")]
    public async Task Policy_exchange_is_followed(string exchange)
    {
        WithTwoDeadLetterQueues()
            .Queue("payments", policyExchange: exchange, policyRoutingKey: "payments.dlq")
            .Exchange("dlx", "direct", ("orders.dlq", "orders.dlq"), ("payments.dlq", "payments.dlq"));

        (await ReceiveAsync()).Should().ContainSingle().Which.Body.Should().Be("a payment");
        _broker.MessagesIn("orders.dlq").Should().ContainSingle();
    }

    [Fact(DisplayName = "The queue's own dead-letter exchange wins over the policy's")]
    public async Task Argument_wins_over_policy()
    {
        WithTwoDeadLetterQueues()
            .Queue("payments", deadLetterExchange: "", deadLetterRoutingKey: "payments.dlq", policyExchange: "dlx", policyRoutingKey: "o")
            .Exchange("dlx", "direct", ("o", "orders.dlq"));

        (await ReceiveAsync()).Should().ContainSingle().Which.Body.Should().Be("a payment");
    }

    [Fact(DisplayName = "A queue with no dead-lettering has no dead-letter queue")]
    public async Task No_setup_finds_nothing()
    {
        _broker.Queue("payments");

        (await Connection().FindDeadLetterQueueAsync(Payments, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact(DisplayName = "Dead letters that go on to another exchange are not reported as having nowhere to go")]
    public async Task Chained_exchange_is_refused()
    {
        _broker.Queue("payments", "dlx", "p").ExchangeToExchange("dlx", "dlx.all");

        (await ((Func<Task>)ReceiveAsync).Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("dlx.all");
    }
}
