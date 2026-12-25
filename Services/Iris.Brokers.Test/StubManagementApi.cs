using System.Net;
using System.Text;
using System.Text.Json;
using EasyNetQ.Management.Client;

namespace Iris.Brokers.Test;

/// <summary>
/// The slice of RabbitMQ's management API a read touches, answered in memory. Queue contents
/// are drained by a get, as a destructive read does, so a test can see whose messages went.
/// </summary>
public sealed class StubManagementApi : HttpMessageHandler
{
    private readonly Dictionary<string, object> _responses = new();
    private readonly Dictionary<string, List<string>> _messages = new();

    public StubManagementApi() => Exchange("events", "direct");

    public ManagementClient Client() =>
        new(new HttpClient(this) { BaseAddress = new Uri("http://localhost:15672") }, "guest", "guest");

    /// <summary>What the broker says about a publish: whether any queue took the message.</summary>
    public bool Routed { get; set; } = true;

    public IReadOnlyList<string> MessagesIn(string queue) => _messages[queue];

    public StubManagementApi Queue(
        string name, string? deadLetterExchange = null, string? deadLetterRoutingKey = null, string[]? boundWith = null,
        string? policyRoutingKey = null, string? policyExchange = null, params string[] messages)
    {
        var arguments = new Dictionary<string, object>();
        if (deadLetterExchange is not null) arguments["x-dead-letter-exchange"] = deadLetterExchange;
        if (deadLetterRoutingKey is not null) arguments["x-dead-letter-routing-key"] = deadLetterRoutingKey;

        var policy = new Dictionary<string, object>();
        if (policyExchange is not null) policy["dead-letter-exchange"] = policyExchange;
        if (policyRoutingKey is not null) policy["dead-letter-routing-key"] = policyRoutingKey;

        _messages[name] = messages.ToList();
        _responses[$"/api/queues/%2F/{name}"] = new { name, vhost = "/", type = "classic", arguments, effective_policy_definition = policy };
        _responses[$"/api/queues/%2F/{name}/bindings"] = (boundWith ?? [])
            .Select(key => Binding("events", name, key))
            .Append(Binding("", name, name));

        return this;
    }

    public StubManagementApi Exchange(string name, string type, params (string Key, string Queue)[] bindings)
    {
        _responses[$"/api/exchanges/%2F/{name}"] = new { name, vhost = "/", type };
        _responses[$"/api/exchanges/%2F/{name}/bindings/source"] =
            bindings.Select(b => Binding(name, b.Queue, b.Key));

        return this;
    }

    public StubManagementApi ExchangeToExchange(string name, string destination)
    {
        Exchange(name, "fanout");
        _responses[$"/api/exchanges/%2F/{name}/bindings/source"] = new[] { Binding(name, destination, "", "exchange") };

        return this;
    }

    private static object Binding(string source, string destination, string key, string type = "queue") => new
    {
        source,
        vhost = "/",
        destination,
        destination_type = type,
        routing_key = key,
        arguments = new { },
        properties_key = key,
    };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;

        if (request.Method == HttpMethod.Post && path.EndsWith("/publish", StringComparison.Ordinal))
            return Respond(new { routed = Routed });

        if (request.Method == HttpMethod.Post && path.EndsWith("/get", StringComparison.Ordinal))
        {
            var queue = path.Split('/')[^2];
            var taken = _messages[queue].Select(Message).ToList();
            _messages[queue].Clear();
            return Respond(taken);
        }

        return _responses.TryGetValue(path, out var response)
            ? Respond(response)
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
    }

    private static object Message(string body) => new
    {
        payload_bytes = body.Length,
        redelivered = false,
        exchange = "",
        routing_key = "",
        message_count = 0,
        properties = new { },
        payload = body,
        payload_encoding = "string",
    };

    private static Task<HttpResponseMessage> Respond(object body) => Task.FromResult(
        new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        });
}
