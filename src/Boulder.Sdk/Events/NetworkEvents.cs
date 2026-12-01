using Boulder.Protocol;

namespace Boulder.Sdk.Events;

/// <summary>Fired when an inbound Terraria packet is received from a client. Payload may be inspected or replaced.</summary>
public sealed class PacketReceivedEvent : CancellableBoulderEvent
{
    private byte[]? _modifiedPayload;

    public PacketReceivedEvent(int clientId, PacketId packetId, byte rawPacketId, byte[] payload)
    {
        ClientId = clientId;
        PacketId = packetId;
        RawPacketId = rawPacketId;
        Payload = payload;
    }

    public int ClientId { get; }
    public PacketId PacketId { get; }
    public byte RawPacketId { get; }
    public ReadOnlyMemory<byte> Payload { get; }
    public byte[]? ModifiedPayload
    {
        get => _modifiedPayload;
        set => SetMutated(ref _modifiedPayload, value, nameof(ModifiedPayload));
    }
}

/// <summary>Fired immediately before an outbound Terraria packet is transmitted to one or more clients.</summary>
public sealed class PacketSendingEvent : CancellableBoulderEvent
{
    private byte[]? _modifiedPayload;

    public PacketSendingEvent(int targetClientId, int ignoreClientId, PacketId packetId, byte rawPacketId, byte[] payload)
    {
        TargetClientId = targetClientId;
        IgnoreClientId = ignoreClientId;
        PacketId = packetId;
        RawPacketId = rawPacketId;
        Payload = payload;
    }

    public int TargetClientId { get; }
    public int IgnoreClientId { get; }
    public PacketId PacketId { get; }
    public byte RawPacketId { get; }
    public ReadOnlyMemory<byte> Payload { get; }
    public byte[]? ModifiedPayload
    {
        get => _modifiedPayload;
        set => SetMutated(ref _modifiedPayload, value, nameof(ModifiedPayload));
    }
}

/// <summary>Fired after an outbound packet buffer has been dispatched to the socket layer.</summary>
public sealed class PacketSentEvent : BoulderEvent
{
    public PacketSentEvent(int targetClientId, PacketId packetId, int byteLength)
    {
        TargetClientId = targetClientId;
        PacketId = packetId;
        ByteLength = byteLength;
    }

    public int TargetClientId { get; }
    public PacketId PacketId { get; }
    public int ByteLength { get; }
}

/// <summary>Fired when an inbound or outbound packet is cancelled or rejected by middleware, firewall, or validation.</summary>
public sealed class PacketRejectedEvent : BoulderEvent
{
    public PacketRejectedEvent(int clientId, PacketDirection direction, byte rawPacketId, string reason, string rejectedBy)
    {
        ClientId = clientId;
        Direction = direction;
        RawPacketId = rawPacketId;
        Reason = reason;
        RejectedBy = rejectedBy;
    }

    public int ClientId { get; }
    public PacketDirection Direction { get; }
    public byte RawPacketId { get; }
    public string Reason { get; }
    public string RejectedBy { get; }
}

/// <summary>Fired when a remote network socket connection is accepted on a client slot.</summary>
public sealed class ConnectionEstablishedEvent : BoulderEvent
{
    public ConnectionEstablishedEvent(int clientId, string ipAddress)
    {
        ClientId = clientId;
        IpAddress = ipAddress;
    }

    public int ClientId { get; }
    public string IpAddress { get; }
}

/// <summary>Fired when a remote client socket is closed and reset.</summary>
public sealed class ConnectionClosedEvent : BoulderEvent
{
    public ConnectionClosedEvent(int clientId, string ipAddress, string reason)
    {
        ClientId = clientId;
        IpAddress = ipAddress;
        Reason = reason;
    }

    public int ClientId { get; }
    public string IpAddress { get; }
    public string Reason { get; }
}

/// <summary>Fired during Terraria protocol version and packet structure validation.</summary>
public sealed class ProtocolValidationEvent : CancellableBoulderEvent
{
    public ProtocolValidationEvent(int clientId, string clientVersion, string serverVersion, bool isCompatible)
    {
        ClientId = clientId;
        ClientVersion = clientVersion;
        ServerVersion = serverVersion;
        IsCompatible = isCompatible;
    }

    public int ClientId { get; }
    public string ClientVersion { get; }
    public string ServerVersion { get; }
    public bool IsCompatible { get; }
}

/// <summary>Fired when a client exceeds packet rate limits in the firewall or custom filter.</summary>
public sealed class PacketRateLimitedEvent : BoulderEvent
{
    public PacketRateLimitedEvent(int clientId, byte rawPacketId, int packetsInWindow, int limit, string actionTaken)
    {
        ClientId = clientId;
        RawPacketId = rawPacketId;
        PacketsInWindow = packetsInWindow;
        Limit = limit;
        ActionTaken = actionTaken;
    }

    public int ClientId { get; }
    public byte RawPacketId { get; }
    public int PacketsInWindow { get; }
    public int Limit { get; }
    public string ActionTaken { get; }
}
