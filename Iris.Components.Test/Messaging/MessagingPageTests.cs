using Bunit;
using FluentAssertions;
using Iris.Components.Brokers;
using Iris.Components.Messaging;
using Iris.Components.PackageManagement;
using Iris.Components.Shared;
using Iris.Components.Templates;
using Iris.Components.Theme;
using Iris.Contracts.Assemblies;
using Iris.Contracts.Brokers.Models;
using Iris.Contracts.Messaging.Frameworks;
using Iris.Contracts.Results;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using MudBlazor;
using Mythetech.Framework.Infrastructure.Guards;
using Mythetech.Framework.Infrastructure.MessageBus;
using NSubstitute;
using MessagingPage = Iris.Components.Messaging.Messaging;

namespace Iris.Components.Test.Messaging;

/// <summary>The messaging page: which endpoint a send goes to after the connection or the link changes.</summary>
public class MessagingPageTests : IrisTestContext
{
    private const string Staging = "http://staging:15672";
    private const string Production = "http://production:15672";

    private readonly IMessageSendOrchestrator _orchestrator = Substitute.For<IMessageSendOrchestrator>();

    private static EndpointDetails Endpoint(string address, string name, string type = "Queue") =>
        new() { Address = address, Provider = "RabbitMq", Name = name, Type = type };

    public MessagingPageTests()
    {
        var brokers = Substitute.For<IBrokerService>();
        brokers.GetEndpointsAsync().Returns(
        [
            Endpoint(Staging, "orders"), Endpoint(Production, "orders"), Endpoint(Production, "billing"),
        ]);
        var catalog = Substitute.For<IFrameworkCatalog>();
        catalog.GetFrameworksAsync(Arg.Any<string?>(), Arg.Any<int>()).Returns([]);
        var guard = Substitute.For<IJsGuardService>();
        guard.IsReady(Arg.Any<string>()).Returns(true);
        _orchestrator.SendAsync(Arg.Any<SendContext>(), Arg.Any<IProgress<Result<bool>>?>(), Arg.Any<CancellationToken>())
            .Returns(new Success<bool>(true));

        Services.AddSingleton(brokers);
        Services.AddSingleton(catalog);
        Services.AddSingleton(guard);
        Services.AddSingleton(_orchestrator);
        Services.AddSingleton(Substitute.For<IMessageService>());
        Services.AddSingleton(Substitute.For<ITemplatesState>());
        Services.AddSingleton(Substitute.For<ISampleJsonGenerator>());
        Services.AddSingleton(Substitute.For<IPackageService>());
        Services.AddSingleton(Substitute.For<ITemplateResolver>());
        Services.AddSingleton(new MessageState(new MessagingSettings(), Substitute.For<IMessageBus>()));
        Services.AddSingleton<IrisAppState>();
        ComponentFactories.AddStub<OptionsPanel>();
        AddPopoverProvider();
    }

    private IRenderedComponent<MessagingPage> Open(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/Messaging{query}");
        var cut = Render<MessagingPage>();
        cut.WaitForState(() => cut.FindComponent<ProviderSelector>().Instance.Providers is { Count: 2 });
        return cut;
    }

    private static EndpointDetails? Selected(IRenderedComponent<MessagingPage> cut) =>
        cut.FindComponent<EndpointSelector>().Instance.Value;

    private static Task ConnectToAsync(IRenderedComponent<MessagingPage> cut, string address)
    {
        var selector = cut.FindComponent<ProviderSelector>().Instance;
        return cut.InvokeAsync(() => selector.ValueChanged.InvokeAsync(selector.Providers!.Single(p => p.Address == address)));
    }

    [Fact(DisplayName = "Changing the connection drops an endpoint of the old one")]
    public async Task Changing_connection_clears_the_endpoint()
    {
        var cut = Open($"?Provider={Uri.EscapeDataString(Staging)}&Endpoint=orders&Type=Queue");
        Selected(cut)!.Address.Should().Be(Staging);

        await ConnectToAsync(cut, Production);

        Selected(cut).Should().BeNull();
    }

    [Fact(DisplayName = "Choosing the connection an endpoint belongs to keeps the endpoint")]
    public async Task Matching_connection_keeps_the_endpoint()
    {
        var cut = Open("?Endpoint=billing");
        Selected(cut)!.Address.Should().Be(Production);

        await ConnectToAsync(cut, Production);

        Selected(cut)!.Name.Should().Be("billing");
    }

    [Fact(DisplayName = "A link that fits endpoints on several connections selects none of them")]
    public void Ambiguous_link_selects_nothing() =>
        Selected(Open("?Endpoint=orders")).Should().BeNull();

    public static TheoryData<Result<bool>, string, Severity> Results => new()
    {
        { new Success<bool>(true), "Message sent", Severity.Success },
        { new Success<bool>(true, "Sent without its headers."), "Sent without its headers.", Severity.Warning },
        { new Failure<bool>("Connection not found."), "Connection not found.", Severity.Error },
    };

    [Theory(DisplayName = "The result of a send is shown with its message")]
    [MemberData(nameof(Results), DisableDiscoveryEnumeration = true)]
    public async Task Send_result_is_shown(Result<bool> result, string message, Severity severity)
    {
        _orchestrator.SendAsync(Arg.Any<SendContext>(), Arg.Do<IProgress<Result<bool>>?>(p => p!.Report(result)), Arg.Any<CancellationToken>())
            .Returns(result);
        var cut = Open("?Endpoint=billing");
        await ConnectToAsync(cut, Production);
        var button = cut.FindComponents<IrisLoadingButton>().Single(b => b.Instance.LoadingText == "Sending");
        var host = Render<MudSnackbarProvider>();

        await cut.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());

        host.WaitForAssertion(() => host.Markup.Should().Contain(message));
        Services.GetRequiredService<ISnackbar>().ShownSnackbars.Should().ContainSingle().Which.Severity.Should().Be(severity);
    }

    [Fact(DisplayName = "The Send button comes back when a send throws")]
    public async Task Failed_send_releases_the_button()
    {
        _orchestrator.SendAsync(Arg.Any<SendContext>(), Arg.Any<IProgress<Result<bool>>?>(), Arg.Any<CancellationToken>())
            .Returns<Result<bool>>(_ => throw new InvalidOperationException());
        var cut = Open("?Endpoint=billing");
        await ConnectToAsync(cut, Production);
        var button = cut.FindComponents<IrisLoadingButton>().Single(b => b.Instance.LoadingText == "Sending");

        var send = () => cut.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());

        await send.Should().ThrowAsync<InvalidOperationException>();
        button.Instance.Loading.Should().BeFalse();
    }
}
