namespace Iris.Contracts.Messaging;

public static class IrisHeaders
{
    public static string Key { get; } = "iris-key";

    /// <summary>Marks a received message the broker did not confirm removing.</summary>
    public const string NotRemoved = "iris.not_removed";
}