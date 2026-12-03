using System.Buffers.Binary;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.GameContent.NetModules;
using Terraria.Net;

namespace Boulder.Plugin.MapTp;

public sealed class MapTpPlugin : BoulderPluginBase
{
    public const string PermissionAllowSolid = "maptp";
    public const string PermissionBlockSolid = "maptp.noclip";

    private const int PingPayloadMinLength = 10; // ushort moduleId (2) + float x (4) + float y (4)

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.maptp",
        "MapTp",
        new Version(1, 0, 5, 1),
        "Nova4334, GanDiXiEn (肝帝熙恩)",
        "Allows permitted players to teleport to map ping locations with optional solid-block collision checks.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        if (context.PacketService is null)
        {
            context.Logger.LogWarning("IPacketService is unavailable; MapTp will not intercept map pings.");
            return ValueTask.CompletedTask;
        }

        context.PacketService.RegisterFilter(Metadata.Id, OnPacketFilter);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    private bool OnPacketFilter(
        int clientId,
        PacketDirection direction,
        PacketId packetId,
        ReadOnlySpan<byte> payload,
        out string? rejectReason)
    {
        rejectReason = null;

        if (direction != PacketDirection.Inbound || packetId != PacketId.LoadNetModule)
        {
            return true;
        }

        if (!TryReadPingTileCoords(payload, out int tileX, out int tileY))
        {
            return true;
        }

        IPluginContext? context = _context;
        if (context is null)
        {
            return true;
        }

        IBoulderPlayer? player = context.Server.GetPlayer(clientId);
        if (player is null || !player.IsConnected)
        {
            return true;
        }

        bool allowSolid = player.HasPermission(PermissionAllowSolid);
        bool blockSolid = player.HasPermission(PermissionBlockSolid);
        if (!allowSolid && !blockSolid)
        {
            return true;
        }

        context.Server.RunOnMainThread(() => TryTeleportPlayer(player, tileX, tileY, allowSolid));
        return true;
    }

    private static bool TryReadPingTileCoords(ReadOnlySpan<byte> payload, out int tileX, out int tileY)
    {
        tileX = 0;
        tileY = 0;

        if (payload.Length < PingPayloadMinLength)
        {
            return false;
        }

        ushort moduleId = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        if (moduleId != NetManager.Instance.GetId<NetPingModule>())
        {
            return false;
        }

        float rawX = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(2, 4));
        float rawY = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(6, 4));
        if (!float.IsFinite(rawX) || !float.IsFinite(rawY))
        {
            return false;
        }

        tileX = (int)rawX;
        tileY = (int)rawY;
        return true;
    }

    private void TryTeleportPlayer(IBoulderPlayer player, int tileX, int tileY, bool allowSolid)
    {
        if (!player.IsConnected)
        {
            return;
        }

        IBoulderEngineAccess? engine = _engine;
        if (engine is null)
        {
            player.Teleport(tileX, tileY);
            return;
        }

        if (!engine.Tiles.InBounds(tileX, tileY))
        {
            player.SendError("Selected map location is outside the world bounds.");
            return;
        }

        if (!allowSolid && IsSolidTile(engine, tileX, tileY))
        {
            player.SendError(
                "You are attempting to teleport into a solid block. Please select an open location on the map and try again.");
            return;
        }

        player.Teleport(tileX, tileY);
    }

    private static bool IsSolidTile(IBoulderEngineAccess engine, int tileX, int tileY)
    {
        ITile? tile = engine.Tiles.GetTile(tileX, tileY);
        if (tile is null || !tile.active())
        {
            return false;
        }

        int tileType = tile.type;
        return (uint)tileType < (uint)Main.tileSolid.Length && Main.tileSolid[tileType];
    }
}
