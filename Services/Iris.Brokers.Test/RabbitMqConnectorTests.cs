using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Iris.Brokers.Exceptions;
using Iris.Brokers.Models;
using Iris.Brokers.RabbitMQ;
using Xunit;

namespace Iris.Brokers.Test;

/// <summary>A connection that cannot be made says why, in words a person can act on.</summary>
public class RabbitMqConnectorTests
{
    private static Task ConnectAsync(string address) => new RabbitMqConnector().ConnectAsync(
        new ConnectionData { ConnectionString = address, Username = "guest", Password = "wrong" },
        TestContext.Current.CancellationToken);

    [Theory(DisplayName = "An address that is not a web address is refused with an example")]
    [InlineData("not an address")]
    [InlineData("localhost:15672")]
    [InlineData("amqp://localhost:5672")]
    public async Task Malformed_address(string address)
    {
        var connect = () => ConnectAsync(address);

        (await connect.Should().ThrowAsync<InvalidConnectionException>())
            .Which.Message.Should().Contain("http://localhost:15672");
    }

    [Fact(DisplayName = "A broker that is not running is reported as unreachable")]
    public async Task Broker_is_down()
    {
        var connect = () => ConnectAsync($"http://127.0.0.1:{FreePort()}");

        (await connect.Should().ThrowAsync<InvalidConnectionException>())
            .Which.Message.Should().Contain("Could not reach");
    }

    [Theory(DisplayName = "A login the broker refuses is reported as such")]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Login_is_refused(HttpStatusCode status)
    {
        var address = $"http://127.0.0.1:{FreePort()}";
        using var broker = Answering(address, status, out var answered);

        var connect = () => ConnectAsync(address);

        (await connect.Should().ThrowAsync<InvalidConnectionException>())
            .Which.Message.Should().Contain("user name and password");
        await answered;
    }

    [Fact(DisplayName = "Any other answer is reported without blaming the login")]
    public async Task Unexpected_answer()
    {
        var address = $"http://127.0.0.1:{FreePort()}";
        using var broker = Answering(address, HttpStatusCode.NotFound, out var answered);

        var connect = () => ConnectAsync(address);

        (await connect.Should().ThrowAsync<InvalidConnectionException>())
            .Which.Message.Should().Contain("management API").And.NotContain("password");
        await answered;
    }

    private static HttpListener Answering(string address, HttpStatusCode status, out Task answered)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add(address + "/");
        listener.Start();
        answered = AnswerOnceAsync();
        return listener;

        async Task AnswerOnceAsync()
        {
            var context = await listener.GetContextAsync();
            context.Response.StatusCode = (int)status;
            context.Response.Close();
        }
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
