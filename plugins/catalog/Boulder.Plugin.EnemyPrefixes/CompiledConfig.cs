using Terraria.ID;

namespace Boulder.Plugin.EnemyPrefixes;

internal sealed class CompiledPrefix
{
    public required string Name { get; init; }
    public required float Strength { get; init; }
    public required float Speed { get; init; }
    public required float RegenFraction { get; init; }
    public required float Coin { get; init; }
    public required float Lifesteal { get; init; }
    public required int BuffId { get; init; }
    public required int BuffTicks { get; init; }
}

internal sealed class CompiledConfig
{
    public required PrefixConfig Config { get; init; }
    public required IReadOnlyList<CompiledPrefix> Prefixes { get; init; }
    public required IReadOnlyList<RollEntry> Entries { get; init; }
    public required HashSet<int> Excluded { get; init; }
    public required List<string> Warnings { get; init; }

    public static CompiledConfig Build(PrefixConfig cfg)
    {
        var warnings = new List<string>();
        foreach (string sanitizeWarning in cfg.Sanitize())
        {
            warnings.Add($"Config: {sanitizeWarning}");
        }

        HashSet<int> excluded = ResolveExcludedNpcs(cfg.ExcludedNpcs, warnings);
        var prefixes = new List<CompiledPrefix>(cfg.Prefixes.Count);
        var entries = new List<RollEntry>(cfg.Prefixes.Count);

        foreach (PrefixDef def in cfg.Prefixes)
        {
            if (TryCompilePrefix(def, out CompiledPrefix? compiled, out RollEntry? entry, out string? error))
            {
                prefixes.Add(compiled!);
                entries.Add(entry!);
            }
            else
            {
                warnings.Add($"Prefix '{def.Name}' skipped: {error}.");
            }
        }

        return new CompiledConfig
        {
            Config = cfg,
            Prefixes = prefixes,
            Entries = entries,
            Excluded = excluded,
            Warnings = warnings
        };
    }

    private static HashSet<int> ResolveExcludedNpcs(IEnumerable<string> excludedNames, List<string> warnings)
    {
        var excluded = new HashSet<int>();
        foreach (string name in excludedNames)
        {
            if (NPCID.Search.TryGetId(name, out int id))
            {
                excluded.Add(id);
            }
            else
            {
                warnings.Add($"ExcludedNpcs: unknown NPC name '{name}' ignored.");
            }
        }

        return excluded;
    }

    private delegate bool TryParseName<T>(string name, out T value);

    private static bool TryParseAll<T>(
        IEnumerable<string> names,
        TryParseName<T> parser,
        string label,
        Action<T> onParsed,
        out string? error)
    {
        error = null;
        foreach (string name in names)
        {
            if (parser(name, out T value))
            {
                onParsed(value);
            }
            else
            {
                error = $"unknown {label} '{name}'";
                return false;
            }
        }

        return true;
    }

    private static bool TryCompilePrefix(
        PrefixDef def,
        out CompiledPrefix? compiled,
        out RollEntry? entry,
        out string? error)
    {
        compiled = null;
        entry = null;

        BiomeFlags biomes = BiomeFlags.None;
        var npcIds = new List<int>();
        if (!TryParseAll<BiomeFlags>(def.Biomes, BiomeNames.TryParse, "biome", flag => biomes |= flag, out error)
            || !TryParseAll<int>(def.NpcTypes, NPCID.Search.TryGetId, "NPC name", npcIds.Add, out error)
            || !TryParseBuff(def.OnHitBuff, out int buffId, out error))
        {
            return false;
        }

        compiled = new CompiledPrefix
        {
            Name = def.Name,
            Strength = def.StrengthMultiplier,
            Speed = def.SpeedMultiplier,
            RegenFraction = def.RegenPercentPerSecond / 100f,
            Coin = def.CoinMultiplier,
            Lifesteal = def.LifestealPercent / 100f,
            BuffId = buffId,
            BuffTicks = buffId > 0 ? (int)MathF.Round(def.OnHitBuffSeconds * 60f) : 0
        };
        entry = new RollEntry(def.Weight, biomes, npcIds, def.HardmodeOnly);
        return true;
    }

    private static bool TryParseBuff(string buffName, out int buffId, out string? error)
    {
        buffId = 0;
        error = null;
        if (string.IsNullOrWhiteSpace(buffName))
        {
            return true;
        }

        if (BuffID.Search.TryGetId(buffName.Trim(), out int id) && id > 0)
        {
            buffId = id;
            return true;
        }

        error = $"unknown buff '{buffName}'";
        return false;
    }
}
