using FluentAssertions;
using Iris.Brokers;
using Iris.Brokers.RabbitMQ;
using Iris.Desktop.Brokers;
using Iris.Desktop.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Mythetech.Framework.Infrastructure.MessageBus;
using NSubstitute;
using ConnectionData = Iris.Contracts.Brokers.Models.ConnectionData;

namespace Iris.Desktop.Test.Brokers;

/// <summary>
/// Adding a connection and restoring saved ones over the real connection manager, because the
/// substituted one in the other suites cannot show which connection ends up live.
/// </summary>
public class ConnectionIdentityTests
{
    private static ConnectionData Rabbit(string password) => new()
    {
        Provider = "RabbitMQ",
        Uri = "http://localhost:15672",
        Username = "guest",
        Password = password,
    };

    [Fact(DisplayName = "Adding a connection again replaces the live one, so a corrected password takes effect")]
    public async Task Adding_again_replaces_the_live_connection()
    {
        var connector = new FakeConnector("RabbitMQ");
        var connections = new BrokerConnectionManager([connector]);
        using var harness = new ConnectionManagerHarness(connections: connections);
        var stale = new RecordingConnection("RabbitMQ") { Address = "http://localhost:15672" };
        var corrected = new RecordingConnection("RabbitMQ") { Address = "http://localhost:15672" };

        connector.Connection = stale;
        await harness.Manager.CreateConnectionAsync(Rabbit("wrong"));
        connector.Connection = corrected;
        await harness.Manager.CreateConnectionAsync(Rabbit("right"));

        (await connections.GetConnectionAsync("http://localhost:15672")).Should().BeSameAs(corrected);
        connections.Connections.Should().ContainSingle();
        harness.Repository.GetAll().Should().ContainSingle().Which.Password.Should().Be("right");
    }

    private static RestoreConnectionsInitializationHook Restore(
        ConnectionManagerHarness harness, IBrokerConnectionManager connections) =>
        new(harness.Repository, connections, Substitute.For<IMessageBus>(),
            NullLogger<RestoreConnectionsInitializationHook>.Instance);

    // Nothing listens on port 1, so the restore fails the way it does while a broker is down.
    private static ConnectionData Unreachable(string? vhost) => new()
    {
        Provider = "RabbitMq",
        Uri = "http://127.0.0.1:1",
        Username = "guest",
        Password = "guest",
        VHost = vhost,
    };

    [Theory(DisplayName = "A connection saved before addresses named the virtual host is moved to its new address")]
    [InlineData("staging", "http://127.0.0.1:1/staging")]
    [InlineData("/", "http://127.0.0.1:1")]
    [InlineData(null, "http://127.0.0.1:1")]
    public async Task Saved_entries_are_readdressed(string? vhost, string expected)
    {
        using var harness = new ConnectionManagerHarness();
        harness.Repository.Save(SavedConnection.FromConnectionData("RabbitMq", "http://127.0.0.1:1", Unreachable(vhost)));

        await Restore(harness, new BrokerConnectionManager([new RabbitMqConnector()]))
            .InitializeAsync(TestContext.Current.CancellationToken);

        var saved = harness.Repository.GetAll().Should().ContainSingle().Subject;
        saved.Address.Should().Be(expected);
        saved.VHost.Should().Be(vhost);
        saved.Password.Should().Be("guest");
    }

    [Fact(DisplayName = "A saved connection whose broker is down at launch is listed apart and can be deleted")]
    public async Task Unreachable_connections_can_be_deleted()
    {
        var connections = new BrokerConnectionManager([new RabbitMqConnector()]);
        using var harness = new ConnectionManagerHarness(connections: connections);
        harness.Repository.Save(SavedConnection.FromConnectionData("RabbitMq", "http://127.0.0.1:1", Unreachable(vhost: null)));
        await Restore(harness, connections).InitializeAsync(TestContext.Current.CancellationToken);

        (await harness.Manager.GetProvidersAsync()).Should().BeEmpty();
        var unavailable = (await harness.Manager.GetUnavailableConnectionsAsync()).Should().ContainSingle().Subject;
        unavailable.Name.Should().Be("RabbitMq");

        var result = await harness.Manager.DeleteConnectionAsync(unavailable.Address);

        result.Error.Should().BeFalse();
        harness.Repository.GetAll().Should().BeEmpty();
        (await harness.Manager.GetUnavailableConnectionsAsync()).Should().BeEmpty();
    }

    [Fact(DisplayName = "A live connection is not listed as unavailable")]
    public async Task Live_connections_are_available()
    {
        var connector = new FakeConnector("RabbitMQ")
        {
            Connection = new RecordingConnection("RabbitMQ") { Address = "http://localhost:15672" },
        };
        using var harness = new ConnectionManagerHarness(connections: new BrokerConnectionManager([connector]));

        await harness.Manager.CreateConnectionAsync(Rabbit("guest"));

        (await harness.Manager.GetUnavailableConnectionsAsync()).Should().BeEmpty();
    }

    [Fact(DisplayName = "Deleting one virtual host leaves the other's saved connection alone")]
    public async Task Vhosts_are_saved_and_deleted_separately()
    {
        var connector = new FakeConnector("RabbitMQ");
        var connections = new BrokerConnectionManager([connector]);
        using var harness = new ConnectionManagerHarness(connections: connections);

        foreach (var vhost in new[] { "staging", "prod" })
        {
            var data = Rabbit("guest");
            data.VHost = vhost;
            connector.Connection = new RecordingConnection("RabbitMQ") { Address = $"http://localhost:15672/{vhost}" };
            await harness.Manager.CreateConnectionAsync(data);
        }

        await harness.Manager.DeleteConnectionAsync("http://localhost:15672/staging");

        harness.Repository.GetAll().Should().ContainSingle().Which.VHost.Should().Be("prod");
    }
}
