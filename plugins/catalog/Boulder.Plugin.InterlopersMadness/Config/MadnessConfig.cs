namespace Boulder.Plugin.InterlopersMadness;

public class BuffRule
{
    public bool Enabled { get; set; } = true;
    public int BuffId { get; set; }
    public int DurationTicks { get; set; } = 180;
}

public class BiomeCursesConfig
{
    public bool Enabled { get; set; } = true;
    public BuffRule CrimsonBiome { get; set; } = new() { BuffId = 30, DurationTicks = 180 };
    public BuffRule CorruptionBiome { get; set; } = new() { BuffId = 22, DurationTicks = 60 };
    public BuffRule CrimsonWater { get; set; } = new() { BuffId = 69, DurationTicks = 300 };
    public BuffRule CorruptionWater { get; set; } = new() { BuffId = 39, DurationTicks = 300 };
    public BuffRule Underworld { get; set; } = new() { BuffId = 24, DurationTicks = 180 };
    public BuffRule JungleWater { get; set; } = new() { BuffId = 20, DurationTicks = 300 };
    public BuffRule CorruptionUnderground { get; set; } = new() { BuffId = 80, DurationTicks = 60 };
    public BuffRule CrimsonUnderground { get; set; } = new() { BuffId = 36, DurationTicks = 180 };
}

public class CactusConfig
{
    public bool Enabled { get; set; } = true;
    public int Damage { get; set; } = 5;
    public int EvilDamage { get; set; } = 15;
    public int CooldownTicks { get; set; } = 40;
    public int MarginPixels { get; set; } = 2;
    public string DeathMessage { get; set; } = "{0} was pricked by a cactus.";
}

public class IceConfig
{
    public bool Enabled { get; set; } = true;
    public BuffRule Chilled { get; set; } = new() { BuffId = 46, DurationTicks = 10 };
    public List<int> IceTileIds { get; set; } = new() { 127, 161, 162, 163, 164, 200 };
    public int MarginPixels { get; set; } = 2;
    public BuffRule Freeze { get; set; } = new() { BuffId = 47, DurationTicks = 120 };
    public int BreaksToFreezeMoreThan { get; set; } = 15;
    public int BreakWindowTicks { get; set; } = 300;
}

public class ChlorophyteConfig
{
    public bool Enabled { get; set; } = true;
    public BuffRule Spored { get; set; } = new() { BuffId = 397, DurationTicks = 120 };
    public int TicksPerBlock { get; set; } = 120;
    public int MaxTicks { get; set; } = 600;
    public List<int> TileIds { get; set; } = new() { 211 };
}

public class MadnessConfig
{
    public const int MinIntervalTicks = 1;
    public const int MaxIntervalTicks = 600;
    public const int MaxDurationTicks = 216000;

    public bool Enabled { get; set; } = true;
    public int CheckIntervalTicks { get; set; } = 5;
    public int RefreshLeewayTicks { get; set; } = 15;
    public BiomeCursesConfig BiomeCurses { get; set; } = new();
    public CactusConfig Cactus { get; set; } = new();
    public IceConfig Ice { get; set; } = new();
    public ChlorophyteConfig Chlorophyte { get; set; } = new();
    public BossTrackerConfig BossTracker { get; set; } = new();
    public EnemyAurasConfig EnemyAuras { get; set; } = new();
    public WraithDodgeConfig WraithDodge { get; set; } = new();
    public WanderingEyeSplitConfig WanderingEyeSplit { get; set; } = new();
    public WerewolfDashConfig WerewolfDash { get; set; } = new();

    public List<string> Sanitize(int buffCount, int tileCount = 1000, int npcCount = 1000)
    {
        List<string> warnings = new();
        CheckIntervalTicks = Fit(CheckIntervalTicks, MinIntervalTicks, MaxIntervalTicks, "CheckIntervalTicks", warnings);
        RefreshLeewayTicks = Fit(RefreshLeewayTicks, 0, MaxIntervalTicks, "RefreshLeewayTicks", warnings);

        SanitizeBiomeCurses(buffCount, warnings);
        SanitizeCactus(warnings);
        SanitizeIce(buffCount, tileCount, warnings);
        SanitizeChlorophyte(buffCount, tileCount, warnings);

        BossTracker ??= new BossTrackerConfig();
        BossTracker.Sanitize(warnings);

        EnemyAuras ??= new EnemyAurasConfig();
        EnemyAuras.Sanitize(warnings, buffCount, npcCount);

        WraithDodge ??= new WraithDodgeConfig();
        WraithDodge.Sanitize(warnings, npcCount);

        WanderingEyeSplit ??= new WanderingEyeSplitConfig();
        WanderingEyeSplit.Sanitize(warnings, npcCount);

        WerewolfDash ??= new WerewolfDashConfig();
        WerewolfDash.Sanitize(warnings, npcCount);

        return warnings;
    }

    private void SanitizeBiomeCurses(int buffCount, List<string> warnings)
    {
        BiomeCurses ??= new BiomeCursesConfig();
        BiomeCursesConfig defaults = new();
        BiomeCurses.CrimsonBiome = FixRule(BiomeCurses.CrimsonBiome, defaults.CrimsonBiome, "BiomeCurses.CrimsonBiome", buffCount, warnings);
        BiomeCurses.CorruptionBiome = FixRule(BiomeCurses.CorruptionBiome, defaults.CorruptionBiome, "BiomeCurses.CorruptionBiome", buffCount, warnings);
        BiomeCurses.CrimsonWater = FixRule(BiomeCurses.CrimsonWater, defaults.CrimsonWater, "BiomeCurses.CrimsonWater", buffCount, warnings);
        BiomeCurses.CorruptionWater = FixRule(BiomeCurses.CorruptionWater, defaults.CorruptionWater, "BiomeCurses.CorruptionWater", buffCount, warnings);
        BiomeCurses.Underworld = FixRule(BiomeCurses.Underworld, defaults.Underworld, "BiomeCurses.Underworld", buffCount, warnings);
        BiomeCurses.JungleWater = FixRule(BiomeCurses.JungleWater, defaults.JungleWater, "BiomeCurses.JungleWater", buffCount, warnings);
        BiomeCurses.CorruptionUnderground = FixRule(BiomeCurses.CorruptionUnderground, defaults.CorruptionUnderground, "BiomeCurses.CorruptionUnderground", buffCount, warnings);
        BiomeCurses.CrimsonUnderground = FixRule(BiomeCurses.CrimsonUnderground, defaults.CrimsonUnderground, "BiomeCurses.CrimsonUnderground", buffCount, warnings);
    }

    private void SanitizeCactus(List<string> warnings)
    {
        Cactus ??= new CactusConfig();
        CactusConfig defaults = new();
        Cactus.Damage = Fit(Cactus.Damage, 0, 1000, "Cactus.Damage", warnings);
        Cactus.EvilDamage = Fit(Cactus.EvilDamage, 0, 1000, "Cactus.EvilDamage", warnings);
        Cactus.CooldownTicks = Fit(Cactus.CooldownTicks, 1, 3600, "Cactus.CooldownTicks", warnings);
        Cactus.MarginPixels = Fit(Cactus.MarginPixels, 0, 32, "Cactus.MarginPixels", warnings);
        if (string.IsNullOrWhiteSpace(Cactus.DeathMessage))
        {
            warnings.Add("Cactus.DeathMessage is empty, using the default.");
            Cactus.DeathMessage = defaults.DeathMessage;
        }
    }

    private void SanitizeIce(int buffCount, int tileCount, List<string> warnings)
    {
        Ice ??= new IceConfig();
        IceConfig defaults = new();
        Ice.Chilled = FixRule(Ice.Chilled, defaults.Chilled, "Ice.Chilled", buffCount, warnings);
        Ice.Freeze = FixRule(Ice.Freeze, defaults.Freeze, "Ice.Freeze", buffCount, warnings);
        Ice.MarginPixels = Fit(Ice.MarginPixels, 0, 32, "Ice.MarginPixels", warnings);
        Ice.BreaksToFreezeMoreThan = Fit(Ice.BreaksToFreezeMoreThan, 1, 1000, "Ice.BreaksToFreezeMoreThan", warnings);
        Ice.BreakWindowTicks = Fit(Ice.BreakWindowTicks, 1, 3600, "Ice.BreakWindowTicks", warnings);
        Ice.IceTileIds = FixTiles(Ice.IceTileIds, defaults.IceTileIds, "Ice.IceTileIds", tileCount, warnings);
    }

    private void SanitizeChlorophyte(int buffCount, int tileCount, List<string> warnings)
    {
        Chlorophyte ??= new ChlorophyteConfig();
        ChlorophyteConfig defaults = new();
        Chlorophyte.Spored = FixRule(Chlorophyte.Spored, defaults.Spored, "Chlorophyte.Spored", buffCount, warnings);
        Chlorophyte.TicksPerBlock = Fit(Chlorophyte.TicksPerBlock, 1, MaxDurationTicks, "Chlorophyte.TicksPerBlock", warnings);
        Chlorophyte.MaxTicks = Fit(Chlorophyte.MaxTicks, 1, MaxDurationTicks, "Chlorophyte.MaxTicks", warnings);
        if (Chlorophyte.MaxTicks < Chlorophyte.TicksPerBlock)
        {
            warnings.Add($"Chlorophyte.MaxTicks {Chlorophyte.MaxTicks} is below TicksPerBlock {Chlorophyte.TicksPerBlock}, using {Chlorophyte.TicksPerBlock}.");
            Chlorophyte.MaxTicks = Chlorophyte.TicksPerBlock;
        }

        Chlorophyte.TileIds = FixTiles(Chlorophyte.TileIds, defaults.TileIds, "Chlorophyte.TileIds", tileCount, warnings);
    }

    internal static int Fit(int value, int min, int max, string name, List<string> warnings)
    {
        if (value >= min && value <= max)
        {
            return value;
        }

        int clamped = Math.Clamp(value, min, max);
        warnings.Add($"{name} {value} is outside {min}-{max}, using {clamped}.");
        return clamped;
    }

    internal static int FixNpc(int id, int fallback, string name, int npcCount, List<string> warnings)
    {
        if (id >= 1 && id < npcCount)
        {
            return id;
        }

        warnings.Add($"{name} {id} is not an NPC (valid: 1-{npcCount - 1}), using {fallback}.");
        return fallback;
    }

    private static List<int> FixTiles(List<int>? ids, List<int> fallback, string name, int tileCount, List<string> warnings)
    {
        if (ids is null)
        {
            warnings.Add(name + " is missing, using the default.");
            return new List<int>(fallback);
        }

        List<int> valid = ids.Where(t => t >= 0 && t < tileCount).Distinct().ToList();
        if (valid.Count != ids.Distinct().Count())
        {
            warnings.Add($"{name} had IDs that are not tiles (valid: 0-{tileCount - 1}), they were removed.");
        }

        return valid;
    }

    private static BuffRule FixRule(BuffRule? rule, BuffRule fallback, string name, int buffCount, List<string> warnings)
    {
        if (rule is null)
        {
            warnings.Add(name + " is missing, using the default.");
            return fallback;
        }

        if (rule.BuffId < 1 || rule.BuffId >= buffCount)
        {
            warnings.Add($"{name}.BuffId {rule.BuffId} is not a buff (valid: 1-{buffCount - 1}), using {fallback.BuffId}.");
            rule.BuffId = fallback.BuffId;
        }

        rule.DurationTicks = Fit(rule.DurationTicks, 1, MaxDurationTicks, name + ".DurationTicks", warnings);
        return rule;
    }
}
