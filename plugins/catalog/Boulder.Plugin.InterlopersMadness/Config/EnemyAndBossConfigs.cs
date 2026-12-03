namespace Boulder.Plugin.InterlopersMadness;

public class BossTrackerConfig
{
    public bool Enabled { get; set; } = true;
    public bool Broadcast { get; set; } = true;
    public int TopPlayersInSummary { get; set; } = 5;
    public int EndGraceTicks { get; set; } = 120;
    public int MinSecondsToReport { get; set; } = 5;
    public int KeepFights { get; set; } = 20;
    public bool SaveToFile { get; set; } = true;
    public List<int> ExtraBossNpcIds { get; set; } = new();
    public string HeaderMessage { get; set; } = "Boss fight over: {boss} - {result} in {time}.";
    public string PlayerLineMessage { get; set; } = "{rank}. {player} - {damage} dmg ({percent}%), {dps} DPS, {hits} hits, {class}";
    public string FooterMessage { get; set; } = "Total {total} damage by {count} players. Most damage taken: {tank} ({tankDamage}). Deaths: {deaths}. Details: /bossstats <player>";
    public string ResultVictory { get; set; } = "victory";
    public string ResultFailed { get; set; } = "the boss got away";
    public string NoFightMessage { get; set; } = "No boss fight has been recorded yet.";
    public string PlayerNotFoundMessage { get; set; } = "No stats for '{player}' in that fight.";
    public List<string> DetailLines { get; set; } = new()
    {
        "{player} vs {boss} ({time}): {class}, {damage} dmg ({percent}%)",
        "DPS {dps} over the whole fight, {activeDps} while attacking",
        "Hits {hits}, crits {crits} ({critRate}%), biggest {biggest}, average {average}",
        "Weapons: {weapons}",
        "Damage taken {taken}, deaths {deaths}, alive {alive}%, healed others {healed}"
    };

    internal void Sanitize(List<string> warnings)
    {
        TopPlayersInSummary = MadnessConfig.Fit(TopPlayersInSummary, 1, 20, "BossTracker.TopPlayersInSummary", warnings);
        EndGraceTicks = MadnessConfig.Fit(EndGraceTicks, 0, 3600, "BossTracker.EndGraceTicks", warnings);
        MinSecondsToReport = MadnessConfig.Fit(MinSecondsToReport, 0, 600, "BossTracker.MinSecondsToReport", warnings);
        KeepFights = MadnessConfig.Fit(KeepFights, 1, 200, "BossTracker.KeepFights", warnings);
        ExtraBossNpcIds ??= new List<int>();

        BossTrackerConfig defaults = new();
        HeaderMessage = RequireText(HeaderMessage, defaults.HeaderMessage, "HeaderMessage", warnings);
        PlayerLineMessage = RequireText(PlayerLineMessage, defaults.PlayerLineMessage, "PlayerLineMessage", warnings);
        FooterMessage = RequireText(FooterMessage, defaults.FooterMessage, "FooterMessage", warnings);
        ResultVictory = RequireText(ResultVictory, defaults.ResultVictory, "ResultVictory", warnings);
        ResultFailed = RequireText(ResultFailed, defaults.ResultFailed, "ResultFailed", warnings);
        NoFightMessage = RequireText(NoFightMessage, defaults.NoFightMessage, "NoFightMessage", warnings);
        PlayerNotFoundMessage = RequireText(PlayerNotFoundMessage, defaults.PlayerNotFoundMessage, "PlayerNotFoundMessage", warnings);
        if (DetailLines is null || DetailLines.Count == 0)
        {
            warnings.Add("BossTracker.DetailLines is empty, using the default.");
            DetailLines = defaults.DetailLines;
        }
    }

    private static string RequireText(string? value, string fallback, string name, List<string> warnings)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        warnings.Add("BossTracker." + name + " is empty, using the default.");
        return fallback;
    }
}

public class AuraRule
{
    public bool Enabled { get; set; } = true;
    public int NpcId { get; set; }
    public int RadiusTiles { get; set; } = 8;
    public List<BuffRule> Buffs { get; set; } = new();
}

public class EnemyAurasConfig
{
    public bool Enabled { get; set; } = true;

    public AuraRule Corruptor { get; set; } = new()
    {
        NpcId = 94,
        RadiusTiles = 8,
        Buffs = new List<BuffRule>
        {
            new() { BuffId = 22, DurationTicks = 25 },
            new() { BuffId = 80, DurationTicks = 25 },
            new() { BuffId = 39, DurationTicks = 25 }
        }
    };

    public AuraRule Herpling { get; set; } = new()
    {
        NpcId = 174,
        RadiusTiles = 6,
        Buffs = new List<BuffRule>
        {
            new() { BuffId = 69, DurationTicks = 25 },
            new() { BuffId = 323, DurationTicks = 25 }
        }
    };

    public int BuffCheckTicks { get; set; } = 2;

    internal void Sanitize(List<string> warnings, int buffCount, int npcCount)
    {
        EnemyAurasConfig defaults = new();
        Corruptor = FixAura(Corruptor, defaults.Corruptor, "EnemyAuras.Corruptor", buffCount, npcCount, warnings);
        Herpling = FixAura(Herpling, defaults.Herpling, "EnemyAuras.Herpling", buffCount, npcCount, warnings);
        BuffCheckTicks = MadnessConfig.Fit(BuffCheckTicks, 1, 60, "EnemyAuras.BuffCheckTicks", warnings);
    }

    private static AuraRule FixAura(
        AuraRule? rule,
        AuraRule fallback,
        string name,
        int buffCount,
        int npcCount,
        List<string> warnings)
    {
        if (rule is null)
        {
            warnings.Add(name + " is missing, using the default.");
            return fallback;
        }

        rule.NpcId = MadnessConfig.FixNpc(rule.NpcId, fallback.NpcId, name + ".NpcId", npcCount, warnings);
        rule.RadiusTiles = MadnessConfig.Fit(rule.RadiusTiles, 1, 100, name + ".RadiusTiles", warnings);
        if (rule.Buffs is null)
        {
            warnings.Add(name + ".Buffs is missing, using the default.");
            rule.Buffs = fallback.Buffs;
            return rule;
        }

        List<BuffRule> validBuffs = new();
        for (int i = 0; i < rule.Buffs.Count; i++)
        {
            BuffRule? buffRule = rule.Buffs[i];
            if (buffRule is null || buffRule.BuffId < 1 || buffRule.BuffId >= buffCount)
            {
                warnings.Add($"{name}.Buffs[{i}] is not a buff (valid: 1-{buffCount - 1}), it was removed.");
                continue;
            }

            buffRule.DurationTicks = MadnessConfig.Fit(
                buffRule.DurationTicks,
                1,
                MadnessConfig.MaxDurationTicks,
                $"{name}.Buffs[{i}].DurationTicks",
                warnings);
            validBuffs.Add(buffRule);
        }

        rule.Buffs = validBuffs;
        return rule;
    }
}

public class WraithDodgeConfig
{
    public bool Enabled { get; set; } = true;
    public int NpcId { get; set; } = 82;
    public int DodgeChancePercent { get; set; } = 25;
    public int ImmunityTicks { get; set; } = 80;
    public int DashSpeed { get; set; }
    public int DashDurationTicks { get; set; } = 12;
    public bool Effect { get; set; } = true;
    public int SmokeBurstCount { get; set; } = 4;
    public string DodgeText { get; set; } = "Dodged!";

    internal void Sanitize(List<string> warnings, int npcCount)
    {
        NpcId = MadnessConfig.FixNpc(NpcId, 82, "WraithDodge.NpcId", npcCount, warnings);
        DodgeChancePercent = MadnessConfig.Fit(DodgeChancePercent, 0, 100, "WraithDodge.DodgeChancePercent", warnings);
        ImmunityTicks = MadnessConfig.Fit(ImmunityTicks, 0, 600, "WraithDodge.ImmunityTicks", warnings);
        DashSpeed = MadnessConfig.Fit(DashSpeed, 0, 30, "WraithDodge.DashSpeed", warnings);
        DashDurationTicks = MadnessConfig.Fit(DashDurationTicks, 0, 60, "WraithDodge.DashDurationTicks", warnings);
        SmokeBurstCount = MadnessConfig.Fit(SmokeBurstCount, 0, 12, "WraithDodge.SmokeBurstCount", warnings);
        DodgeText ??= string.Empty;
    }
}

public class WanderingEyeSplitConfig
{
    public bool Enabled { get; set; } = true;
    public int NpcId { get; set; } = 133;
    public int LifePercent { get; set; } = 50;
    public int MinEyes { get; set; } = 3;
    public int MaxEyes { get; set; } = 5;
    public int EyeNpcId { get; set; } = 2;
    public int SpreadSpeed { get; set; } = 4;

    internal void Sanitize(List<string> warnings, int npcCount)
    {
        NpcId = MadnessConfig.FixNpc(NpcId, 133, "WanderingEyeSplit.NpcId", npcCount, warnings);
        EyeNpcId = MadnessConfig.FixNpc(EyeNpcId, 2, "WanderingEyeSplit.EyeNpcId", npcCount, warnings);
        LifePercent = MadnessConfig.Fit(LifePercent, 1, 99, "WanderingEyeSplit.LifePercent", warnings);
        MinEyes = MadnessConfig.Fit(MinEyes, 1, 20, "WanderingEyeSplit.MinEyes", warnings);
        MaxEyes = MadnessConfig.Fit(MaxEyes, 1, 20, "WanderingEyeSplit.MaxEyes", warnings);
        if (MaxEyes < MinEyes)
        {
            warnings.Add($"WanderingEyeSplit.MaxEyes {MaxEyes} is below MinEyes {MinEyes}, using {MinEyes}.");
            MaxEyes = MinEyes;
        }

        SpreadSpeed = MadnessConfig.Fit(SpreadSpeed, 0, 20, "WanderingEyeSplit.SpreadSpeed", warnings);
    }
}

public class WerewolfDashConfig
{
    public bool Enabled { get; set; } = true;
    public int NpcId { get; set; } = 104;
    public int MinRangeTiles { get; set; } = 4;
    public int MaxRangeTiles { get; set; } = 14;
    public int MaxHeightDifferenceTiles { get; set; } = 5;
    public int Speed { get; set; } = 11;
    public int HopSpeed { get; set; } = 2;
    public int DurationTicks { get; set; } = 20;
    public int CooldownTicks { get; set; } = 240;

    internal void Sanitize(List<string> warnings, int npcCount)
    {
        NpcId = MadnessConfig.FixNpc(NpcId, 104, "WerewolfDash.NpcId", npcCount, warnings);
        MinRangeTiles = MadnessConfig.Fit(MinRangeTiles, 0, 100, "WerewolfDash.MinRangeTiles", warnings);
        MaxRangeTiles = MadnessConfig.Fit(MaxRangeTiles, 1, 100, "WerewolfDash.MaxRangeTiles", warnings);
        if (MaxRangeTiles < MinRangeTiles)
        {
            warnings.Add($"WerewolfDash.MaxRangeTiles {MaxRangeTiles} is below MinRangeTiles {MinRangeTiles}, using {MinRangeTiles}.");
            MaxRangeTiles = Math.Max(1, MinRangeTiles);
        }

        MaxHeightDifferenceTiles = MadnessConfig.Fit(MaxHeightDifferenceTiles, 0, 100, "WerewolfDash.MaxHeightDifferenceTiles", warnings);
        Speed = MadnessConfig.Fit(Speed, 1, 30, "WerewolfDash.Speed", warnings);
        HopSpeed = MadnessConfig.Fit(HopSpeed, 0, 16, "WerewolfDash.HopSpeed", warnings);
        DurationTicks = MadnessConfig.Fit(DurationTicks, 1, 120, "WerewolfDash.DurationTicks", warnings);
        CooldownTicks = MadnessConfig.Fit(CooldownTicks, 1, 7200, "WerewolfDash.CooldownTicks", warnings);
    }
}
