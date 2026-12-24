using System.Web;
using FluentAssertions;
using Iris.Components.Messaging;
using Iris.Contracts.Brokers.Models;
using Xunit;

namespace Iris.Components.Test.Messaging;

public class MessagingRouteTests
{
    private static EndpointDetails Endpoint(string address, string name, string? type) =>
        new() { Address = address, Provider = "RabbitMq", Name = name, Type = type };

    private static readonly EndpointDetails[] Known =
    [
        Endpoint("http://localhost:15672", "orders", "Queue"),
        Endpoint("http://localhost:15672", "orders", "Exchange"),
        Endpoint("http://localhost:15672/team%2Fa", "orders", "Queue"),
        Endpoint("http://localhost:15672/team%2Fa", "orders&events", "Exchange"),
    ];

    private static IEnumerable<EndpointDetails> Opened(string route)
    {
        var query = HttpUtility.ParseQueryString(route[route.IndexOf('?')..]);
        return Known.Where(x => MessagingRoute.Names(x, query["Provider"], query["Endpoint"]!, query["Type"]));
    }

    [Fact(DisplayName = "A link opens the endpoint it was made from, not a namesake")]
    public void A_link_leads_back_to_its_endpoint()
    {
        foreach (var endpoint in Known)
            Opened(MessagingRoute.For(endpoint)).Should().Equal(endpoint);
    }

    [Fact(DisplayName = "An endpoint of unknown type is still linked by name and connection")]
    public void Unknown_type_is_left_out()
    {
        MessagingRoute.For(Endpoint("a", "orders", null)).Should().Be("/Messaging?Provider=a&Endpoint=orders");
    }
}
