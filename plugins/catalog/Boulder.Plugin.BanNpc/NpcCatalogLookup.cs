using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.BanNpc;

internal readonly record struct NpcMatch(int NetId, string DisplayName);

internal static class NpcCatalogLookup
{
    public static string FormatNpc(int netId)
    {
        string name = TryGetNpcName(netId);
        return string.IsNullOrWhiteSpace(name) ? $"NPC ({netId})" : $"{name} ({netId})";
    }

    public static IReadOnlyList<NpcMatch> ResolveByIdOrName(string query)
    {
        string trimmed = query.Trim();
        if (trimmed.Length == 0)
        {
            return Array.Empty<NpcMatch>();
        }

        return int.TryParse(trimmed, out int parsedId)
            ? ResolveById(parsedId)
            : ResolveByName(trimmed);
    }

    private static IReadOnlyList<NpcMatch> ResolveById(int parsedId)
    {
        if (parsedId == 0 || parsedId < NPCID.NegativeIDCount || parsedId >= NPCID.Count)
        {
            return Array.Empty<NpcMatch>();
        }

        string name = TryGetNpcName(parsedId);
        return [new NpcMatch(parsedId, string.IsNullOrWhiteSpace(name) ? $"NPC #{parsedId}" : name)];
    }

    private static IReadOnlyList<NpcMatch> ResolveByName(string query)
    {
        var exact = new List<NpcMatch>();
        var partial = new List<NpcMatch>();

        for (int netId = NPCID.NegativeIDCount; netId < NPCID.Count; netId++)
        {
            if (netId == 0)
            {
                continue;
            }

            string name = TryGetNpcName(netId);
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (string.Equals(name, query, StringComparison.OrdinalIgnoreCase))
            {
                exact.Add(new NpcMatch(netId, name));
            }
            else if (name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                partial.Add(new NpcMatch(netId, name));
            }
        }

        return exact.Count > 0 ? exact : partial;
    }

    private static string TryGetNpcName(int netId)
    {
        try
        {
            return Lang.GetNPCNameValue(netId) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
