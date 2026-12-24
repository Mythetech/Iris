using Bunit;
using FluentAssertions;
using Iris.Components.Home;
using Iris.Components.Brokers;
using Iris.Contracts.Results;
using Iris.Contracts.Brokers.Endpoints;
using Iris.Contracts.Brokers.Models;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Mythetech.Framework.Infrastructure.Initialization;
using NSubstitute;

namespace Iris.Components.Test;

public class HomePageTests : IrisTestContext
{
    private IBrokerService _mockBrokerService;
    private IAsyncInitializationHost _mockInitializationHost;

    public HomePageTests()
    {
        _mockBrokerService = Substitute.For<IBrokerService>();
        Services.AddSingleton(_mockBrokerService);

        _mockInitializationHost = Substitute.For<IAsyncInitializationHost>();
        _mockInitializationHost.InitializeAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        Services.AddSingleton(_mockInitializationHost);

        AddPopoverProvider();
    }

    [Fact(DisplayName = "Can render Home Page")]
    public void Can_Render_HomePage()
    {
        // Arrange
        string provider = "FakeProvider";
        string address = "fakeprovider.messagebus.test";

        _mockBrokerService.GetSupportedProvidersAsync().Returns(new List<SupportedProvider>()
        {
           new()
           {
               Name = provider,
           },
        });

        _mockBrokerService.GetProvidersAsync().Returns(new List<Provider>()
        {
            new()
            {
                Name = provider,
                Address = address,
                Endpoints = 2,
            }
        });

        _mockBrokerService.GetEndpointsAsync().Returns(new List<EndpointDetails>()
        {
            new()
            {
                Provider = provider,
                Address = address,
                Name = "endpoint-one",
                Type = "Queue",
            },
            new()
            {
                Provider = provider,
                Address = address,
                Name = "endpoint-two",
                Type = "Topic",
            },
        });

        // Act
        var component = Render<Iris.Components.Home.Home>();

        // Assert
        component.Should().NotBeNull();

        component.FindComponent<ConnectionDoughnut>().Should().NotBeNull();
        component.FindComponent<ProviderCarousel>().Should().NotBeNull();
        component.FindComponent<ProviderEndpointBarChart>().Should().NotBeNull();
        component.FindComponent<ProviderEndpointCard>().Should().NotBeNull();
    }

    private sealed class HomeAfterAdding : Iris.Components.Home.Home
    {
        public Task AddedAsync(CreateConnection.CreateConnectionResponse connection) =>
            HandleConnectionResultAsync(new Success<CreateConnection.CreateConnectionResponse>(connection));
    }

    [Fact(DisplayName = "Adding a connection again refreshes its endpoints instead of listing them twice")]
    public async Task Adding_again_does_not_duplicate()
    {
        const string broker = "http://localhost:15672";
        EndpointDetails Queue(string name) => new() { Provider = "RabbitMq", Address = broker, Name = name, Type = "Queue" };
        _mockBrokerService.GetSupportedProvidersAsync().Returns([]);
        _mockBrokerService.GetProvidersAsync().Returns([new Provider { Name = "RabbitMq", Address = broker }]);
        _mockBrokerService.GetEndpointsAsync().Returns([Queue("orders")]);
        var component = Render<HomeAfterAdding>();

        await component.InvokeAsync(() => component.Instance.AddedAsync(
            new CreateConnection.CreateConnectionResponse(true, broker, [Queue("orders"), Queue("payments")])));

        component.FindComponent<ProviderEndpointCard>().Instance.Endpoints
            .Select(e => e.Name).Should().Equal("orders", "payments");
        component.FindComponent<ProviderCarousel>().Instance.Providers.Should().ContainSingle();
    }

    [Fact(DisplayName = "The endpoint list shows the active connection only, not another virtual host on its broker")]
    public void Endpoints_of_another_vhost_are_not_listed()
    {
        const string broker = "http://localhost:15672";
        _mockBrokerService.GetSupportedProvidersAsync().Returns([]);
        _mockBrokerService.GetProvidersAsync().Returns(
        [
            new Provider { Name = "RabbitMq", Address = broker },
            new Provider { Name = "RabbitMq", Address = $"{broker}/staging" },
        ]);
        _mockBrokerService.GetEndpointsAsync().Returns(
        [
            new EndpointDetails { Provider = "RabbitMq", Address = broker, Name = "orders", Type = "Queue" },
            new EndpointDetails { Provider = "RabbitMq", Address = $"{broker}/staging", Name = "staging-orders", Type = "Queue" },
        ]);

        var component = Render<Iris.Components.Home.Home>();

        component.FindComponent<ProviderEndpointCard>().Instance.Endpoints
            .Select(e => e.Name).Should().Equal("orders");
    }

    [Fact(DisplayName = "Can render Home Page loading states")]
    public void Can_Render_HomePage_Loaders()
    {
        // Arrange
        var spcs = new TaskCompletionSource<List<SupportedProvider>>();
        var pcs = new TaskCompletionSource<List<Provider>>();
        var ecs = new TaskCompletionSource<List<EndpointDetails>>();


        _mockBrokerService.GetSupportedProvidersAsync().Returns(spcs.Task);
        _mockBrokerService.GetProvidersAsync().Returns(pcs.Task);
        _mockBrokerService.GetEndpointsAsync().Returns(ecs.Task);


        // Act
        var component = Render<Iris.Components.Home.Home>();

        // Assert
        component.Should().NotBeNull();

        component.FindComponent<ConnectionDoughnutLoader>().Should().NotBeNull();
        component.FindComponent<ProviderCarouselLoader>().Should().NotBeNull();
        component.FindComponent<ProviderEndpointBarChartLoader>().Should().NotBeNull();
        component.FindComponent<ProviderEndpointCardLoader>().Should().NotBeNull();
    }

    [Fact(DisplayName = "Can filter endpoints by type")]
    public async Task Can_Filter_Endpoints_By_Type()
    {
        // Arrange
        string provider = "FakeProvider";
        string address = "fakeprovider.messagebus.test";

        _mockBrokerService.GetSupportedProvidersAsync().Returns(new List<SupportedProvider>()
    {
        new()
        {
            Name = provider,
        },
    });

        _mockBrokerService.GetProvidersAsync().Returns(new List<Provider>()
    {
        new()
        {
            Name = provider,
            Address = address,
            Endpoints = 2,
        }
    });

        _mockBrokerService.GetEndpointsAsync().Returns(new List<EndpointDetails>()
    {
        new()
        {
            Provider = provider,
            Address = address,
            Name = "endpoint-one",
            Type = "Queue",
        },
        new()
        {
            Provider = provider,
            Address = address,
            Name = "endpoint-two",
            Type = "Topic",
        },
    });

        var component = Render<Iris.Components.Home.Home>();
        var original = component.FindComponent<ProviderEndpointCard>();
        original.FindAll(".mud-table-row").Count.Should().Be(4);

        // Act
        var endpointBarChart = component.FindComponent<ProviderEndpointBarChart>();
        var chip = component.FindComponent<IrisChip>();

        await component.InvokeAsync(chip.Instance.ClickAsync);

        // Assert
        var card = component.FindComponent<ProviderEndpointCard>();
        card.FindAll(".mud-table-row").Count.Should().Be(3);
    }
}
