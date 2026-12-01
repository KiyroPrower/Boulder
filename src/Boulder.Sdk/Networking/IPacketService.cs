using Boulder.Protocol;

namespace Boulder.Sdk.Networking;

/// <summary>Strongly-typed envelope delivered to registered packet handlers.</summary>
public sealed class TypedPacketContext<TPacket> where TPacket : struct
{
    public TypedPacketContext(int clientId, PacketDirection direction, PacketId packetId, TPacket packet, byte[] rawPayload)
    {
        ClientId = clientId;
        Direction = direction;
        PacketId = packetId;
        Packet = packet;
        RawPayload = rawPayload;
    }

    public int ClientId { get; }
    public PacketDirection Direction { get; }
    public PacketId PacketId { get; }
    public TPacket Packet { get; set; }
    public ReadOnlyMemory<byte> RawPayload { get; }
    public bool IsModified { get; private set; }
    public bool IsCancelled { get; private set; }
    public string? CancelReason { get; private set; }

    /// <summary>Replaces the typed packet value and marks it for safe re-serialization.</summary>
    public void ReplacePacket(TPacket updated)
    {
        Packet = updated;
        IsModified = true;
    }

    /// <summary>Cancels further engine processing or transmission of this packet.</summary>
    public void Cancel(string? reason = null)
    {
        IsCancelled = true;
        CancelReason = reason;
    }
}

/// <summary>Raw packet filter predicate returning false to drop/cancel the packet.</summary>
public delegate bool PacketFilterCallback(int clientId, PacketDirection direction, PacketId packetId, ReadOnlySpan<byte> payload, out string? rejectReason);

/// <summary>Telemetry snapshot for Boulder's high-level <see cref="IPacketService"/>.</summary>
public sealed record PacketServiceDiagnostics(
    int RegisteredTypedHandlers,
    int RegisteredFilters,
    long TypedPacketsDispatched,
    long PacketsModified,
    long PacketsRejectedByValidation);

/// <summary>
/// High-level and raw Terraria packet interception, typed handling, filtering, validation, and transmission service.
/// </summary>
public interface IPacketService
{
    /// <summary>Registers a strongly-typed handler for a specific packet ID and parsed payload struct.</summary>
    void RegisterHandler<TPacket>(
        string ownerId,
        PacketId packetId,
        Action<TypedPacketContext<TPacket>> handler,
        PacketDirection direction = PacketDirection.Inbound,
        int priority = 0) where TPacket : struct;

    /// <summary>Registers a packet filter owned by <paramref name="ownerId"/>.</summary>
    void RegisterFilter(string ownerId, PacketFilterCallback filter, int priority = 0);

    /// <summary>Sends a framed raw packet to a single player slot.</summary>
    void SendRawPacket(int playerIndex, byte[] framedPacket);

    /// <summary>Broadcasts a framed raw packet to all connected players, optionally excluding one slot.</summary>
    void BroadcastRawPacket(byte[] framedPacket, int excludePlayerIndex = -1);

    /// <summary>Invokes Terraria's native <c>NetMessage.SendData</c> safely through the active engine adapter.</summary>
    void SendNetMessage(
        PacketId packetId,
        int remoteClient = -1,
        int ignoreClient = -1,
        string? text = null,
        int number = 0,
        float number2 = 0f,
        float number3 = 0f,
        float number4 = 0f,
        int number5 = 0,
        int number6 = 0,
        int number7 = 0);

    /// <summary>Returns diagnostics for registered typed handlers, filters, modifications, and protocol rejections.</summary>
    PacketServiceDiagnostics GetDiagnostics();
}
