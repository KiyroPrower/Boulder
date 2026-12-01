using Boulder.Protocol;
using Boulder.Protocol.Packets;
using Boulder.Sdk.Diagnostics;
using Boulder.Sdk.Networking;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Networking;

/// <summary>Engine-side transmit operations backing <see cref="PacketService"/>.</summary>
public interface IPacketTransport
{
    void SendRawPacket(int playerIndex, byte[] framedPacket);
    void BroadcastRawPacket(byte[] framedPacket, int excludePlayerIndex);
    void SendNetMessage(PacketId packetId, int remoteClient, int ignoreClient, string? text, int number,
        float number2, float number3, float number4, int number5, int number6, int number7);
}

/// <summary>
/// Typed packet handlers and raw filters. Handlers run in ascending priority (ties by registration order).
/// Modifications are patched into the same payload bytes, so packet length never changes.
/// </summary>
public sealed class PacketService : IPacketService, IOwnerResourceCleaner
{
    private delegate bool Invoker(int clientId, PacketDirection direction, PacketId packetId, Span<byte> payload, out string? reason);

    private sealed record Entry(string OwnerId, int Priority, long Seq, bool IsFilter, PacketDirection Direction, int PacketId, Invoker Invoke);

    private readonly IPacketTransport _transport;
    private readonly ILogger<PacketService> _logger;
    private readonly object _sync = new();
    private volatile Entry[] _entries = [];
    private long _seq;
    private long _dispatched;
    private long _modified;
    private long _rejected;

    public PacketService(IPacketTransport transport, ILogger<PacketService> logger)
    {
        _transport = transport;
        _logger = logger;
    }

    public string ResourceName => "packet handler(s)/filter(s)";

    public bool HasEntries => _entries.Length > 0;

    public void RegisterHandler<TPacket>(
        string ownerId,
        PacketId packetId,
        Action<TypedPacketContext<TPacket>> handler,
        PacketDirection direction = PacketDirection.Inbound,
        int priority = 0) where TPacket : struct
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(handler);
        PacketCodec<TPacket> codec = PacketCodecs.Get<TPacket>()
            ?? throw new NotSupportedException($"No packet codec for '{typeof(TPacket).Name}'. Use RegisterFilter for raw access.");
        if (!codec.PacketIds.Contains(packetId))
        {
            throw new ArgumentException($"'{typeof(TPacket).Name}' does not describe packet {packetId}.", nameof(packetId));
        }

        Add(ownerId, priority, false, direction, (int)packetId, (int clientId, PacketDirection dir, PacketId id, Span<byte> payload, out string? reason) =>
        {
            reason = null;
            if (!codec.TryParse(payload, out TPacket parsed))
            {
                return true; // Malformed for this struct: leave it to the engine's own validation.
            }

            var context = new TypedPacketContext<TPacket>(clientId, dir, id, parsed, payload.ToArray());
            handler(context);
            Interlocked.Increment(ref _dispatched);

            if (context.IsCancelled)
            {
                reason = context.CancelReason ?? $"Cancelled by '{ownerId}'.";
                return false;
            }

            if (context.IsModified)
            {
                if (codec.Patch is null)
                {
                    _logger.LogWarning("'{Owner}' tried to modify read-only packet {Packet}; change ignored.", ownerId, id);
                }
                else
                {
                    TPacket updated = context.Packet;
                    codec.Patch(in updated, payload);
                    Interlocked.Increment(ref _modified);
                    _logger.LogDebug("Packet {Packet} from slot {Client} modified by '{Owner}'.", id, clientId, ownerId);
                }
            }

            return true;
        });
    }

    public void RegisterFilter(string ownerId, PacketFilterCallback filter, int priority = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(filter);
        Add(ownerId, priority, true, PacketDirection.Inbound, -1,
            (int clientId, PacketDirection dir, PacketId id, Span<byte> payload, out string? reason) =>
                filter(clientId, dir, id, payload, out reason));
    }

    /// <summary>True if any filter, or a handler for this packet and direction, is registered.</summary>
    public bool Wants(PacketDirection direction, byte rawPacketId)
    {
        foreach (Entry e in _entries)
        {
            if (e.IsFilter || (e.PacketId == rawPacketId && e.Direction == direction))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Runs filters and handlers. Returns false when the packet must be dropped.</summary>
    public bool Process(int clientId, PacketDirection direction, byte rawPacketId, Span<byte> payload, out string? rejectReason, out string? rejectedBy)
    {
        foreach (Entry e in _entries)
        {
            if (!e.IsFilter && (e.PacketId != rawPacketId || e.Direction != direction))
            {
                continue;
            }

            try
            {
                if (!e.Invoke(clientId, direction, (PacketId)rawPacketId, payload, out string? reason))
                {
                    Interlocked.Increment(ref _rejected);
                    rejectReason = reason ?? $"Rejected by '{e.OwnerId}'.";
                    rejectedBy = e.OwnerId;
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Isolated exception in packet handler owned by '{Owner}'.", e.OwnerId);
            }
        }

        rejectReason = null;
        rejectedBy = null;
        return true;
    }

    public void SendRawPacket(int playerIndex, byte[] framedPacket) => _transport.SendRawPacket(playerIndex, framedPacket);

    public void BroadcastRawPacket(byte[] framedPacket, int excludePlayerIndex = -1) =>
        _transport.BroadcastRawPacket(framedPacket, excludePlayerIndex);

    public void SendNetMessage(PacketId packetId, int remoteClient = -1, int ignoreClient = -1, string? text = null,
        int number = 0, float number2 = 0f, float number3 = 0f, float number4 = 0f, int number5 = 0, int number6 = 0, int number7 = 0) =>
        _transport.SendNetMessage(packetId, remoteClient, ignoreClient, text, number, number2, number3, number4, number5, number6, number7);

    public PacketServiceDiagnostics GetDiagnostics()
    {
        Entry[] entries = _entries;
        return new PacketServiceDiagnostics(
            entries.Count(e => !e.IsFilter),
            entries.Count(e => e.IsFilter),
            Interlocked.Read(ref _dispatched),
            Interlocked.Read(ref _modified),
            Interlocked.Read(ref _rejected));
    }

    public int CleanupOwner(string ownerId)
    {
        lock (_sync)
        {
            Entry[] keep = _entries.Where(e => !string.Equals(e.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)).ToArray();
            int removed = _entries.Length - keep.Length;
            _entries = keep;
            return removed;
        }
    }

    private void Add(string ownerId, int priority, bool isFilter, PacketDirection direction, int packetId, Invoker invoke)
    {
        lock (_sync)
        {
            _entries = _entries
                .Append(new Entry(ownerId, priority, ++_seq, isFilter, direction, packetId, invoke))
                .OrderBy(e => e.Priority).ThenBy(e => e.Seq)
                .ToArray();
        }
    }
}
