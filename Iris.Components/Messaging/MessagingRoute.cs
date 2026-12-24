using Iris.Contracts.Brokers.Models;

namespace Iris.Components.Messaging;

/// <summary>Links to the messaging page, with the target it should open on.</summary>
public static class MessagingRoute
{
    public static string For(string address) => $"/Messaging?Provider={Uri.EscapeDataString(address)}";

    public static string For(EndpointDetails endpoint)
    {
        var route = $"{For(endpoint.Address)}&Endpoint={Uri.EscapeDataString(endpoint.Name)}";

        // A queue and an exchange often share a name, so the name alone is not enough.
        return string.IsNullOrEmpty(endpoint.Type) ? route : $"{route}&Type={Uri.EscapeDataString(endpoint.Type)}";
    }

    /// <summary>Whether a link's query values mean this endpoint. Values the link left out match anything.</summary>
    public static bool Names(EndpointDetails endpoint, string? address, string name, string? type) =>
        endpoint.Name == name
        && (string.IsNullOrWhiteSpace(address) || endpoint.Address == address)
        && (string.IsNullOrWhiteSpace(type) || endpoint.Type == type);
}
