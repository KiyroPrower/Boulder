namespace Boulder.Core.Configuration;

public enum MagnetMode
{
    Off = 0,
    CoinsOnly = 1,
    All = 2
}

public enum SpawnRateMode
{
    Normal = 0,
    Peace = 1,
    Battle = 2,
    Zerg = 3
}

/// <summary>
/// Extra built-in Quality-of-Life settings stored in boulder.json under "QoL", organized by sub-section.
/// Global meteor drop, evil biome spread, and base spawn multipliers live under "Gameplay".
/// </summary>
public sealed class QoLSettings
{
    public CombatQoLSettings Combat { get; set; } = new();
    public LootAndBuffsQoLSettings LootAndBuffs { get; set; } = new();
    public WorldQoLSettings World { get; set; } = new();
    public NpcsAndSpawnsQoLSettings NpcsAndSpawns { get; set; } = new();
    public ToolsQoLSettings Tools { get; set; } = new();

    public void Normalize()
    {
        Combat ??= new CombatQoLSettings();
        LootAndBuffs ??= new LootAndBuffsQoLSettings();
        World ??= new WorldQoLSettings();
        NpcsAndSpawns ??= new NpcsAndSpawnsQoLSettings();
        Tools ??= new ToolsQoLSettings();

        Combat.Normalize();
        LootAndBuffs.Normalize();
        World.Normalize();
        NpcsAndSpawns.Normalize();
        Tools.Normalize();
    }
}

public sealed class CombatQoLSettings
{
    public bool EnableBossRecap { get; set; } = true;
    public int BossRecapTopPlayers { get; set; } = 3;
    public bool EnableBossSummonRefund { get; set; } = true;
    public bool EnableCancelEventCommand { get; set; } = true;
    public bool EnableBonusMobLoot { get; set; } = true;
    public float BonusMobLootChance { get; set; } = 0.20f;
    public float BonusBossLootChance { get; set; } = 0.0f;
    public bool EnablePortableNurse { get; set; } = true;
    public bool RequireNurseAlive { get; set; } = true;
    public int PortableNurseCooldownSeconds { get; set; } = 30;
    public bool AllowNurseHealDuringBoss { get; set; } = false;

    public void Normalize()
    {
        BossRecapTopPlayers = Math.Clamp(BossRecapTopPlayers, 1, 10);
        BonusMobLootChance = Math.Clamp(BonusMobLootChance, 0f, 1.0f);
        BonusBossLootChance = Math.Clamp(BonusBossLootChance, 0f, 1.0f);
        PortableNurseCooldownSeconds = Math.Clamp(PortableNurseCooldownSeconds, 0, 600);
    }
}

public sealed class LootAndBuffsQoLSettings
{
    public bool EnableLootMagnet { get; set; } = true;
    public MagnetMode DefaultMagnetMode { get; set; } = MagnetMode.CoinsOnly;
    public int MagnetRadiusTiles { get; set; } = 18;
    public float MagnetPullSpeed { get; set; } = 12f;
    public int MagnetUpdateIntervalTicks { get; set; } = 12;
    public int ThrowGraceSeconds { get; set; } = 4;

    public bool EnableStationAura { get; set; } = true;
    public bool DefaultStationAuraEnabled { get; set; } = true;
    public int StationScanRadiusTiles { get; set; } = 16;
    public int StationScanIntervalTicks { get; set; } = 90;
    public int StationBuffDurationMinutes { get; set; } = 10;

    public bool EnableKeepBuffsOnDeath { get; set; } = true;
    public bool DefaultKeepBuffsOnDeath { get; set; } = true;
    public bool KeepBuffsFullDuration { get; set; } = false;
    public int KeepBuffsFallbackMinutes { get; set; } = 5;
    public int KeepBuffsMinRestoredSeconds { get; set; } = 15;
    public int[] KeepBuffsBlacklist { get; set; } = Array.Empty<int>();

    public bool EnableInfinitePotionBuffs { get; set; } = true;
    public bool DefaultInfiniteBuffsEnabled { get; set; } = true;
    public int InfiniteBuffStackThreshold { get; set; } = 30;
    public bool InfiniteBuffsCheckBanks { get; set; } = true;
    public int[] InfiniteBuffsBlacklist { get; set; } = Array.Empty<int>();

    public bool EnableTeamBuffShare { get; set; } = true;
    public bool DefaultTeamBuffShareEnabled { get; set; } = true;
    public int TeamShareRadiusTiles { get; set; } = 45;
    public bool TeamShareIncludeStations { get; set; } = true;
    public int[] TeamShareBlacklist { get; set; } = Array.Empty<int>();

    public bool EnablePortableArenaBuffs { get; set; } = true;
    public bool DefaultArenaBuffsEnabled { get; set; } = true;
    public bool PortableArenaCheckBanks { get; set; } = true;

    public void Normalize()
    {
        MagnetRadiusTiles = Math.Clamp(MagnetRadiusTiles, 4, 45);
        MagnetPullSpeed = Math.Clamp(MagnetPullSpeed, 4f, 24f);
        MagnetUpdateIntervalTicks = Math.Clamp(MagnetUpdateIntervalTicks, 4, 60);
        ThrowGraceSeconds = Math.Clamp(ThrowGraceSeconds, 1, 30);

        StationScanRadiusTiles = Math.Clamp(StationScanRadiusTiles, 4, 30);
        StationScanIntervalTicks = Math.Clamp(StationScanIntervalTicks, 30, 300);
        StationBuffDurationMinutes = Math.Clamp(StationBuffDurationMinutes, 1, 60);

        KeepBuffsFallbackMinutes = Math.Clamp(KeepBuffsFallbackMinutes, 1, 60);
        KeepBuffsMinRestoredSeconds = Math.Clamp(KeepBuffsMinRestoredSeconds, 5, 300);
        KeepBuffsBlacklist ??= Array.Empty<int>();

        InfiniteBuffStackThreshold = Math.Clamp(InfiniteBuffStackThreshold, 1, 9999);
        InfiniteBuffsBlacklist ??= Array.Empty<int>();

        TeamShareRadiusTiles = Math.Clamp(TeamShareRadiusTiles, 10, 150);
        TeamShareBlacklist ??= Array.Empty<int>();
    }
}

public sealed class WorldQoLSettings
{
    public bool EnableAntiTombstone { get; set; } = true;
    public bool DefaultBlockTombstones { get; set; } = true;

    public bool EnableSmartSleep { get; set; } = true;
    public float SleepRequiredPercentage { get; set; } = 0.5f;
    public int SleepSpeedMultiplier { get; set; } = 5;
    public bool PauseSleepDuringBossFight { get; set; } = true;

    public bool ProtectTownsFromBiomeSpread { get; set; } = true;
    public int ProtectTownsRadiusTiles { get; set; } = 120;

    public float FallenStarMultiplier { get; set; } = 2.0f;
    public bool ForceHalloween { get; set; } = false;
    public bool ForceChristmas { get; set; } = false;

    public bool EnableAutoDoors { get; set; } = true;
    public bool DefaultAutoDoorsEnabled { get; set; } = true;

    public bool EnableAutoReplant { get; set; } = true;
    public bool DefaultAutoReplantEnabled { get; set; } = true;
    public bool AutoReplantGemtrees { get; set; } = true;

    public bool EnableFastSaplingGrowth { get; set; } = true;
    public int FastGrowthIntervalSeconds { get; set; } = 5;
    public int FastGrowthRadiusTiles { get; set; } = 60;
    public int FastGrowthChancePercent { get; set; } = 35;

    public bool EnableExplosionShield { get; set; } = true;
    public bool BlockHostileTileExplosions { get; set; } = true;
    public bool ProtectTownsFromPlayerBombs { get; set; } = true;
    public int ExplosionTownProtectRadiusTiles { get; set; } = 60;

    public void Normalize()
    {
        SleepRequiredPercentage = SleepRequiredPercentage < 0.01f ? 0.01f : SleepRequiredPercentage > 1.0f ? 1.0f : SleepRequiredPercentage;
        FallenStarMultiplier = FallenStarMultiplier < 1.0f ? 1.0f : FallenStarMultiplier > 10.0f ? 10.0f : FallenStarMultiplier;
        SleepSpeedMultiplier = SleepSpeedMultiplier < 2 ? 2 : SleepSpeedMultiplier > 15 ? 15 : SleepSpeedMultiplier;
        ProtectTownsRadiusTiles = Math.Clamp(ProtectTownsRadiusTiles, 20, 400);
        FastGrowthIntervalSeconds = Math.Clamp(FastGrowthIntervalSeconds, 2, 120);
        FastGrowthRadiusTiles = Math.Clamp(FastGrowthRadiusTiles, 16, 100);
        FastGrowthChancePercent = Math.Clamp(FastGrowthChancePercent, 1, 100);
        ExplosionTownProtectRadiusTiles = Math.Clamp(ExplosionTownProtectRadiusTiles, 15, 250);
    }
}

public sealed class NpcsAndSpawnsQoLSettings
{
    public bool EnableImmortalTownNpcs { get; set; } = true;
    public bool AllowVoodooSacrifice { get; set; } = true;

    public bool EnableCritterProtection { get; set; } = true;
    public bool DefaultCritterProtectionEnabled { get; set; } = true;
    public bool ProtectPrismaticLacewing { get; set; } = true;

    public bool EnableFastTownNpcArrival { get; set; } = true;
    public int FastNpcCheckIntervalSeconds { get; set; } = 20;
    public bool AllowNightTownNpcSpawn { get; set; } = true;

    public bool EnableSpawnRateControl { get; set; } = true;
    public SpawnRateMode DefaultSpawnRateMode { get; set; } = SpawnRateMode.Normal;
    public bool PauseBoostedSpawnsDuringBoss { get; set; } = true;

    public void Normalize()
    {
        FastNpcCheckIntervalSeconds = Math.Clamp(FastNpcCheckIntervalSeconds, 5, 300);
    }
}

public sealed class ToolsQoLSettings
{
    public bool EnableChestFinder { get; set; } = true;
    public int ChestFinderMaxResults { get; set; } = 6;

    public bool EnableChecklists { get; set; } = true;

    public bool EnableRadarAndWorldInfo { get; set; } = true;
    public int RadarMaxResults { get; set; } = 8;

    public bool EnableStructureLocator { get; set; } = true;
    public int StructureLocatorCooldownSeconds { get; set; } = 5;

    public bool EnableHellevatorBuilder { get; set; } = true;
    public int HellevatorDefaultWidth { get; set; } = 3;
    public bool HellevatorPlaceRope { get; set; } = true;
    public bool HellevatorPlaceTorches { get; set; } = true;

    public void Normalize()
    {
        ChestFinderMaxResults = Math.Clamp(ChestFinderMaxResults, 1, 15);
        RadarMaxResults = Math.Clamp(RadarMaxResults, 1, 20);
        StructureLocatorCooldownSeconds = Math.Clamp(StructureLocatorCooldownSeconds, 0, 120);
        HellevatorDefaultWidth = Math.Clamp(HellevatorDefaultWidth, 2, 5);
    }
}
