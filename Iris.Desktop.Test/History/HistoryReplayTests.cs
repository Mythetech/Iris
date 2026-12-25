using FluentAssertions;
using Iris.Brokers.Frameworks;
using Iris.Brokers.Models;
using Iris.Components.History;
using Iris.Contracts.Audit;
using Iris.Contracts.Audit.Models;
using Iris.Contracts.Messaging.Events;
using Iris.Contracts.Messaging.Frameworks;
using Iris.Contracts.Messaging.Models;
using Iris.Contracts.Results;
using Iris.Desktop.History;
using Iris.Desktop.Test.Brokers;
using Microsoft.Extensions.Logging.Abstractions;

namespace Iris.Desktop.Test.History;

/// <summary>A message sent, recorded, read back from storage and sent again reaches the broker as it did the first time.</summary>
public class HistoryReplayTests
{
    private static async Task<(MessageRequest First, MessageRequest Replayed)> SendAndReplayAsync(
        IFramework framework, IFrameworkProvider provider, Dictionary<string, string>? properties = null)
    {
        using var harness = new ConnectionManagerHarness(provider);
        using var database = new TempDatabase();
        var connection = harness.AtItsAddress(new EverythingCarryingConnection());
        var repository = new HistoryRepository(database.Context, new HistorySettings(), NullLogger<HistoryRepository>.Instance);
        var service = new LocalHistoryService(repository, NullLogger<LocalHistoryService>.Instance);

        var sent = await harness.Manager.SendMessageAsync(new Message
        {
            MessageType = "orders",
            Address = connection.Address,
            Data = """{"id":1}""",
            EndpointType = "Exchange",
            Framework = framework.Name,
            Properties = properties,
        });
        sent.Should().BeOfType<Success<bool>>();
        var first = connection.Sent!;

        await new MessageRecorder(new HistoryState(service), repository).Consume(harness.Published<MessageSent>().Single());
        var reloaded = new HistoryState(service);
        await reloaded.GetUserHistoryAsync();

        var replay = await harness.Manager.SendMessageAsync(reloaded.History!.Single().ToMessage(generateIrisHeaders: false));
        replay.Should().BeOfType<Success<bool>>();

        connection.SentTo!.Type.Should().Be("Exchange");
        connection.Sent.Should().NotBeSameAs(first);
        return (first, connection.Sent!);
    }

    [Fact(DisplayName = "A replay carries the transport properties of the original")]
    public async Task Replay_restores_transport_properties()
    {
        var adapter = new EasyNetQAdapter();

        var (first, replayed) = await SendAndReplayAsync(adapter, new SingleFramework(adapter), new()
        {
            [FrameworkInputs.TypeName] = "MyApp.OrderPlaced",
            [FrameworkInputs.AssemblyName] = "MyApp",
        });

        replayed.TransportProperties.Type.Should().Be("MyApp.OrderPlaced, MyApp");
        replayed.TransportProperties.Should().BeEquivalentTo(first.TransportProperties);
        replayed.Json.Should().Be(first.Json);
    }

    [Fact(DisplayName = "A replay keeps the type of each header")]
    public async Task Replay_restores_header_types()
    {
        var framework = new FakeFramework
        {
            Name = "Typed",
            Keys = [FrameworkKey.Header("attempts", HeaderDataType.Integer), FrameworkKey.Header("name")],
        };

        var (_, replayed) = await SendAndReplayAsync(framework, framework);

        replayed.Headers.Should().ContainKeys("attempts", "name");
        replayed.HeaderTypeOf("attempts").Should().Be(HeaderDataType.Integer);
        replayed.HeaderTypeOf("name").Should().Be(HeaderDataType.String);
    }

    [Fact(DisplayName = "The first send of a session is shown once")]
    public async Task First_send_is_shown_once()
    {
        using var database = new TempDatabase();
        var repository = new HistoryRepository(database.Context, new HistorySettings(), NullLogger<HistoryRepository>.Instance);
        var state = new HistoryState(new LocalHistoryService(repository, NullLogger<LocalHistoryService>.Instance));
        var recorder = new MessageRecorder(state, repository);

        await recorder.Consume(new MessageSent { Address = "fake://broker", Provider = "RabbitMq", Endpoint = "first" });
        state.History.Should().ContainSingle();

        await recorder.Consume(new MessageSent { Address = "fake://broker", Provider = "RabbitMq", Endpoint = "second" });
        state.History!.Select(r => r.EventParameters!["Endpoint"]).Should().Equal("first", "second");
    }

    [Fact(DisplayName = "History recorded before transport properties were kept still replays")]
    public void Older_record_replays()
    {
        var record = new HistoryRecord
        {
            Action = Actions.MessageSent,
            EventParameters = new()
            {
                ["Address"] = "fake://broker",
                ["Endpoint"] = "orders",
                ["Message"] = "{}",
                ["Headers"] = "null",
                ["Properties"] = "{}",
            },
        };

        var message = record.ToMessage(generateIrisHeaders: true);

        message.TransportProperties.Should().BeNull();
        message.HeaderTypes.Should().BeNull();
        message.Headers.Should().BeEmpty();
        message.GenerateIrisHeaders.Should().BeTrue();
    }

    private sealed class SingleFramework(IFramework framework) : IFrameworkProvider
    {
        public IFramework? GetFramework(string name) => name == framework.Name ? framework : null;
    }

    private sealed class EverythingCarryingConnection : RecordingConnection, Iris.Brokers.IHeaderCarrier, Iris.Brokers.ITransportPropertyCarrier
    {
        public int MaxHeaderCount => 10;
        public IReadOnlySet<HeaderDataType> SupportedDataTypes { get; } = Enum.GetValues<HeaderDataType>().ToHashSet();
        public bool IsValidHeaderKey(string key) => true;
        public IReadOnlySet<TransportProperty> SupportedProperties { get; } = Enum.GetValues<TransportProperty>().ToHashSet();
    }
}
