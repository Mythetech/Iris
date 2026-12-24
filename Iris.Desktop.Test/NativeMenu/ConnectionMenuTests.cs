using FluentAssertions;
using Iris.Components.NativeMenu.Commands;
using Iris.Desktop.NativeMenu;
using Microsoft.Extensions.Logging.Abstractions;
using Mythetech.Framework.Infrastructure.MessageBus;
using NSubstitute;

namespace Iris.Desktop.Test.NativeMenu;

public class ConnectionMenuTests
{
    [Theory(DisplayName = "Send Message opens the messaging page on the connection that was clicked")]
    [InlineData("http://localhost:15672")]
    [InlineData("http://localhost:15672/staging")]
    [InlineData("http://localhost:15672/team%2Fa.send")]
    [InlineData("orders.servicebus.windows.net")]
    [InlineData("https://sqs.eu-west-1.amazonaws.com/123456789012")]
    public async Task Send_message_keeps_the_address(string address)
    {
        var bus = Substitute.For<IMessageBus>();
        var dispatcher = new NativeMenuCommandDispatcher(bus, NullLogger<NativeMenuCommandDispatcher>.Instance);

        await dispatcher.HandleMenuItemClickAsync(ConnectionMenuId.ForSend(address));

        await bus.Received(1).PublishAsync(new NavigateTo($"/Messaging?Provider={Uri.EscapeDataString(address)}"));
    }
}
