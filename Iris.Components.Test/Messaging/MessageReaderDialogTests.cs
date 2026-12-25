using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Iris.Components.Brokers;
using Iris.Components.Messaging;
using Iris.Contracts.Brokers.Models;
using Iris.Contracts.Messaging;
using Iris.Contracts.Messaging.Models;
using Iris.Contracts.Results;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using NSubstitute;
using Xunit;

namespace Iris.Components.Test.Messaging;

public class MessageReaderDialogTests : IrisTestContext
{
    private readonly IMessageService _messages = Substitute.For<IMessageService>();
    private readonly BrokerOperationSettings _settings = new();

    private static readonly EndpointDetails Queue = new()
    {
        Name = "orders",
        Address = "http://127.0.0.1:15672",
        Provider = "rabbitmq",
        Type = "Queue",
    };

    public MessageReaderDialogTests()
    {
        _messages.ReceiveMessagesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new Success<IReadOnlyList<ReceivedMessageDto>>([]));

        Services.AddSingleton(_messages);
        Services.AddSingleton(_settings);
    }

    // MudDialog renders through the provider rather than in place, so the reader produces
    // no markup at all unless it is shown the way the app shows it.
    private async Task<IRenderedComponent<MudDialogProvider>> ShowReaderAsync(bool canReadDeadLetters = false)
    {
        AddPopoverProvider();

        var provider = Render<MudDialogProvider>();
        var dialogs = Services.GetRequiredService<IDialogService>();

        var parameters = new DialogParameters
        {
            { nameof(MessageReaderDialog.Endpoint), Queue },
            { nameof(MessageReaderDialog.Capabilities), new ReaderCapabilitiesDto(false, true, false, canReadDeadLetters, 0, 10) },
        };

        await provider.InvokeAsync(() => dialogs.ShowAsync<MessageReaderDialog>("Read orders", parameters));

        return provider;
    }

    private static IElement ButtonSaying(IRenderedComponent<MudDialogProvider> provider, string text) =>
        provider.FindAll("button").Single(b => b.TextContent.Contains(text, StringComparison.Ordinal));

    [Fact(DisplayName = "Confirms before a destructive receive when the setting is on")]
    public async Task Confirms_when_the_setting_is_on()
    {
        _settings.RequireConfirmationOnDestructiveRead = true;

        var provider = await ShowReaderAsync();

        // Held rather than awaited inline: the click handler is sitting on the confirm
        // dialog's result, so it only completes once the prompt below is answered.
        var click = ButtonSaying(provider, "Receive").ClickAsync(new());

        provider.Markup.Should().Contain("Confirm receive");

        await ButtonSaying(provider, "Cancel").ClickAsync(new());
        await click;

        await _messages.DidNotReceive()
            .ReceiveMessagesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    // Timed out rather than left to hang: if the guard is ever removed, the click
    // handler blocks on a confirm dialog nobody answers, and a hung CI run is a worse
    // signal than a failed assertion.
    [Fact(DisplayName = "Receives without confirming when the setting is off", Timeout = 15000)]
    public async Task Skips_the_prompt_when_the_setting_is_off()
    {
        // The setting shipped in the Settings dialog and was read nowhere in the repo, so
        // turning it off changed nothing and the prompt appeared on every receive.
        _settings.RequireConfirmationOnDestructiveRead = false;

        var provider = await ShowReaderAsync();

        await ButtonSaying(provider, "Receive").ClickAsync(new());

        provider.Markup.Should().NotContain("Confirm receive");
        await _messages.Received(1).ReceiveMessagesAsync(Queue.Address, Queue.Name, Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    private async Task<IRenderedComponent<MudDialogProvider>> ShowDeadLettersAsync(Result<string?> deadLetterQueue)
    {
        _messages.GetDeadLetterQueueNameAsync(Queue.Address, Queue.Name).Returns(deadLetterQueue);

        var provider = await ShowReaderAsync(canReadDeadLetters: true);
        await provider.Find("input[type=checkbox]").ChangeAsync(new() { Value = true });
        return provider;
    }

    [Fact(DisplayName = "The dead-letter prompt names the queue that loses messages, and says it may be shared")]
    public async Task Dead_letter_prompt_names_the_queue()
    {
        var provider = await ShowDeadLettersAsync(new Success<string?>("shared.dlq"));

        var click = ButtonSaying(provider, "Receive").ClickAsync(new());

        provider.Markup.Should().Contain("shared.dlq").And.Contain("other queues");

        await ButtonSaying(provider, "Cancel").ClickAsync(new());
        await click;

        await _messages.DidNotReceiveWithAnyArgs().ReceiveDeadLetterMessagesAsync(default!, default!, default);
    }

    [Fact(DisplayName = "A dead-letter queue that cannot be told apart is reported, not offered", Timeout = 15000)]
    public async Task Ambiguous_dead_letter_queue_stops_the_receive()
    {
        var provider = await ShowDeadLettersAsync(new Failure<string?>("bound to: a.dlq, b.dlq"));

        await ButtonSaying(provider, "Receive").ClickAsync(new());

        provider.Markup.Should().NotContain("Confirm receive");
        Services.GetRequiredService<ISnackbar>().ShownSnackbars.Should().ContainSingle()
            .Which.Message.Should().Contain("a.dlq");
        await _messages.DidNotReceiveWithAnyArgs().ReceiveDeadLetterMessagesAsync(default!, default!, default);
    }

    [Fact(DisplayName = "A message the broker kept is pointed out", Timeout = 15000)]
    public async Task Messages_left_in_the_queue_are_pointed_out()
    {
        _settings.RequireConfirmationOnDestructiveRead = false;
        _messages.ReceiveMessagesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new Success<IReadOnlyList<ReceivedMessageDto>>(
            [
                new() { Body = "gone" },
                new() { Body = "kept", Headers = new() { [IrisHeaders.NotRemoved] = "" } },
            ]));

        var provider = await ShowReaderAsync();
        await ButtonSaying(provider, "Receive").ClickAsync(new());

        Services.GetRequiredService<ISnackbar>().ShownSnackbars.Should().ContainSingle()
            .Which.Message.Should().StartWith("1 of 2 messages");
    }

    [Fact(DisplayName = "A received message shows its properties as well as its headers", Timeout = 15000)]
    public async Task Properties_are_shown()
    {
        _settings.RequireConfirmationOnDestructiveRead = false;
        _messages.ReceiveMessagesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new Success<IReadOnlyList<ReceivedMessageDto>>(
            [
                new() { Body = "x", Headers = new() { ["SenderId"] = "me" }, Properties = new() { ["tenant"] = "acme" }, CorrelationId = "corr-1", ContentType = "text/plain" },
            ]));

        var provider = await ShowReaderAsync();
        await ButtonSaying(provider, "Receive").ClickAsync(new());
        await provider.Find(".mud-expand-panel-header").ClickAsync(new());
        await provider.FindAll(".mud-link").Single(t => t.TextContent.Contains("Properties")).ClickAsync(new());

        provider.Markup.Should().Contain("tenant").And.Contain("acme").And.Contain("corr-1").And.Contain("text/plain");
    }

    [Fact(DisplayName = "What the prompt named is what is read, whatever changes while it is looked up", Timeout = 15000)]
    public async Task The_prompt_and_the_read_agree()
    {
        var lookup = new TaskCompletionSource<Result<string?>>();
        var provider = await ShowReaderAsync(canReadDeadLetters: true);
        _messages.GetDeadLetterQueueNameAsync(Queue.Address, Queue.Name).ReturnsForAnyArgs(lookup.Task);
        await provider.Find("input[type=checkbox]").ChangeAsync(new() { Value = true });

        var click = ButtonSaying(provider, "Receive").ClickAsync(new());
        await provider.Find("input[type=checkbox]").ChangeAsync(new() { Value = false });
        await provider.InvokeAsync(() => lookup.SetResult(new Success<string?>("orders.dlq")));
        provider.WaitForAssertion(() => provider.Markup.Should().Contain("from orders.dlq"));

        await provider.FindAll("button").Last(b => b.TextContent.Trim() == "Receive").ClickAsync(new());
        await click;

        await _messages.ReceivedWithAnyArgs(1).ReceiveDeadLetterMessagesAsync(default!, default!, default, default);
        await _messages.DidNotReceiveWithAnyArgs().ReceiveMessagesAsync(default!, default!, default, default);
    }

    [Fact(DisplayName = "Closing the reader stops a receive that is still waiting", Timeout = 15000)]
    public async Task Closing_cancels_the_receive()
    {
        _settings.RequireConfirmationOnDestructiveRead = false;
        var waiting = new TaskCompletionSource<Result<IReadOnlyList<ReceivedMessageDto>>>();
        var token = CancellationToken.None;
        _messages.ReceiveMessagesAsync(default!, default!, default, default).ReturnsForAnyArgs(call =>
        {
            token = call.Arg<CancellationToken>();
            return waiting.Task;
        });

        var provider = await ShowReaderAsync();
        var click = ButtonSaying(provider, "Receive").ClickAsync(new());
        await ButtonSaying(provider, "Close").ClickAsync(new());

        provider.WaitForAssertion(() => token.IsCancellationRequested.Should().BeTrue());

        waiting.SetCanceled(token);
        await click;
    }
}
