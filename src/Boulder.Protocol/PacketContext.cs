namespace Boulder.Protocol;

/// <summary>
/// Strongly typed envelope passed through Boulder's zero-allocation packet middleware pipeline.
/// </summary>
public ref struct PacketContext
{
    public PacketContext(
        int clientId,
        PacketDirection direction,
        byte rawPacketId,
        ReadOnlySpan<byte> payload,
        long timestampTicks)
    {
        ClientId = clientId;
        Direction = direction;
        RawPacketId = rawPacketId;
        Payload = payload;
        TimestampTicks = timestampTicks;
        IsCancelled = false;
        CancelReason = null;
    }

    public int ClientId { get; }
    public PacketDirection Direction { get; }
    public byte RawPacketId { get; }
    public PacketId PacketId => (PacketId)RawPacketId;
    public ReadOnlySpan<byte> Payload { get; }
    public long TimestampTicks { get; }
    public bool IsCancelled { get; private set; }
    public string? CancelReason { get; private set; }

    public void Cancel(string? reason = null)
    {
        IsCancelled = true;
        CancelReason = reason;
    }
}
