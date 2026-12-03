using Boulder.Engine.Api;
using Boulder.Plugin.SmartQoL.Configuration;
using Boulder.Plugin.SmartQoL.Models;
using Boulder.Sdk;
using Boulder.Sdk.Models;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.SmartQoL.Handlers;

public sealed class StructureLocatorHandler
{
    private const int MaxPingResults = 3;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<PluginConfig> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;

    private readonly record struct LocatorTarget(string Label, ushort TileId, bool IsShimmer, int Step, int DedupeRadius);

    public StructureLocatorHandler(
        IBoulderEngineAccess engine,
        Func<PluginConfig> getConfig,
        Func<int, PlayerQoLState?> getPlayerState)
    {
        _engine = engine;
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
    }

    public void LocateTarget(ICommandSender sender, IBoulderPlayer? player, string targetArg, long currentTick)
    {
        PluginConfig config = _getConfig();
        if (!config.EnableStructureLocator)
        {
            sender.SendInfo("[SmartQoL] Structure & Resource Locator is disabled on this server.");
            return;
        }

        if (_engine.Tiles.Width <= 0 || _engine.Tiles.Height <= 0)
        {
            return;
        }

        if (!TryResolveTarget(targetArg, out LocatorTarget target))
        {
            sender.SendError(
                "Unknown target. Usage: /qol locate <crystal|lifefruit|bulb|shadoworb|altar|larva|shimmer|temple>");
            return;
        }

        if (!CheckAndStampCooldown(player, config, currentTick))
        {
            return;
        }

        Vector2 originTile = SmartQoLHelpers.GetOriginTile(player, _engine);
        var candidates = ScanWorldCandidates(target, originTile);
        if (candidates.Count == 0)
        {
            sender.SendInfo($"[SmartQoL] No {target.Label} found anywhere in this world.");
            return;
        }

        candidates.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
        var distinct = DeduplicateNearest(candidates, target.DedupeRadius);
        ReportHits(sender, player, target.Label, originTile, distinct);
    }

    private bool CheckAndStampCooldown(IBoulderPlayer? player, PluginConfig config, long currentTick)
    {
        if (player is null)
        {
            return true;
        }

        PlayerQoLState? state = _getPlayerState(player.Index);
        if (state is null)
        {
            return true;
        }

        long cooldownTicks = (long)config.StructureLocatorCooldownSeconds * 60L;
        if (cooldownTicks > 0 && state.LastLocateTick > 0)
        {
            long elapsed = currentTick - state.LastLocateTick;
            if (elapsed < cooldownTicks)
            {
                int remainingSec = (int)Math.Ceiling((cooldownTicks - elapsed) / 60.0);
                player.SendError($"[SmartQoL] Locator is on cooldown ({remainingSec}s remaining).");
                return false;
            }
        }

        state.LastLocateTick = currentTick;
        return true;
    }

    private List<(int X, int Y, float DistSq)> ScanWorldCandidates(LocatorTarget target, Vector2 originTile)
    {
        IGuardedTileAccess tiles = _engine.Tiles;
        var candidates = new List<(int X, int Y, float DistSq)>();
        int maxX = tiles.Width - 5;
        int maxY = tiles.Height - 5;

        for (int x = 5; x < maxX; x += target.Step)
        {
            for (int y = 5; y < maxY; y += target.Step)
            {
                ITile? tile = tiles.GetTile(x, y);
                if (tile is null)
                {
                    continue;
                }

                bool match = target.IsShimmer
                    ? tile.liquid > 0 && tile.liquidType() == LiquidID.Shimmer
                    : tile.active() && tile.type == target.TileId;

                if (!match)
                {
                    continue;
                }

                float dx = x - originTile.X;
                float dy = y - originTile.Y;
                candidates.Add((x, y, dx * dx + dy * dy));
            }
        }

        return candidates;
    }

    private static List<(int X, int Y, float DistTiles)> DeduplicateNearest(
        List<(int X, int Y, float DistSq)> candidates,
        int dedupeRadius)
    {
        var distinct = new List<(int X, int Y, float DistTiles)>(MaxPingResults);
        float dedupeSq = dedupeRadius * dedupeRadius;

        for (int i = 0; i < candidates.Count && distinct.Count < MaxPingResults; i++)
        {
            var c = candidates[i];
            if (!IsTooCloseToExisting(distinct, c.X, c.Y, dedupeSq))
            {
                distinct.Add((c.X, c.Y, MathF.Sqrt(c.DistSq)));
            }
        }

        return distinct;
    }

    private static bool IsTooCloseToExisting(List<(int X, int Y, float DistTiles)> distinct, int x, int y, float dedupeSq)
    {
        for (int j = 0; j < distinct.Count; j++)
        {
            float ddx = x - distinct[j].X;
            float ddy = y - distinct[j].Y;
            if (ddx * ddx + ddy * ddy < dedupeSq)
            {
                return true;
            }
        }

        return false;
    }

    private static void ReportHits(
        ICommandSender sender,
        IBoulderPlayer? player,
        string label,
        Vector2 originTile,
        List<(int X, int Y, float DistTiles)> distinct)
    {
        sender.SendMessage(
            $"=== Locator: Nearest {label} ({distinct.Count} shown) ===",
            new RgbaColor(130, 230, 255));

        for (int i = 0; i < distinct.Count; i++)
        {
            var hit = distinct[i];
            string dir = SmartQoLHelpers.GetCompassDirection(originTile, new Vector2(hit.X, hit.Y));
            string layer = GetDepthLayer(hit.Y);

            sender.SendMessage(
                $"  #{i + 1} {hit.DistTiles:F0} tiles {dir} — {layer} ({hit.X}, {hit.Y})",
                new RgbaColor(150, 245, 180));

            if (player is { IsConnected: true })
            {
                SmartQoLHelpers.SendMapPing(player.Index, new Vector2(hit.X, hit.Y));
            }
        }
    }

    private static bool TryResolveTarget(string raw, out LocatorTarget target)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "crystal":
            case "heart":
            case "lifecrystal":
                target = new LocatorTarget("Life Crystal", TileID.Heart, false, 2, 8);
                return true;

            case "lifefruit":
            case "fruit":
                target = new LocatorTarget("Life Fruit", TileID.LifeFruit, false, 2, 8);
                return true;

            case "bulb":
            case "plantera":
            case "planterabulb":
                target = new LocatorTarget("Plantera's Bulb", TileID.PlanteraBulb, false, 2, 8);
                return true;

            case "orb":
            case "shadoworb":
            case "crimsonheart":
            case "orbs":
                target = new LocatorTarget("Shadow Orb / Crimson Heart", TileID.ShadowOrbs, false, 2, 8);
                return true;

            case "altar":
            case "demonaltar":
            case "crimsonaltar":
                target = new LocatorTarget("Demon / Crimson Altar", TileID.DemonAltar, false, 2, 8);
                return true;

            case "larva":
            case "hive":
            case "queenbee":
                target = new LocatorTarget("Queen Bee Larva", TileID.Larva, false, 2, 8);
                return true;

            case "shimmer":
            case "aether":
                target = new LocatorTarget("Aether Shimmer Pool", 0, true, 4, 60);
                return true;

            case "temple":
            case "lihzahrd":
            case "jungletemple":
                target = new LocatorTarget("Jungle Temple", TileID.LihzahrdBrick, false, 4, 120);
                return true;

            default:
                target = default;
                return false;
        }
    }

    private static string GetDepthLayer(int tileY)
    {
        if (tileY < Main.worldSurface * 0.35)
        {
            return "Space";
        }
        if (tileY < Main.worldSurface)
        {
            return "Surface";
        }
        if (tileY < Main.rockLayer)
        {
            return "Underground";
        }
        if (tileY < Main.UnderworldLayer)
        {
            return "Cavern";
        }

        return "Underworld";
    }
}
