using System.Text;
using Iris.Components.NativeMenu;

namespace Iris.Desktop.NativeMenu;

/// <summary>
/// The id of a connection's "Send Message" item. A menu click hands back only the id, so the
/// address is encoded in a form that can be read out of it again exactly.
/// </summary>
public static class ConnectionMenuId
{
    public static string ForSend(string address) =>
        MenuItemIds.ConnectionsPrefix + Convert.ToHexString(Encoding.UTF8.GetBytes(address)) + MenuItemIds.ConnectionsSendMessageSuffix;

    public static string? AddressOf(string itemId)
    {
        if (!itemId.StartsWith(MenuItemIds.ConnectionsPrefix, StringComparison.Ordinal)
            || !itemId.EndsWith(MenuItemIds.ConnectionsSendMessageSuffix, StringComparison.Ordinal))
            return null;

        return Encoding.UTF8.GetString(Convert.FromHexString(
            itemId[MenuItemIds.ConnectionsPrefix.Length..^MenuItemIds.ConnectionsSendMessageSuffix.Length]));
    }
}
