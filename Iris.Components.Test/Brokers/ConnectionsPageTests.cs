using Bunit;
using FluentAssertions;
using Iris.Components.Brokers;
using Iris.Components.Shared;
using Iris.Contracts.Brokers.Models;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Iris.Components.Test.Brokers;

public class ConnectionsPageTests : IrisTestContext
{
    private readonly IBrokerService _brokers = Substitute.For<IBrokerService>();

    public ConnectionsPageTests()
    {
        _brokers.GetSupportedProvidersAsync().Returns([]);
        _brokers.GetProvidersAsync().Returns([]);
        _brokers.GetUnavailableConnectionsAsync().Returns([]);
        Services.AddSingleton(_brokers);
        AddPopoverProvider();
    }

    [Fact(DisplayName = "A saved connection that is not live is listed and can be deleted")]
    public void Unavailable_connection_is_listed()
    {
        _brokers.GetUnavailableConnectionsAsync().Returns([new Provider { Name = "RabbitMq", Address = "http://down:15672" }]);

        var cut = Render<Connections>();

        cut.Markup.Should().Contain("http://down:15672").And.Contain("Not connected").And.NotContain("No Connections");
        cut.FindComponents<DeleteButton<Provider>>().Should().ContainSingle();
        cut.FindAll("a[href^='/connections/']").Should().BeEmpty();
    }

    [Fact(DisplayName = "A live connection links to its details")]
    public void Live_connection_has_details()
    {
        _brokers.GetProvidersAsync().Returns([new Provider { Id = Guid.NewGuid(), Name = "RabbitMq", Address = "http://up:15672" }]);

        var cut = Render<Connections>();

        cut.Markup.Should().NotContain("Not connected");
        cut.FindAll("a[href^='/connections/']").Should().ContainSingle();
    }
}
