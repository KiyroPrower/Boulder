using System.Numerics;

namespace Boulder.Plugin.EnemyPrefixes;

public sealed class PrefixDef
{
    public string Name { get; set; } = "";
    public double Weight { get; set; } = 10.0;
    public List<string> Biomes { get; set; } = new();
    public List<string> NpcTypes { get; set; } = new();
    public bool HardmodeOnly { get; set; }
    public float StrengthMultiplier { get; set; } = 1f;
    public float SpeedMultiplier { get; set; } = 1f;
    public float RegenPercentPerSecond { get; set; }
    public float CoinMultiplier { get; set; } = 1f;
    public float LifestealPercent { get; set; }
    public string OnHitBuff { get; set; } = "";
    public float OnHitBuffSeconds { get; set; }
}

public sealed class PrefixConfig
{
    public bool Enabled { get; set; } = true;
    public double BaseChance { get; set; } = 0.15;
    public double HardmodeChanceBonus { get; set; } = 0.05;
    public bool ShowNameOnClients { get; set; } = true;
    public string NameFormat { get; set; } = PrefixNames.DefaultFormat;
    public int BiomePlayerRangeTiles { get; set; } = 150;
    public int SpeedSyncIntervalTicks { get; set; } = 8;

    public List<string> ExcludedNpcs { get; set; } = new()
    {
        "ServantofCthulhu",
        "TheHungry",
        "TheHungryII",
        "LeechHead",
        "LeechBody",
        "LeechTail",
        "Probe",
        "DungeonGuardian",
        "PlanterasHook",
        "PlanterasTentacle"
    };

    public List<PrefixDef> Prefixes { get; set; } = DefaultPrefixes();

    public List<string> Sanitize()
    {
        var warnings = new List<string>();
        SanitizeScalarSettings();

        ExcludedNpcs ??= new List<string>();
        Prefixes ??= new List<PrefixDef>();

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sanitized = new List<PrefixDef>(Prefixes.Count);
        foreach (PrefixDef? prefix in Prefixes)
        {
            if (prefix is not null && SanitizePrefix(prefix, seenNames, warnings))
            {
                sanitized.Add(prefix);
            }
        }

        Prefixes = sanitized;
        return warnings;
    }

    private void SanitizeScalarSettings()
    {
        BaseChance = ClampFinite(BaseChance, 0.0, 1.0, 0.15);
        HardmodeChanceBonus = ClampFinite(HardmodeChanceBonus, 0.0, 1.0, 0.05);
        BiomePlayerRangeTiles = Math.Clamp(BiomePlayerRangeTiles, 20, 600);
        SpeedSyncIntervalTicks = Math.Clamp(SpeedSyncIntervalTicks, 1, 60);

        if (string.IsNullOrWhiteSpace(NameFormat))
        {
            NameFormat = PrefixNames.DefaultFormat;
        }
        else if (NameFormat.Length > 60)
        {
            NameFormat = NameFormat[..60];
        }
    }

    private static bool SanitizePrefix(PrefixDef prefix, HashSet<string> seenNames, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(prefix.Name))
        {
            warnings.Add("A prefix without a Name was skipped.");
            return false;
        }

        prefix.Name = prefix.Name.Trim();
        if (!seenNames.Add(prefix.Name))
        {
            warnings.Add($"Prefix '{prefix.Name}' appears twice, the second one was skipped.");
            return false;
        }

        if (!double.IsFinite(prefix.Weight) || prefix.Weight <= 0.0)
        {
            warnings.Add($"Prefix '{prefix.Name}' has Weight 0 or less, so it is skipped.");
            return false;
        }

        prefix.Biomes ??= new List<string>();
        prefix.NpcTypes ??= new List<string>();
        prefix.OnHitBuff ??= "";
        prefix.StrengthMultiplier = ClampFinite(prefix.StrengthMultiplier, 1f, 4f, 1f);
        prefix.SpeedMultiplier = ClampFinite(prefix.SpeedMultiplier, 0.5f, 3f, 1f);
        prefix.RegenPercentPerSecond = ClampFinite(prefix.RegenPercentPerSecond, 0f, 20f, 0f);
        prefix.CoinMultiplier = ClampFinite(prefix.CoinMultiplier, 0f, 20f, 1f);
        prefix.LifestealPercent = ClampFinite(prefix.LifestealPercent, 0f, 100f, 0f);
        prefix.OnHitBuffSeconds = ClampFinite(prefix.OnHitBuffSeconds, 0f, 30f, 0f);
        return true;
    }

    private static T ClampFinite<T>(T value, T min, T max, T fallback) where T : IFloatingPoint<T> =>
        T.IsFinite(value) ? T.Clamp(value, min, max) : fallback;

    public static List<PrefixDef> DefaultPrefixes() => new()
    {
        new PrefixDef { Name = "Strong", Weight = 20.0, StrengthMultiplier = 1.3f },
        new PrefixDef { Name = "Swift", Weight = 15.0, SpeedMultiplier = 1.5f },
        new PrefixDef { Name = "Brutal", Weight = 6.0, StrengthMultiplier = 1.6f, SpeedMultiplier = 0.85f },
        new PrefixDef { Name = "Regenerating", Weight = 10.0, StrengthMultiplier = 1.1f, RegenPercentPerSecond = 2f },
        new PrefixDef { Name = "Wealthy", Weight = 8.0, StrengthMultiplier = 1.2f, CoinMultiplier = 2f },
        new PrefixDef { Name = "Vampiric", Weight = 8.0, StrengthMultiplier = 1.15f, LifestealPercent = 50f },
        new PrefixDef { Name = "Venomous", Weight = 25.0, Biomes = new() { "Jungle" }, StrengthMultiplier = 1.2f, OnHitBuff = "Venom", OnHitBuffSeconds = 4f },
        new PrefixDef { Name = "Frostbitten", Weight = 25.0, Biomes = new() { "Snow" }, StrengthMultiplier = 1.2f, OnHitBuff = "Frostburn", OnHitBuffSeconds = 4f },
        new PrefixDef { Name = "Scorching", Weight = 25.0, Biomes = new() { "Desert" }, StrengthMultiplier = 1.2f, OnHitBuff = "OnFire", OnHitBuffSeconds = 4f },
        new PrefixDef { Name = "Corrupted", Weight = 25.0, Biomes = new() { "Corruption" }, StrengthMultiplier = 1.2f, OnHitBuff = "Weak", OnHitBuffSeconds = 8f },
        new PrefixDef { Name = "Bloodthirsty", Weight = 25.0, Biomes = new() { "Crimson" }, StrengthMultiplier = 1.2f, LifestealPercent = 25f, OnHitBuff = "Bleeding", OnHitBuffSeconds = 6f },
        new PrefixDef { Name = "Dazzling", Weight = 25.0, Biomes = new() { "Hallow" }, StrengthMultiplier = 1.2f, OnHitBuff = "Confused", OnHitBuffSeconds = 3f },
        new PrefixDef { Name = "Cursed", Weight = 25.0, Biomes = new() { "Dungeon" }, StrengthMultiplier = 1.3f, OnHitBuff = "Cursed", OnHitBuffSeconds = 2f },
        new PrefixDef { Name = "Infernal", Weight = 25.0, Biomes = new() { "Underworld" }, StrengthMultiplier = 1.2f, OnHitBuff = "OnFire3", OnHitBuffSeconds = 4f },
        new PrefixDef { Name = "Rotting", Weight = 25.0, NpcTypes = new() { "Zombie", "ZombieEskimo" }, StrengthMultiplier = 1.2f, OnHitBuff = "Poisoned", OnHitBuffSeconds = 6f },
        new PrefixDef
        {
            Name = "Gooey",
            Weight = 25.0,
            NpcTypes = new()
            {
                "BlueSlime", "GreenSlime", "IceSlime", "JungleSlime", "SandSlime",
                "SpikedIceSlime", "SpikedJungleSlime", "LavaSlime", "MotherSlime"
            },
            StrengthMultiplier = 1.15f,
            OnHitBuff = "Slimed",
            OnHitBuffSeconds = 5f
        },
        new PrefixDef
        {
            Name = "Bloodsucking",
            Weight = 25.0,
            NpcTypes = new() { "CaveBat", "JungleBat", "IceBat", "Hellbat", "GiantBat" },
            StrengthMultiplier = 1.1f,
            SpeedMultiplier = 1.2f,
            LifestealPercent = 100f
        },
        new PrefixDef
        {
            Name = "Rattling",
            Weight = 25.0,
            NpcTypes = new() { "Skeleton", "ArmoredSkeleton", "AngryBones" },
            StrengthMultiplier = 1.3f,
            RegenPercentPerSecond = 1f
        }
    };
}
