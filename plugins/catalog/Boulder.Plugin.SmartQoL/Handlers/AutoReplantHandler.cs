using Boulder.Engine.Api;
using Boulder.Plugin.SmartQoL.Configuration;
using Boulder.Plugin.SmartQoL.Models;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.SmartQoL.Handlers;

public sealed class AutoReplantHandler
{
    private readonly IPluginContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<PluginConfig> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;
    private readonly List<PendingReplant> _pending = new();

    private readonly record struct PendingReplant(int X, int Y, int SaplingTile, int Style, long PlantAtTick);

    public AutoReplantHandler(
        IPluginContext context,
        IBoulderEngineAccess engine,
        Func<PluginConfig> getConfig,
        Func<int, PlayerQoLState?> getPlayerState)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
    }

    public void OnWorldTileBreak(WorldTileBreakEvent evt, long currentTick)
    {
        if (evt.IsCancelled || evt.FailOnly || evt.Actor is not { IsConnected: true } player)
        {
            return;
        }

        PluginConfig config = _getConfig();
        if (!config.EnableAutoReplant || player.Index < 0 || player.Index >= Main.maxPlayers)
        {
            return;
        }

        PlayerQoLState? state = _getPlayerState(player.Index);
        if (state is null || !state.AutoReplantEnabled)
        {
            return;
        }

        int x = evt.TileX;
        int y = evt.TileY;
        IGuardedTileAccess tiles = _engine.Tiles;
        if (x <= 1 || x >= tiles.Width - 2 || y <= 1 || y >= tiles.Height - 3)
        {
            return;
        }

        if (!TryGetSaplingForTree(evt.ExistingTileType, config.AutoReplantGemtrees, out int saplingTile, out int style))
        {
            return;
        }

        if (!TryFindTreeBaseY(tiles, x, y, evt.ExistingTileType, out int baseY))
        {
            return;
        }

        QueueReplantIfUnique(x, baseY, saplingTile, style, currentTick + 12);
    }

    public void Tick(long currentTick)
    {
        if (_pending.Count == 0)
        {
            return;
        }

        IGuardedTileAccess tiles = _engine.Tiles;
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            PendingReplant req = _pending[i];
            if (currentTick < req.PlantAtTick)
            {
                continue;
            }

            _pending.RemoveAt(i);

            ITile? spot = tiles.GetTile(req.X, req.Y);
            ITile? above = tiles.GetTile(req.X, req.Y - 1);
            ITile? ground = tiles.GetTile(req.X, req.Y + 1);
            if (spot is null || above is null || ground is null)
            {
                continue;
            }

            if (spot.active() || above.active() || !ground.active() || !Main.tileSolid[ground.type])
            {
                continue;
            }

            if (WorldGen.PlaceObject(req.X, req.Y, req.SaplingTile, mute: true, style: req.Style))
            {
                SmartQoLHelpers.SyncTileArea(_context, _engine, req.X - 1, req.Y - 1, 3, 3);
            }
        }
    }

    public void Clear() => _pending.Clear();

    private static bool TryFindTreeBaseY(IGuardedTileAccess tiles, int x, int y, ushort treeType, out int baseY)
    {
        baseY = y;
        while (baseY + 1 < tiles.Height - 2 &&
               tiles.GetTile(x, baseY + 1) is { } below &&
               below.active() &&
               below.type == treeType)
        {
            baseY++;
        }

        ITile? ground = tiles.GetTile(x, baseY + 1);
        return ground is not null && ground.active() && Main.tileSolid[ground.type];
    }

    private void QueueReplantIfUnique(int x, int baseY, int saplingTile, int style, long plantAtTick)
    {
        for (int i = 0; i < _pending.Count; i++)
        {
            if (_pending[i].X == x && _pending[i].Y == baseY)
            {
                return;
            }
        }

        if (_pending.Count < 200)
        {
            _pending.Add(new PendingReplant(x, baseY, saplingTile, style, plantAtTick));
        }
    }

    private static bool TryGetSaplingForTree(ushort tileType, bool allowGemtrees, out int saplingTile, out int style)
    {
        switch (tileType)
        {
            case TileID.Trees:
            case TileID.PalmTree:
            case TileID.TreeAsh:
                saplingTile = TileID.Saplings;
                style = 0;
                return true;

            case TileID.VanityTreeSakura:
                saplingTile = TileID.VanityTreeSakuraSaplings;
                style = 0;
                return true;

            case TileID.VanityTreeYellowWillow:
                saplingTile = TileID.VanityTreeWillowSaplings;
                style = 0;
                return true;

            case TileID.TreeTopaz:
                saplingTile = TileID.GemSaplings;
                style = 0;
                return allowGemtrees;
            case TileID.TreeAmethyst:
                saplingTile = TileID.GemSaplings;
                style = 1;
                return allowGemtrees;
            case TileID.TreeSapphire:
                saplingTile = TileID.GemSaplings;
                style = 2;
                return allowGemtrees;
            case TileID.TreeEmerald:
                saplingTile = TileID.GemSaplings;
                style = 3;
                return allowGemtrees;
            case TileID.TreeRuby:
                saplingTile = TileID.GemSaplings;
                style = 4;
                return allowGemtrees;
            case TileID.TreeDiamond:
                saplingTile = TileID.GemSaplings;
                style = 5;
                return allowGemtrees;
            case TileID.TreeAmber:
                saplingTile = TileID.GemSaplings;
                style = 6;
                return allowGemtrees;

            default:
                saplingTile = 0;
                style = 0;
                return false;
        }
    }
}
