namespace Shop.Infrastructure;
public static class PartitionKey
{
    public const int Partitions = 3;

    public static string For(Guid orderId)
    {
        Span<byte> bytes = stackalloc byte[16];
        orderId.TryWriteBytes(bytes);

        uint hash = 2166136261;
        foreach (var b in bytes)
        {
            hash ^= b;
            hash *= 16777619;
        }
        return (hash % Partitions).ToString();
    }
}
