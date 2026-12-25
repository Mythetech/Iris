using Iris.Contracts.Results;
using MudBlazor;

namespace Iris.Components.Messaging;

public static class SendResultExtensions
{
    /// <summary>What to tell the user about a send. A success with a message left something out.</summary>
    public static (string Message, Severity Severity) ToNotification(this Result<bool> result)
    {
        if (result.Error || !result.Value)
            return (string.IsNullOrWhiteSpace(result.Message) ? "Send failed" : result.Message, Severity.Error);

        return string.IsNullOrWhiteSpace(result.Message)
            ? ("Message sent", Severity.Success)
            : (result.Message, Severity.Warning);
    }
}
