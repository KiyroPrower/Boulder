namespace Boulder.Plugin.EnemyPrefixes;

public sealed record RollEntry(double Weight, BiomeFlags Biomes, IReadOnlyCollection<int> NpcIds, bool HardmodeOnly);

public readonly record struct SpawnContext(BiomeFlags Biomes, int NpcType, int NpcNetId, bool Hardmode);

public static class PrefixNames
{
    public const string DefaultFormat = "{prefix} {name}";

    public static string Format(string? format, string prefix, string monsterName)
    {
        string template = string.IsNullOrWhiteSpace(format) ? DefaultFormat : format;
        string formatted = template
            .Replace("{prefix}", prefix, StringComparison.Ordinal)
            .Replace("{name}", monsterName, StringComparison.Ordinal)
            .Trim();
        return formatted.Length > 0 ? formatted : prefix;
    }
}

public static class PrefixRoller
{
    public static double Chance(double baseChance, double hardmodeBonus, bool hardmode) =>
        Math.Clamp(baseChance + (hardmode ? hardmodeBonus : 0.0), 0.0, 1.0);

    public static bool Passes(double chance, Func<double> next) =>
        chance > 0.0 && next() < chance;

    public static bool Matches(RollEntry entry, SpawnContext context)
    {
        if (entry.Weight <= 0.0 || (entry.HardmodeOnly && !context.Hardmode))
        {
            return false;
        }

        if (entry.Biomes != BiomeFlags.None && (entry.Biomes & context.Biomes) == 0)
        {
            return false;
        }

        return entry.NpcIds.Count == 0
            || entry.NpcIds.Contains(context.NpcType)
            || entry.NpcIds.Contains(context.NpcNetId);
    }

    public static int Pick(IReadOnlyList<RollEntry> entries, SpawnContext context, Func<double> next)
    {
        double totalWeight = 0.0;
        for (int i = 0; i < entries.Count; i++)
        {
            if (Matches(entries[i], context))
            {
                totalWeight += entries[i].Weight;
            }
        }

        if (totalWeight <= 0.0)
        {
            return -1;
        }

        double roll = next() * totalWeight;
        double cumulative = 0.0;
        int lastMatch = -1;

        for (int i = 0; i < entries.Count; i++)
        {
            if (!Matches(entries[i], context))
            {
                continue;
            }

            cumulative += entries[i].Weight;
            lastMatch = i;
            if (roll < cumulative)
            {
                return i;
            }
        }

        return lastMatch;
    }
}
