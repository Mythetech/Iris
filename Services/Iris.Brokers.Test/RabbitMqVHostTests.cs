using FluentAssertions;
using Iris.Brokers.Models;
using Iris.Brokers.RabbitMQ;
using Xunit;

namespace Iris.Brokers.Test;

/// <summary>
/// The vhost used to live on <see cref="RabbitMqConnector"/>, which is registered as a DI
/// singleton, and was derived as "the username, unless it is guest, in which case /". Two
/// separate bugs: connecting a second broker repointed the first connection's operations, and
/// a broker whose user is not guest had every operation aimed at a vhost named after the user.
/// </summary>
public class RabbitMqVHostTests
{
    private static ConnectionData Connection(string username, string? vhost = null) => new()
    {
        ConnectionString = "http://localhost:15672",
        Username = username,
        Password = "password",
        VHost = vhost,
    };

    [Theory(DisplayName = "A connection with no vhost given uses the broker default, whoever the user is")]
    [InlineData("guest")]
    [InlineData("admin")]
    [InlineData("")]
    public async Task Defaults_to_the_broker_default_vhost(string username)
    {
        var connection = await Connect(Connection(username));

        connection.VHost.Should().Be(RabbitMqConnector.DefaultVHost);
    }

    [Theory(DisplayName = "An explicit vhost is used exactly as given")]
    [InlineData("iris")]
    [InlineData("/")]
    [InlineData("my-vhost")]
    public async Task Uses_the_vhost_it_was_given(string vhost)
    {
        var connection = await Connect(Connection("admin", vhost));

        connection.VHost.Should().Be(vhost);
    }

    [Fact(DisplayName = "A blank vhost is the default, not an empty vhost name")]
    public async Task Treats_whitespace_as_unset()
    {
        var connection = await Connect(Connection("admin", "   "));

        connection.VHost.Should().Be(RabbitMqConnector.DefaultVHost);
    }

    [Fact(DisplayName = "Connecting a second broker leaves the first connection's vhost alone")]
    public async Task A_second_connection_does_not_repoint_the_first()
    {
        // One connector instance on purpose: it is a DI singleton, and this is the sequence
        // that used to silently move the first connection's sends onto the second's vhost.
        var connector = new RabbitMqConnector();

        var first = await Connect(Connection("admin", "orders"), connector);
        var second = await Connect(Connection("admin", "billing"), connector);

        first.VHost.Should().Be("orders");
        second.VHost.Should().Be("billing");
    }

    [Fact(DisplayName = "Two virtual hosts on one broker are two connections, each reachable by its own address")]
    public async Task Two_vhosts_coexist()
    {
        var connector = new RabbitMqConnector();
        var staging = await Connect(Connection("admin", "staging"), connector);
        var prod = await Connect(Connection("admin", "prod"), connector);
        var manager = new BrokerConnectionManager([connector]);

        await manager.AddConnectionAsync(staging);
        await manager.AddConnectionAsync(prod);

        manager.Connections.Should().Equal(staging, prod);
        (await manager.GetConnectionAsync(staging.Address)).Should().BeSameAs(staging);
        (await manager.GetConnectionAsync(prod.Address)).Should().BeSameAs(prod);
    }

    [Theory(DisplayName = "The default virtual host keeps the bare broker address saved connections already use")]
    [InlineData(null)]
    [InlineData("/")]
    [InlineData("  ")]
    public async Task Default_vhost_address_is_the_bare_broker(string? vhost)
    {
        (await Connect(Connection("guest", vhost))).Address.Should().Be("http://localhost:15672");
    }

    [Fact(DisplayName = "A virtual host with reserved characters stays readable as one path segment")]
    public async Task Vhost_is_escaped_in_the_address()
    {
        (await Connect(Connection("guest", "team/a b"))).Address.Should().Be("http://localhost:15672/team%2Fa%20b");
    }

    private static async Task<RabbitMqConnection> Connect(ConnectionData data, RabbitMqConnector? connector = null)
    {
        // discoverEndpoints: false keeps this off the network. Constructing the management
        // client opens nothing; only a call on it would.
        var connection = await (connector ?? new RabbitMqConnector())
            .ConnectAsync(data, discoverEndpoints: false);

        return connection.Should().BeOfType<RabbitMqConnection>().Subject;
    }
}
