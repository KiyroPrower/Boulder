using System.Diagnostics;
using Boulder.Core.Configuration;
using Boulder.Protocol;

namespace Boulder.Core.Firewall;

/// <summary>
/// High-performance inbound packet firewall protecting against packet floods,
/// tile-edit/projectile spam exploits, and oversized/malformed payloads.
/// </summary>
public sealed class PacketFirewallMiddleware : IPacketMiddleware
{
    private const int MaxClients = 256;
    private readonly Func<BoulderConfig.FirewallSettings> _getSettings;
    private readonly Action<int, string>? _onKickClient;
    private readonly ClientBucket[] _buckets = new ClientBucket[MaxClients];

    private struct ClientBucket
    {
        public long WindowStartTicks;
        public int TotalPackets;
        public int TileEditPackets;
        public int ProjectilePackets;
        public int Violations;
    }

    public PacketFirewallMiddleware(
        Func<BoulderConfig.FirewallSettings> getSettings,
        Action<int, string>? onKickClient = null)
    {
        _getSettings = getSettings;
        _onKickClient = onKickClient;
    }

    /// <summary>Observer for dropped packets: (clientId, rawPacketId, packetsInWindow, limit, action).</summary>
    public Action<int, byte, int, int, string>? RateLimited { get; set; }

    public string OwnerId => "boulder.firewall";
    public int Priority => -1000;

    public void ResetClient(int clientId)
    {
        if ((uint)clientId < MaxClients)
        {
            _buckets[clientId] = default;
        }
    }

    public int GetViolations(int clientId) =>
        (uint)clientId < MaxClients ? _buckets[clientId].Violations : 0;

    public void Handle(ref PacketContext context)
    {
        if (context.Direction != PacketDirection.Inbound)
        {
            return;
        }

        BoulderConfig.FirewallSettings settings = _getSettings();
        if (!settings.Enabled)
        {
            return;
        }

        int clientId = context.ClientId;
        if ((uint)clientId >= MaxClients)
        {
            return;
        }

        // 1. Oversized payload protection
        if (context.Payload.Length > settings.MaxPayloadBytes)
        {
            RecordViolation(clientId, settings, $"Oversized packet ({context.Payload.Length} bytes)", ref context);
            return;
        }

        ref ClientBucket bucket = ref _buckets[clientId];
        long now = context.TimestampTicks;

        if (bucket.WindowStartTicks == 0 || Stopwatch.GetElapsedTime(bucket.WindowStartTicks, now).TotalSeconds >= 1.0)
        {
            bucket.WindowStartTicks = now;
            bucket.TotalPackets = 0;
            bucket.TileEditPackets = 0;
            bucket.ProjectilePackets = 0;
        }

        bucket.TotalPackets++;

        // 2. Global packets/sec limit
        if (bucket.TotalPackets > settings.MaxPacketsPerSecond)
        {
            RecordViolation(clientId, settings, $"Packet flood ({bucket.TotalPackets}/s > {settings.MaxPacketsPerSecond}/s)", ref context,
                bucket.TotalPackets, settings.MaxPacketsPerSecond);
            return;
        }

        // 3. High-risk packet category limits
        if (context.PacketId is PacketId.TileEdit or PacketId.PlaceObject or PacketId.LiquidSet)
        {
            bucket.TileEditPackets++;
            if (bucket.TileEditPackets > settings.MaxTileEditsPerSecond)
            {
                RecordViolation(clientId, settings, $"Tile/Liquid spam ({bucket.TileEditPackets}/s)", ref context,
                    bucket.TileEditPackets, settings.MaxTileEditsPerSecond);
                return;
            }
        }
        else if (context.PacketId == PacketId.ProjectileNew)
        {
            bucket.ProjectilePackets++;
            if (bucket.ProjectilePackets > settings.MaxProjectilesPerSecond)
            {
                RecordViolation(clientId, settings, $"Projectile spam ({bucket.ProjectilePackets}/s)", ref context,
                    bucket.ProjectilePackets, settings.MaxProjectilesPerSecond);
                return;
            }
        }
    }

    private void RecordViolation(
        int clientId,
        BoulderConfig.FirewallSettings settings,
        string reason,
        ref PacketContext context,
        int packetsInWindow = 0,
        int limit = 0)
    {
        context.Cancel(reason);
        ref ClientBucket bucket = ref _buckets[clientId];
        bucket.Violations++;

        bool kick = settings.AutoKickFlooders && bucket.Violations >= settings.ViolationsBeforeKick;
        if (limit > 0)
        {
            RateLimited?.Invoke(clientId, context.RawPacketId, packetsInWindow, limit, kick ? "kick" : "drop");
        }

        if (kick)
        {
            bucket.Violations = 0;
            _onKickClient?.Invoke(clientId, $"Kicked by Boulder Packet Firewall: {reason}");
        }
    }
}
