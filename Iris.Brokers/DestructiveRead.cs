using Iris.Brokers.Models;
using Iris.Contracts.Messaging;

namespace Iris.Brokers;

/// <summary>
/// Turns a locked batch into a destructive read without ever removing a message the caller
/// does not get back, for the brokers that remove messages in a separate call.
/// </summary>
internal static class DestructiveRead
{
    private const string NotRemoved = "The broker did not confirm the delete, so this message may still be in the queue.";

    /// <summary>
    /// Maps the whole batch before removing any of it. A failed removal marks its message with
    /// <see cref="IrisHeaders.NotRemoved"/>, because throwing would hide the ones already removed.
    /// </summary>
    public static async Task<IReadOnlyList<ReceivedMessage>> CompleteAsync<T>(
        IReadOnlyList<T> batch, Func<T, ReceivedMessage> map, Func<T, Task> remove, CancellationToken cancellationToken)
    {
        var messages = batch.Select(map).ToList();

        // The last point to stop at: once removal starts, every message has to reach the caller.
        cancellationToken.ThrowIfCancellationRequested();

        return await Task.WhenAll(batch.Zip(messages, (item, message) => RemoveAsync(message, () => remove(item))));
    }

    /// <summary>The same guarantee for a broker that removes a whole batch in one call.</summary>
    public static async Task<IReadOnlyList<ReceivedMessage>> CompleteAllAsync<T>(
        IReadOnlyList<T> batch, Func<T, ReceivedMessage> map, Func<Task> removeAll, CancellationToken cancellationToken)
    {
        var messages = batch.Select(map).ToList();

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await removeAll();
            return messages;
        }
        catch (Exception)
        {
            return messages.Select(MarkNotRemoved).ToList();
        }
    }

    private static async Task<ReceivedMessage> RemoveAsync(ReceivedMessage message, Func<Task> remove)
    {
        try
        {
            await remove();
            return message;
        }
        catch (Exception)
        {
            return MarkNotRemoved(message);
        }
    }

    private static ReceivedMessage MarkNotRemoved(ReceivedMessage message) => message with
    {
        Headers = new Dictionary<string, string>(message.Headers) { [IrisHeaders.NotRemoved] = NotRemoved },
    };
}
