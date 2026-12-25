using Bunit;
using FluentAssertions;
using Iris.Components.History;
using Iris.Components.Messaging;
using Iris.Contracts.Audit;
using Iris.Contracts.Audit.Models;
using Iris.Contracts.Messaging.Models;
using Iris.Contracts.Results;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Mythetech.Framework.Infrastructure.MessageBus;
using NSubstitute;
using Xunit;

namespace Iris.Components.Test.Messaging;

public class RecentHistoryTabListTests : IrisTestContext
{
    private readonly IMessageService _messages = Substitute.For<IMessageService>();
    private readonly IHistoryService _history = Substitute.For<IHistoryService>();
    private Message? _resent;

    public RecentHistoryTabListTests()
    {
        _messages.SendMessageAsync(Arg.Do<Message>(m => _resent = m)).Returns(new Success<bool>(true));

        Services.AddSingleton(_messages);
        Services.AddSingleton(new HistoryState(_history));
        Services.AddSingleton(new MessageState(new MessagingSettings(), Substitute.For<IMessageBus>()));
    }

    private async Task ResendAsync(Dictionary<string, string>? extra = null)
    {
        var details = new Dictionary<string, string>
        {
            ["Address"] = "http://localhost:15672",
            ["Provider"] = "RabbitMq",
            ["Endpoint"] = "orders",
            ["Message"] = "{}",
            ["Headers"] = "{}",
            ["Properties"] = "{}",
        };

        foreach (var (key, value) in extra ?? [])
            details[key] = value;

        _history.GetUserHistoryAsync(Arg.Any<int>(), Arg.Any<int>()).Returns(
        [
            new AuditRecord { Action = Actions.MessageSent, Target = "http://localhost:15672", Details = details },
        ]);

        AddPopoverProvider();
        var cut = Render<RecentHistoryTabList>(p => p.Add(x => x.Instance, new RecentHistoryTabList()));

        await cut.Find("button").ClickAsync(new());
    }

    [Fact(DisplayName = "Re-Send replays an exchange message to the exchange")]
    public async Task Resend_keeps_the_endpoint_type()
    {
        await ResendAsync(new() { ["EndpointType"] = "Exchange" });

        _resent!.MessageType.Should().Be("orders");
        _resent.EndpointType.Should().Be("Exchange");
    }

    [Fact(DisplayName = "A Re-Send that fails says so")]
    public async Task Failed_resend_is_reported()
    {
        _messages.SendMessageAsync(Arg.Any<Message>()).Returns(new Failure<bool>("Connection not found."));

        await ResendAsync();

        Services.GetRequiredService<ISnackbar>().ShownSnackbars.Should().ContainSingle()
            .Which.Severity.Should().Be(Severity.Error);
    }

    [Fact(DisplayName = "A Re-Send that works says so")]
    public async Task Successful_resend_is_reported()
    {
        await ResendAsync();

        Services.GetRequiredService<ISnackbar>().ShownSnackbars.Should().ContainSingle()
            .Which.Severity.Should().Be(Severity.Success);
    }

    [Fact(DisplayName = "A Re-Send that left something out warns about it")]
    public async Task Resend_shows_a_warning()
    {
        _messages.SendMessageAsync(Arg.Any<Message>()).Returns(new Success<bool>(true, "Sent without its headers."));

        await ResendAsync();

        Services.GetRequiredService<ISnackbar>().ShownSnackbars.Should().ContainSingle()
            .Which.Severity.Should().Be(Severity.Warning);
    }

    [Fact(DisplayName = "Re-Send leaves the type open for history recorded without one")]
    public async Task Resend_of_an_older_record_does_not_guess()
    {
        await ResendAsync();

        _resent!.EndpointType.Should().BeNull();
    }
}
