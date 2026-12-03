using System.Buffers.Binary;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.TownNPCHomes;

public sealed class TownNPCHomesPlugin : BoulderPluginBase
{
    private const int NpcHomePayloadMinLength = 7; // short npcId (2) + short tileX (2) + short tileY (2) + byte changeType (1)
    private const byte HomelessChangeType = 1;

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.townnpchomes",
        "TownNPCHomes",
        new Version(1, 2, 0, 0),
        "Prism (棱镜), YuXue (羽学)",
        "Teleports town NPCs back to their assigned homes via /npchome or immediately when rooms are assigned.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        if (context.PacketService is not null)
        {
            context.PacketService.RegisterFilter(Metadata.Id, OnPacketFilter);
        }
        else
        {
            context.Logger.LogWarning("IPacketService is unavailable; automatic room-assignment teleportation is disabled.");
        }

        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "npchome",
        Permission = "townnpchomes.use",
        Description = "Teleports all housed town NPCs back to their assigned homes.",
        Usage = "/npchome")]
    public async ValueTask NpcHomeCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        if (context is null)
        {
            return;
        }

        if (engine is null)
        {
            ctx.ReplyError("Terraria engine access is unavailable on this server.");
            return;
        }

        int teleported = context.Dispatcher is not null
            ? await context.Dispatcher.InvokeOnMainThreadAsync(
                () => TeleportAllHousedNpcsCore(engine, context.Logger),
                ctx.CancellationToken).ConfigureAwait(false)
            : TeleportAllHousedNpcsCore(engine, context.Logger);

        if (teleported > 0)
        {
            ctx.ReplySuccess($"Teleported {teleported} town NPC(s) back to their homes!");
        }
        else
        {
            ctx.ReplyInfo("No housed town NPCs were found to teleport.");
        }
    }

    private bool OnPacketFilter(
        int clientId,
        PacketDirection direction,
        PacketId packetId,
        ReadOnlySpan<byte> payload,
        out string? rejectReason)
    {
        rejectReason = null;

        if (direction != PacketDirection.Inbound || packetId != PacketId.UpdateNpcHome)
        {
            return true;
        }

        if (!TryReadNpcHomeAssignment(payload, out int npcId, out int tileX, out int tileY))
        {
            return true;
        }

        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        if (context is null || engine is null)
        {
            return true;
        }

        // Enqueue on the main thread so vanilla MessageBuffer case 60 (WorldGen.moveRoom) finishes first.
        context.Server.RunOnMainThread(() => TeleportAssignedNpc(engine, context.Logger, npcId, tileX, tileY));
        return true;
    }

    private static bool TryReadNpcHomeAssignment(ReadOnlySpan<byte> payload, out int npcId, out int tileX, out int tileY)
    {
        npcId = -1;
        tileX = 0;
        tileY = 0;

        if (payload.Length < NpcHomePayloadMinLength)
        {
            return false;
        }

        npcId = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0, 2));
        tileX = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(2, 2));
        tileY = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(4, 2));
        byte changeType = payload[6];

        // Ignore evictions (homeless == true); only react when a room is assigned.
        return changeType != HomelessChangeType && npcId >= 0;
    }

    private static int TeleportAllHousedNpcsCore(IBoulderEngineAccess engine, ILogger logger)
    {
        NPC[] npcs = engine.Npcs;
        int maxNpcs = Math.Min(npcs.Length, Main.maxNPCs);
        int teleportedCount = 0;

        for (int i = 0; i < maxNpcs; i++)
        {
            NPC? npc = npcs[i];
            if (!IsHousedTownNpc(npc))
            {
                continue;
            }

            if (!IsValidHomeTile(engine, npc!.homeTileX, npc.homeTileY))
            {
                continue;
            }

            if (TeleportNpcToTile(engine, logger, npc, npc.homeTileX, npc.homeTileY))
            {
                teleportedCount++;
            }
        }

        return teleportedCount;
    }

    private static void TeleportAssignedNpc(
        IBoulderEngineAccess engine,
        ILogger logger,
        int npcId,
        int packetTileX,
        int packetTileY)
    {
        NPC[] npcs = engine.Npcs;
        if (npcId < 0 || npcId >= npcs.Length || npcId >= Main.maxNPCs)
        {
            return;
        }

        NPC? npc = npcs[npcId];
        if (!IsHousedTownNpc(npc))
        {
            return;
        }

        int targetX = npc!.homeTileX > 0 ? npc.homeTileX : packetTileX;
        int targetY = npc.homeTileY > 0 ? npc.homeTileY : packetTileY;
        if (!IsValidHomeTile(engine, targetX, targetY))
        {
            return;
        }

        TeleportNpcToTile(engine, logger, npc, targetX, targetY);
    }

    private static bool IsHousedTownNpc(NPC? npc) =>
        npc is { active: true, homeless: false } && (npc.townNPC || npc.isLikeATownNPC);

    private static bool IsValidHomeTile(IBoulderEngineAccess engine, int tileX, int tileY) =>
        tileX > 0 && tileY > 0 && tileX < engine.Tiles.Width && tileY < engine.Tiles.Height;

    private static bool TeleportNpcToTile(IBoulderEngineAccess engine, ILogger logger, NPC npc, int tileX, int tileY)
    {
        try
        {
            // Match vanilla Terraria / v1.2.0.0 floor stand math: centered horizontally on floor tile, 0.1px above surface.
            npc.position = new Vector2(
                tileX * 16f + 8f - (npc.width * 0.5f),
                tileY * 16f - npc.height - 0.1f);
            npc.velocity = Vector2.Zero;
            npc.netOffset = Vector2.Zero;
            npc.netUpdate = true;

            engine.SendNetMessage((int)PacketId.NpcUpdate, -1, -1, null, npc.whoAmI);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error teleporting NPC {NpcIndex} to home ({TileX}, {TileY}).", npc.whoAmI, tileX, tileY);
            return false;
        }
    }
}
