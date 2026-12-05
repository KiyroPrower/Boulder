using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Sdk;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class FastGrowthHandler
{
    private const int MaxTreesGrownPerCycle = 6;
    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;

    public FastGrowthHandler(
        QoLHostContext context,
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
    }

    public void Tick(long currentTick)
    {
        QoLSettings config = _getConfig();
        if (!config.World.EnableFastSaplingGrowth || _engine.Tiles.Width <= 0)
        {
            return;
        }

        int intervalTicks = Math.Max(120, config.World.FastGrowthIntervalSeconds * 60);
        if (currentTick % intervalTicks != 0)
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;
        int radius = config.World.FastGrowthRadiusTiles;
        int chancePercent = config.World.FastGrowthChancePercent;
        int grownThisCycle = 0;

        for (int i = 0; i < players.Count && grownThisCycle < MaxTreesGrownPerCycle; i++)
        {
            if (!SmartQoLHelpers.TryGetNativePlayer(players[i], _engine, out Player tPlayer))
            {
                continue;
            }

            int centerX = (int)(tPlayer.Center.X / 16f);
            int centerY = (int)(tPlayer.Center.Y / 16f);
            GrowSaplingsNearPoint(centerX, centerY, radius, chancePercent, ref grownThisCycle);
        }
    }

    private void GrowSaplingsNearPoint(int centerX, int centerY, int radius, int chancePercent, ref int grownThisCycle)
    {
        IGuardedTileAccess tiles = _engine.Tiles;
        int minX = Math.Max(5, centerX - radius);
        int maxX = Math.Min(tiles.Width - 6, centerX + radius);
        int minY = Math.Max(5, centerY - radius);
        int maxY = Math.Min(tiles.Height - 6, centerY + radius);

        for (int x = minX; x <= maxX && grownThisCycle < MaxTreesGrownPerCycle; x++)
        {
            for (int y = minY; y <= maxY && grownThisCycle < MaxTreesGrownPerCycle; y++)
            {
                if (!IsGrowableSaplingBase(tiles, x, y) || Random.Shared.Next(100) >= chancePercent)
                {
                    continue;
                }

                bool underground = y > (int)Main.worldSurface;
                if (WorldGen.AttemptToGrowTreeFromSapling(x, y, underground))
                {
                    grownThisCycle++;
                    SmartQoLHelpers.SyncTileArea(_context, _engine, Math.Max(1, x - 3), Math.Max(1, y - 24), 7, 26);
                }
            }
        }
    }

    private static bool IsGrowableSaplingBase(IGuardedTileAccess tiles, int x, int y)
    {
        ITile? tile = tiles.GetTile(x, y);
        if (tile is null || !tile.active())
        {
            return false;
        }

        int type = tile.type;
        if (type >= TileID.Sets.CommonSapling.Length || !TileID.Sets.CommonSapling[type])
        {
            return false;
        }

        // Only process the base tile of the 1x2 sapling (tile directly beneath is solid ground)
        ITile? below = tiles.GetTile(x, y + 1);
        return below is not null && below.active() && Main.tileSolid[below.type];
    }
}
