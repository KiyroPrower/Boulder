using Boulder.Engine.Api;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace Boulder.Plugin.DailyMerchant;

internal sealed class MerchantAnchorFinder
{
    internal const int AnchorSearchStart = 2;
    internal const int AnchorSearchRadius = 40;
    internal const int AnchorSearchFallbackRadius = 120;
    private const int MapMargin = 25;

    private bool _anchorCached;
    private Point _anchorTile;
    private Point _anchorSpawn;

    public void Reset()
    {
        _anchorCached = false;
        _anchorTile = Point.Zero;
        _anchorSpawn = Point.Zero;
    }

    public bool TryGetAnchor(IBoulderEngineAccess engine, out Point tile, out Point spawn)
    {
        if (_anchorCached)
        {
            tile = _anchorTile;
            spawn = _anchorSpawn;
            return true;
        }

        if (!TryFindAnchor(engine, out tile, out spawn))
        {
            tile = Point.Zero;
            spawn = Point.Zero;
            return false;
        }

        _anchorTile = tile;
        _anchorSpawn = spawn;
        _anchorCached = true;
        return true;
    }

    private static bool TryFindAnchor(IBoulderEngineAccess engine, out Point tile, out Point spawn)
    {
        tile = Point.Zero;
        spawn = Point.Zero;

        List<Point> candidates = CollectSpawnCandidates(engine);
        if (candidates.Count == 0)
        {
            return false;
        }

        if (TrySearchCandidates(engine, candidates, AnchorSearchRadius, out tile, out spawn))
        {
            return true;
        }

        return TrySearchCandidates(engine, candidates, AnchorSearchFallbackRadius, out tile, out spawn);
    }

    private static bool TrySearchCandidates(
        IBoulderEngineAccess engine,
        List<Point> candidates,
        int radius,
        out Point tile,
        out Point spawn)
    {
        foreach (Point candidate in candidates)
        {
            if (SearchNear(engine, candidate, radius, out tile))
            {
                spawn = candidate;
                return true;
            }
        }

        tile = Point.Zero;
        spawn = Point.Zero;
        return false;
    }

    private static List<Point> CollectSpawnCandidates(IBoulderEngineAccess engine)
    {
        var list = new List<Point>();
        int maxX = engine.Tiles.Width;
        int maxY = engine.Tiles.Height;

        if (Main.teamBasedSpawnsSeed)
        {
            Point[] extra = ExtraSpawnPointManager.extraSpawnPoints;
            for (int i = 0; i < extra.Length; i++)
            {
                Point p = extra[i];
                if (p.X > 0 && p.Y > 0 && p.X < maxX && p.Y < maxY && !list.Contains(p))
                {
                    list.Add(p);
                }
            }
        }

        if (list.Count == 0)
        {
            Point mainSpawn = new(Main.spawnTileX, Main.spawnTileY);
            if (mainSpawn.X > 0 && mainSpawn.Y > 0 && mainSpawn.X < maxX && mainSpawn.Y < maxY)
            {
                list.Add(mainSpawn);
            }
        }

        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }

    private static bool SearchNear(IBoulderEngineAccess engine, Point center, int maxRadius, out Point tile)
    {
        for (int r = AnchorSearchStart; r <= maxRadius; r++)
        {
            if (SearchRing(engine, center, r, out tile))
            {
                return true;
            }
        }

        tile = Point.Zero;
        return false;
    }

    private static bool SearchRing(IBoulderEngineAccess engine, Point center, int radius, out Point tile)
    {
        for (int dy = -radius; dy <= radius; dy++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (Math.Abs(dx) != radius && Math.Abs(dy) != radius)
                {
                    continue;
                }

                int x = center.X + dx;
                int y = center.Y + dy;
                if (CanStand(engine, x, y))
                {
                    tile = new Point(x, y);
                    return true;
                }
            }
        }

        tile = Point.Zero;
        return false;
    }

    private static bool CanStand(IBoulderEngineAccess engine, int x, int y)
    {
        if (x < MapMargin || x >= engine.Tiles.Width - MapMargin ||
            y < 20 || y >= engine.Tiles.Height - MapMargin)
        {
            return false;
        }

        if (!WorldGen.SolidTile(x, y + 1))
        {
            return false;
        }

        ITile? floor = engine.Tiles.GetTile(x, y + 1);
        if (floor is null || Main.tileDungeon[floor.type] || floor.type == TileID.LihzahrdBrick)
        {
            return false;
        }

        if (WorldGen.SolidTile(x, y) || WorldGen.SolidTile(x, y - 1) ||
            WorldGen.SolidTile(x - 1, y) || WorldGen.SolidTile(x + 1, y))
        {
            return false;
        }

        return !HasLiquid(floor) &&
            !HasLiquid(engine.Tiles.GetTile(x, y)) &&
            !HasLiquid(engine.Tiles.GetTile(x, y - 1)) &&
            !HasLiquid(engine.Tiles.GetTile(x - 1, y)) &&
            !HasLiquid(engine.Tiles.GetTile(x + 1, y));
    }

    private static bool HasLiquid(ITile? tile) => tile is { liquid: > 0 };
}
