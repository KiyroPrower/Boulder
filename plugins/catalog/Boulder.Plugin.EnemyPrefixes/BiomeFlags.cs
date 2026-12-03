namespace Boulder.Plugin.EnemyPrefixes;

[Flags]
public enum BiomeFlags
{
    None = 0,
    Jungle = 1 << 0,
    Snow = 1 << 1,
    Desert = 1 << 2,
    Corruption = 1 << 3,
    Crimson = 1 << 4,
    Hallow = 1 << 5,
    Dungeon = 1 << 6,
    Underworld = 1 << 7,
    Cavern = 1 << 8,
    Glowshroom = 1 << 9,
    Ocean = 1 << 10
}

public static class BiomeNames
{
    private static readonly Dictionary<string, BiomeFlags> Lookup = BuildLookup();

    public static bool TryParse(string? name, out BiomeFlags flag)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            flag = BiomeFlags.None;
            return false;
        }

        return Lookup.TryGetValue(name.Trim(), out flag);
    }

    private static Dictionary<string, BiomeFlags> BuildLookup()
    {
        var map = new Dictionary<string, BiomeFlags>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Enum.GetNames<BiomeFlags>())
        {
            if (!string.Equals(name, nameof(BiomeFlags.None), StringComparison.Ordinal))
            {
                map[name] = Enum.Parse<BiomeFlags>(name);
            }
        }

        return map;
    }
}
