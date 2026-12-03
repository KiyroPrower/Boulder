using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.Localization;

namespace Boulder.Plugin.BridgeBuilder;

public sealed class BridgeBuilderPlugin : BoulderPluginBase
{
    private readonly record struct BridgePlan(
        IBoulderPlayer Player,
        Item HeldItem,
        bool IsTile,
        int StartX,
        int StartY,
        int DirX,
        int DirY,
        int MaxLength);

    private struct TileBounds
    {
        public int MinX;
        public int MinY;
        public int MaxX;
        public int MaxY;
        public bool HasAny;

        public void Include(int x, int y)
        {
            if (!HasAny)
            {
                MinX = MaxX = x;
                MinY = MaxY = y;
                HasAny = true;
                return;
            }

            MinX = Math.Min(MinX, x);
            MinY = Math.Min(MinY, y);
            MaxX = Math.Max(MaxX, x);
            MaxY = Math.Max(MaxY, y);
        }
    }

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private BridgeBuilderConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.bridgebuilder",
        "BridgeBuilder",
        new Version(1, 1, 4, 1),
        "Soofa, GanDiXiEn (肝帝熙恩)",
        "Quickly builds horizontal or vertical bridges using held platforms, planter boxes, team blocks, or walls.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();
        _config = context.LoadConfig<BridgeBuilderConfig>();

        context.RegisterCommands(this);
        context.Logger.LogInformation(
            "BridgeBuilder enabled (maxLength={MaxLength}, allowedTiles={Tiles}, allowedWalls={Walls}, engineAccess={HasEngine}).",
            _config.MaxPlaceLength,
            _config.AllowedTileIds.Length,
            _config.AllowedWallIds.Length,
            _engine is not null);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "bridge",
        Permission = "bridgebuilder.bridge",
        Description = "Builds a bridge in the direction you are facing, or up/down, using held platforms, planter boxes, team blocks, or walls.",
        Usage = "/bridge [up|down]",
        PlayerOnly = true)]
    public async Task BridgeCommandAsync(CommandContext ctx)
    {
        IPluginContext? context = _context;
        IBoulderPlayer? player = ctx.Player;
        if (context is null || player is null)
        {
            return;
        }

        if (_engine is null)
        {
            ctx.ReplyError("BridgeBuilder requires an active Terraria engine.");
            return;
        }

        string directionArg = ctx.ArgOrDefault(0).Trim().ToLowerInvariant();
        if (context.Dispatcher is not null)
        {
            await context.Dispatcher
                .InvokeOnMainThreadAsync(() => ExecuteBridgeBuild(ctx, context, _engine, player, directionArg), ctx.CancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            context.Server.RunOnMainThread(() => ExecuteBridgeBuild(ctx, context, _engine, player, directionArg));
        }
    }

    private void ExecuteBridgeBuild(
        CommandContext ctx,
        IPluginContext context,
        IBoulderEngineAccess engine,
        IBoulderPlayer player,
        string directionArg)
    {
        if (!player.IsConnected || (uint)player.Index >= (uint)engine.Players.Length)
        {
            return;
        }

        Player? nativePlayer = engine.Players[player.Index];
        if (nativePlayer is null || !nativePlayer.active || nativePlayer.dead)
        {
            return;
        }

        int selectedSlot = nativePlayer.selectedItem;
        if ((uint)selectedSlot >= (uint)nativePlayer.inventory.Length)
        {
            ctx.ReplyError("You are not holding a valid item.");
            return;
        }

        Item heldItem = nativePlayer.inventory[selectedSlot];
        if (!ValidateHeldItem(heldItem, out bool isTile, out string? error))
        {
            ctx.ReplyError(error!);
            return;
        }

        ResolveDirection(nativePlayer.direction, directionArg, out int dirX, out int dirY);
        int x = player.TileX + (dirX == -1 ? -2 : 1);
        int y = player.TileY + (dirY == -1 ? -1 : 3);

        if (!engine.Tiles.InBounds(x, y))
        {
            ctx.ReplyError("Cannot build a bridge here.");
            return;
        }

        var plan = new BridgePlan(player, heldItem, isTile, x, y, dirX, dirY, Math.Max(1, _config.MaxPlaceLength));
        int placedCount = PlaceBridgeLine(context, engine, plan, out TileBounds bounds);

        if (placedCount > 0)
        {
            SyncPlacedSection(context, engine, bounds);
            SyncPlayerSlot(engine, player.Index, selectedSlot, heldItem);
            ctx.ReplySuccess($"{placedCount} tile(s) of bridge have been built!");
        }
        else
        {
            ctx.ReplyError("Not enough space or items to build the bridge.");
        }
    }

    private bool ValidateHeldItem(Item heldItem, out bool isTile, out string? error)
    {
        isTile = false;
        error = null;

        if (heldItem is null || heldItem.IsAir || heldItem.stack <= 0)
        {
            error = "The item you are holding cannot be placed.";
            return false;
        }

        if (heldItem.createTile >= 0)
        {
            isTile = true;
            if (_config.AllowedTileIds.Length > 0 && Array.IndexOf(_config.AllowedTileIds, heldItem.createTile) < 0)
            {
                error = "The tile you are holding is not allowed for bridge building.";
                return false;
            }

            return true;
        }

        if (heldItem.createWall > 0)
        {
            isTile = false;
            if (_config.AllowedWallIds.Length > 0 && Array.IndexOf(_config.AllowedWallIds, heldItem.createWall) < 0)
            {
                error = "The wall you are holding is not allowed for bridge building.";
                return false;
            }

            return true;
        }

        error = "The item you are holding cannot be placed.";
        return false;
    }

    private static int PlaceBridgeLine(
        IPluginContext context,
        IBoulderEngineAccess engine,
        BridgePlan plan,
        out TileBounds bounds)
    {
        bounds = default;
        int placed = 0;
        int curX = plan.StartX;
        int curY = plan.StartY;
        int tileType = plan.HeldItem.createTile;
        int placeStyle = plan.HeldItem.placeStyle;
        ushort wallType = plan.HeldItem.createWall > 0 ? (ushort)plan.HeldItem.createWall : (ushort)0;

        while (plan.HeldItem.stack > 0 && CanPlaceAt(context, engine, plan, curX, curY))
        {
            bool ok = plan.IsTile
                ? engine.PlaceTile(curX, curY, tileType, mute: false, forced: true, player: -1, style: placeStyle, sync: false)
                : engine.Tiles.MutateTile(curX, curY, t => t.wall = wallType, sync: false);

            if (!ok)
            {
                break;
            }

            bounds.Include(curX, curY);
            ConsumeOne(plan.HeldItem);
            placed++;
            curX += plan.DirX;
            curY += plan.DirY;
        }

        return placed;
    }

    private static void ConsumeOne(Item item)
    {
        item.stack--;
        if (item.stack <= 0)
        {
            item.TurnToAir();
        }
    }

    private static bool CanPlaceAt(
        IPluginContext context,
        IBoulderEngineAccess engine,
        BridgePlan plan,
        int x,
        int y)
    {
        if (!engine.Tiles.InBounds(x, y))
        {
            return false;
        }

        if (Math.Abs(plan.Player.TileX - x) >= plan.MaxLength || Math.Abs(plan.Player.TileY - y) >= plan.MaxLength)
        {
            return false;
        }

        if (!context.Regions.CanBuild(plan.Player, x, y, out _))
        {
            return false;
        }

        ITile? tile = engine.Tiles.GetTile(x, y);
        return tile is not null && (plan.IsTile ? !tile.active() : tile.wall == 0);
    }

    private static void ResolveDirection(int facing, string directionArg, out int dirX, out int dirY)
    {
        if (directionArg == "up")
        {
            dirX = 0;
            dirY = -1;
            return;
        }

        if (directionArg == "down")
        {
            dirX = 0;
            dirY = 1;
            return;
        }

        dirX = facing < 0 ? -1 : 1;
        dirY = 0;
    }

    private static void SyncPlacedSection(IPluginContext context, IBoulderEngineAccess engine, TileBounds bounds)
    {
        int width = bounds.MaxX - bounds.MinX + 1;
        int height = bounds.MaxY - bounds.MinY + 1;
        if (context.Server.World is { } world)
        {
            world.SyncSectionToAll(bounds.MinX, bounds.MinY, width, height);
            return;
        }

        const int chunk = 50;
        for (int cx = bounds.MinX; cx <= bounds.MaxX; cx += chunk)
        {
            for (int cy = bounds.MinY; cy <= bounds.MaxY; cy += chunk)
            {
                engine.SendTileSquare(
                    -1,
                    cx,
                    cy,
                    Math.Min(chunk, bounds.MaxX - cx + 1),
                    Math.Min(chunk, bounds.MaxY - cy + 1));
            }
        }
    }

    private static void SyncPlayerSlot(IBoulderEngineAccess engine, int playerIndex, int slot, Item item)
    {
        NetworkText name = NetworkText.FromLiteral(item.Name ?? string.Empty);
        engine.SendNetMessage((int)PacketId.PlayerSlot, -1, -1, name, playerIndex, slot, item.prefix);
        engine.SendNetMessage((int)PacketId.PlayerSlot, playerIndex, -1, name, playerIndex, slot, item.prefix);
    }
}
