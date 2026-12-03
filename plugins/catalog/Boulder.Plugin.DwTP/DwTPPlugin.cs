using Boulder.Engine.Api;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.DwTP;

public sealed class DwTPPlugin : BoulderPluginBase
{
    private sealed record TileLocation(int X, int Y);
    private sealed record LandmarkSpec(
        string Label,
        string NotFoundMessage,
        int OffsetX,
        int OffsetY,
        Func<ITile, bool> Predicate);

    private static readonly LandmarkSpec TempleSpec = new(
        "the Jungle Temple",
        "Jungle Temple was not found in this world.",
        6,
        -3,
        static t => t.active() &&
                    ((t.type == TileID.ClosedDoor && t.wall == WallID.LihzahrdBrickUnsafe) ||
                     t.type == TileID.LihzahrdAltar));

    private static readonly LandmarkSpec BulbSpec = new(
        "a Plantera's Bulb",
        "Plantera's Bulb has not spawned yet; unable to locate Bulb coordinates.",
        0,
        -3,
        static t => t.active() && t.type == TileID.PlanteraBulb);

    private static readonly RgbaColor MenuColor = new(247, 244, 150);
    private static readonly RgbaColor TeleportColor = new(222, 192, 223);

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private volatile TileLocation? _lastBossKill;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.dwtp",
        "DwTP",
        new Version(1, 0, 3, 1),
        "YuXue (羽学)",
        "Teleports players to world landmarks: Shimmer, Jungle Temple, Plantera's Bulb, Dungeon, or the last Boss Treasure Bag.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        context.Subscribe<NpcKilledEvent>(OnNpcKilled);
        context.RegisterCommands(this);

        context.Logger.LogInformation("DwTP enabled (engineAccess={HasEngine}).", _engine is not null);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _lastBossKill = null;
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "dw",
        Permission = "dw.use",
        Description = "Teleport to Shimmer, Jungle Temple, Plantera's Bulb, Dungeon, or last Boss Treasure Bag.",
        Usage = "/dw <wg|shimmer|sm|temple|hb|bulb|dl|dungeon|bag|treasure>",
        PlayerOnly = true)]
    public async Task DwCommandAsync(CommandContext ctx)
    {
        IPluginContext? context = _context;
        IBoulderPlayer? player = ctx.Player;
        if (context is null || player is null)
        {
            return;
        }

        if (ctx.Args.Count != 1)
        {
            SendHelp(ctx);
            return;
        }

        string target = ctx.Args[0].Trim().ToLowerInvariant();
        if (target is "bag" or "treasure" or "treasurebag")
        {
            TeleportToBossBag(ctx, player);
            return;
        }

        if (_engine is null)
        {
            ctx.ReplyError("DwTP landmark scanning requires an active Terraria engine.");
            return;
        }

        Action scanAction = () => DispatchLandmarkTeleport(ctx, context, _engine, player, target);
        if (context.Dispatcher is not null)
        {
            await context.Dispatcher.InvokeOnMainThreadAsync(scanAction, ctx.CancellationToken).ConfigureAwait(false);
        }
        else
        {
            context.Server.RunOnMainThread(scanAction);
        }
    }

    private void OnNpcKilled(NpcKilledEvent e)
    {
        if (!e.IsBoss)
        {
            return;
        }

        int tileX = (int)(e.X / 16f);
        int tileY = (int)(e.Y / 16f);
        _lastBossKill = new TileLocation(tileX, tileY);
    }

    private void DispatchLandmarkTeleport(
        CommandContext ctx,
        IPluginContext context,
        IBoulderEngineAccess engine,
        IBoulderPlayer player,
        string target)
    {
        if (!player.IsConnected)
        {
            return;
        }

        switch (target)
        {
            case "wg":
            case "wgh":
            case "shimmer":
                TeleportToShimmer(ctx, context, engine, player);
                break;
            case "sm":
            case "temple":
                TeleportToTileLandmark(ctx, engine, player, TempleSpec);
                break;
            case "hb":
            case "bulb":
                TeleportToTileLandmark(ctx, engine, player, BulbSpec);
                break;
            case "dl":
            case "dungeon":
                TeleportToDungeon(ctx, engine, player);
                break;
            default:
                SendHelp(ctx);
                break;
        }
    }

    private static void TeleportToShimmer(
        CommandContext ctx,
        IPluginContext context,
        IBoulderEngineAccess engine,
        IBoulderPlayer player)
    {
        IGuardedTileAccess tiles = engine.Tiles;
        if (!TryFindTile(tiles, static t => t.liquid > 0 && t.liquidType() == LiquidID.Shimmer, out int x, out int y))
        {
            ctx.Reply("Shimmer was not found in this world.", TeleportColor);
            return;
        }

        ITile? floor = tiles.GetTile(x, y);
        if (floor is not null && !floor.active())
        {
            engine.PlaceTile(x, y, TileID.GrayBrick, mute: false, forced: true, player: -1, style: 0, sync: true);
            context.Server.World?.SyncSectionToAll(Math.Max(0, x - 1), Math.Max(0, y - 1), 3, 3);
        }

        int destX = ClampCoord(x, tiles.Width);
        int destY = ClampCoord(y - 3, tiles.Height);
        player.Teleport(destX, destY);
        ctx.Reply($"Teleported you near the Shimmer (<{destX}, {destY}>).", TeleportColor);
    }

    private static void TeleportToTileLandmark(
        CommandContext ctx,
        IBoulderEngineAccess engine,
        IBoulderPlayer player,
        LandmarkSpec spec)
    {
        IGuardedTileAccess tiles = engine.Tiles;
        if (!TryFindTile(tiles, spec.Predicate, out int x, out int y))
        {
            ctx.Reply(spec.NotFoundMessage, TeleportColor);
            return;
        }

        int destX = ClampCoord(x + spec.OffsetX, tiles.Width);
        int destY = ClampCoord(y + spec.OffsetY, tiles.Height);
        player.Teleport(destX, destY);
        ctx.Reply($"Teleported you near {spec.Label} (<{destX}, {destY}>).", TeleportColor);
    }

    private static void TeleportToDungeon(CommandContext ctx, IBoulderEngineAccess engine, IBoulderPlayer player)
    {
        NPC[] npcs = engine.Npcs;
        for (int i = 0; i < npcs.Length; i++)
        {
            NPC? npc = npcs[i];
            if (npc is not { active: true })
            {
                continue;
            }

            if (npc.type == NPCID.OldMan || npc.type == NPCID.CultistArcherBlue)
            {
                int destX = ClampCoord((int)(npc.position.X / 16f), engine.Tiles.Width);
                int destY = ClampCoord((int)(npc.position.Y / 16f), engine.Tiles.Height);
                player.Teleport(destX, destY);
                ctx.Reply($"Teleported you near the Dungeon (<{destX}, {destY}>).", TeleportColor);
                return;
            }
        }

        ctx.Reply("Dungeon Guardian defeated or Cultists not active; unable to locate Dungeon coordinates.", TeleportColor);
    }

    private void TeleportToBossBag(CommandContext ctx, IBoulderPlayer player)
    {
        TileLocation? location = _lastBossKill;
        if (location is null)
        {
            ctx.Reply("No boss has been defeated yet; unable to locate a Treasure Bag.", TeleportColor);
            return;
        }

        int destX = _engine is not null ? ClampCoord(location.X, _engine.Tiles.Width) : location.X;
        int destY = _engine is not null ? ClampCoord(location.Y, _engine.Tiles.Height) : location.Y;
        player.Teleport(destX, destY);
        ctx.Reply($"Teleported you near the Treasure Bag (<{destX}, {destY}>).", TeleportColor);
    }

    private static bool TryFindTile(
        IGuardedTileAccess tiles,
        Func<ITile, bool> predicate,
        out int foundX,
        out int foundY)
    {
        int width = tiles.Width;
        int height = tiles.Height;
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                ITile? tile = tiles.GetTile(x, y);
                if (tile is not null && predicate(tile))
                {
                    foundX = x;
                    foundY = y;
                    return true;
                }
            }
        }

        foundX = 0;
        foundY = 0;
        return false;
    }

    private static int ClampCoord(int value, int limit) =>
        limit > 2 ? Math.Clamp(value, 1, limit - 2) : value;

    private static void SendHelp(CommandContext ctx)
    {
        ctx.Reply(
            "Location Teleport (/dw)\n" +
            "  /dw wg | shimmer - Teleport near the Shimmer\n" +
            "  /dw sm | temple - Teleport near the Jungle Temple\n" +
            "  /dw hb | bulb - Teleport near a Plantera's Bulb\n" +
            "  /dw dl | dungeon - Teleport near the Dungeon (pre-Skeletron / post-Golem)\n" +
            "  /dw bag | treasure - Teleport near the last defeated Boss Treasure Bag",
            MenuColor);
    }
}
