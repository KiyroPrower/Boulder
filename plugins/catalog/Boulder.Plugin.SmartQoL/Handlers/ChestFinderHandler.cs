using Boulder.Engine.Api;
using Boulder.Plugin.SmartQoL.Configuration;
using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.SmartQoL.Handlers;

public sealed class ChestFinderHandler
{
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<PluginConfig> _getConfig;

    private readonly record struct ChestMatch(int ChestIndex, int X, int Y, string ChestName, int TotalStack, float DistTiles);

    public ChestFinderHandler(IBoulderEngineAccess engine, Func<PluginConfig> getConfig)
    {
        _engine = engine;
        _getConfig = getConfig;
    }

    public void FindItemInChests(ICommandSender sender, IBoulderPlayer? player, string query)
    {
        PluginConfig config = _getConfig();
        if (!config.EnableChestFinder)
        {
            sender.SendInfo("[SmartQoL] Where's My Items (/qol find) is disabled on this server.");
            return;
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            sender.SendError("Usage: /qol find <item name or ID>");
            return;
        }

        HashSet<int> matchingItemIds = ResolveItemIds(query.Trim(), out string displayQuery);
        if (matchingItemIds.Count == 0)
        {
            sender.SendError($"[SmartQoL] No Terraria item matched '{query}'.");
            return;
        }

        Chest[] chests = _engine.Chests;
        if (chests is null)
        {
            sender.SendError("[SmartQoL] World chest data is unavailable.");
            return;
        }

        Vector2 originTile = SmartQoLHelpers.GetOriginTile(player, _engine);
        List<ChestMatch> matches = ScanChests(chests, matchingItemIds, originTile);
        if (matches.Count == 0)
        {
            sender.SendInfo($"[SmartQoL] No chests in the world contain '{displayQuery}'.");
            return;
        }

        matches.Sort((a, b) => a.DistTiles.CompareTo(b.DistTiles));
        ReportMatches(sender, player, displayQuery, originTile, matches, config.ChestFinderMaxResults);
    }

    private static List<ChestMatch> ScanChests(Chest[] chests, HashSet<int> matchingItemIds, Vector2 originTile)
    {
        var matches = new List<ChestMatch>();
        int maxChests = Math.Min(chests.Length, Main.maxChests);

        for (int c = 0; c < maxChests; c++)
        {
            Chest? chest = chests[c];
            if (chest?.item is null)
            {
                continue;
            }

            int stackInChest = CountMatchingStack(chest.item, matchingItemIds);
            if (stackInChest > 0)
            {
                float dist = Vector2.Distance(originTile, new Vector2(chest.x + 1f, chest.y + 1f));
                string label = string.IsNullOrWhiteSpace(chest.name) ? $"Chest #{c}" : chest.name;
                matches.Add(new ChestMatch(c, chest.x, chest.y, label, stackInChest, dist));
            }
        }

        return matches;
    }

    private static int CountMatchingStack(Item[] items, HashSet<int> matchingItemIds)
    {
        int total = 0;
        for (int s = 0; s < items.Length; s++)
        {
            Item? item = items[s];
            if (item is not null && item.type > 0 && item.stack > 0 && matchingItemIds.Contains(item.type))
            {
                total += item.stack;
            }
        }

        return total;
    }

    private void ReportMatches(
        ICommandSender sender,
        IBoulderPlayer? player,
        string displayQuery,
        Vector2 originTile,
        List<ChestMatch> matches,
        int maxResults)
    {
        int totalAcrossWorld = matches.Sum(m => m.TotalStack);
        int showCount = Math.Min(matches.Count, maxResults);

        sender.SendSuccess(
            $"[SmartQoL] Found {totalAcrossWorld:N0}x '{displayQuery}' across {matches.Count} chest(s) (showing nearest {showCount}):");

        for (int i = 0; i < showCount; i++)
        {
            ChestMatch m = matches[i];
            Vector2 chestCenterTile = new Vector2(m.X + 1f, m.Y + 1f);
            string dir = SmartQoLHelpers.GetCompassDirection(originTile, chestCenterTile, nearDistSq: 4f, axisThreshold: 6f);
            sender.SendInfo(
                $"  #{i + 1} [{m.ChestName}] — {m.TotalStack:N0}x | {m.DistTiles:F0} tiles {dir} ({m.X}, {m.Y})");

            // Ping up to the 3 closest chests on the player's map/minimap and show floating marker
            if (player is { IsConnected: true } && i < 3)
            {
                SmartQoLHelpers.SendMapPing(player.Index, chestCenterTile);
                SmartQoLHelpers.SendCombatText(
                    _engine,
                    player.Index,
                    $"Found: {m.TotalStack}x",
                    new Color(255, 240, 100),
                    (m.X + 1) * 16f,
                    m.Y * 16f - 16f);
            }
        }
    }

    private static HashSet<int> ResolveItemIds(string query, out string displayName)
    {
        var ids = new HashSet<int>();
        displayName = query;

        if (ContentSamples.ItemsByType is null)
        {
            return ids;
        }

        if (int.TryParse(query, out int numericId) && ContentSamples.ItemsByType.TryGetValue(numericId, out Item? byId) && byId is not null)
        {
            ids.Add(numericId);
            displayName = byId.Name;
            return ids;
        }

        // First try exact case-insensitive match
        foreach (var kv in ContentSamples.ItemsByType)
        {
            if (kv.Value is not null && kv.Value.Name.Equals(query, StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(kv.Key);
                displayName = kv.Value.Name;
                return ids;
            }
        }

        // Fallback: substring match
        string? firstMatchName = null;
        foreach (var kv in ContentSamples.ItemsByType)
        {
            if (kv.Value is not null && kv.Value.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(kv.Key);
                firstMatchName ??= kv.Value.Name;
            }
        }

        if (ids.Count == 1 && firstMatchName is not null)
        {
            displayName = firstMatchName;
        }

        return ids;
    }
}
