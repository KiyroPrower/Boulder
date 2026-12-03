using Boulder.Plugin.SmartQoL.Models;

namespace Boulder.Plugin.SmartQoL.Configuration;

public sealed class PluginConfig
{
    public const string FileName = "SmartQoL.json";

    // Module 1: Boss Fight DPS & Damage Recap
    public bool EnableBossRecap { get; set; } = true;
    public int BossRecapTopPlayers { get; set; } = 3;

    // Module 2: Smart Loot Magnet (with Throw-Grace Protection)
    public bool EnableLootMagnet { get; set; } = true;
    public MagnetMode DefaultMagnetMode { get; set; } = MagnetMode.CoinsOnly;
    public int MagnetRadiusTiles { get; set; } = 18;
    public float MagnetPullSpeed { get; set; } = 12f;
    public int MagnetUpdateIntervalTicks { get; set; } = 12;
    public int ThrowGraceSeconds { get; set; } = 4;

    // Module 3: Auto-Station Buff Aura
    public bool EnableStationAura { get; set; } = true;
    public bool DefaultStationAuraEnabled { get; set; } = true;
    public int StationScanRadiusTiles { get; set; } = 16;
    public int StationScanIntervalTicks { get; set; } = 90;
    public int StationBuffDurationMinutes { get; set; } = 10;

    // Module 4: Anti-Tombstone Shield
    public bool EnableAntiTombstone { get; set; } = true;
    public bool DefaultBlockTombstones { get; set; } = true;

    // Module 5: Multiplayer Smart Sleep
    public bool EnableSmartSleep { get; set; } = true;
    public float SleepRequiredPercentage { get; set; } = 0.5f;
    public int SleepSpeedMultiplier { get; set; } = 5;
    public bool PauseSleepDuringBossFight { get; set; } = true;

    // Module 6: Keep Potion Buffs on Death
    public bool EnableKeepBuffsOnDeath { get; set; } = true;
    public bool DefaultKeepBuffsOnDeath { get; set; } = true;
    public bool KeepBuffsFullDuration { get; set; } = false;
    public int KeepBuffsFallbackMinutes { get; set; } = 5;
    public int KeepBuffsMinRestoredSeconds { get; set; } = 15;
    public int[] KeepBuffsBlacklist { get; set; } = Array.Empty<int>();

    // Module 7: 30-Stack Infinite Potion Buffs (LuiAFK / Fargo's)
    public bool EnableInfinitePotionBuffs { get; set; } = true;
    public bool DefaultInfiniteBuffsEnabled { get; set; } = true;
    public int InfiniteBuffStackThreshold { get; set; } = 30;
    public bool InfiniteBuffsCheckBanks { get; set; } = true;
    public int[] InfiniteBuffsBlacklist { get; set; } = Array.Empty<int>();

    // Module 8: Where's My Items (Chest Finder)
    public bool EnableChestFinder { get; set; } = true;
    public int ChestFinderMaxResults { get; set; } = 6;

    // Module 9: Begone, Evil! (Biome Spread Control)
    public bool EnableBiomeSpreadControl { get; set; } = true;
    public bool BlockAllBiomeSpread { get; set; } = true;
    public int ProtectTownsRadiusTiles { get; set; } = 120;

    // Module 10: Boss Checklist & Town NPC Census
    public bool EnableChecklists { get; set; } = true;

    // Module 11: Friendly NPCs Don't Die
    public bool EnableImmortalTownNpcs { get; set; } = true;
    public bool AllowVoodooSacrifice { get; set; } = true;

    // Module 12: Team Buff Sharing (Consumable potions/foods/flasks + optional stations only; excludes gear buffs)
    public bool EnableTeamBuffShare { get; set; } = true;
    public bool DefaultTeamBuffShareEnabled { get; set; } = true;
    public int TeamShareRadiusTiles { get; set; } = 45;
    public bool TeamShareIncludeStations { get; set; } = true;
    public int[] TeamShareBlacklist { get; set; } = Array.Empty<int>();

    // Module 13: Auto-Open & Auto-Close Doors
    public bool EnableAutoDoors { get; set; } = true;
    public bool DefaultAutoDoorsEnabled { get; set; } = true;

    // Module 14: Boss Summon Refund & Event Cancel (Fargo's)
    public bool EnableBossSummonRefund { get; set; } = true;
    public bool EnableCancelEventCommand { get; set; } = true;

    // Module 15: World Tweaks (Fallen Stars, Meteors, Seasons)
    public float FallenStarMultiplier { get; set; } = 2.0f;
    public bool DisableMeteorDrops { get; set; } = false;
    public bool ForceHalloween { get; set; } = false;
    public bool ForceChristmas { get; set; } = false;

    // Module 16: Auto-Replant Trees & Gemtrees
    public bool EnableAutoReplant { get; set; } = true;
    public bool DefaultAutoReplantEnabled { get; set; } = true;
    public bool AutoReplantGemtrees { get; set; } = true;

    // Module 17: Portable Arena Buffs (Campfire / Heart Lantern / Star in a Bottle / Sunflower / Bast Statue)
    public bool EnablePortableArenaBuffs { get; set; } = true;
    public bool DefaultArenaBuffsEnabled { get; set; } = true;
    public bool PortableArenaCheckBanks { get; set; } = true;

    // Module 18: Spawn Rate Control (Peace / Normal / Battle / Zerg)
    public bool EnableSpawnRateControl { get; set; } = true;
    public SpawnRateMode DefaultSpawnRateMode { get; set; } = SpawnRateMode.Normal;
    public bool PauseBoostedSpawnsDuringBoss { get; set; } = true;

    // Module 19: Fast & Nighttime Town NPC Arrival
    public bool EnableFastTownNpcArrival { get; set; } = true;
    public int FastNpcCheckIntervalSeconds { get; set; } = 20;
    public bool AllowNightTownNpcSpawn { get; set; } = true;

    // Module 20: Rare Creature Radar & World Info (/qol radar, /qol world)
    public bool EnableRadarAndWorldInfo { get; set; } = true;
    public int RadarMaxResults { get; set; } = 8;

    // Module 21: Town & Arena Explosion Shield
    public bool EnableExplosionShield { get; set; } = true;
    public bool BlockHostileTileExplosions { get; set; } = true;
    public bool ProtectTownsFromPlayerBombs { get; set; } = true;
    public int ExplosionTownProtectRadiusTiles { get; set; } = 60;

    // Module 22: Critter Companionship Shield
    public bool EnableCritterProtection { get; set; } = true;
    public bool DefaultCritterProtectionEnabled { get; set; } = true;
    public bool ProtectPrismaticLacewing { get; set; } = true;

    // Module 23: Fast Sapling & Tree Growth
    public bool EnableFastSaplingGrowth { get; set; } = true;
    public int FastGrowthIntervalSeconds { get; set; } = 5;
    public int FastGrowthRadiusTiles { get; set; } = 60;
    public int FastGrowthChancePercent { get; set; } = 35;

    // Module 24: Bonus Mob Loot Roll (Bad Luck Protection)
    public bool EnableBonusMobLoot { get; set; } = true;
    public float BonusMobLootChance { get; set; } = 0.20f;
    public float BonusBossLootChance { get; set; } = 0.0f;

    // Module 25: Portable Nurse Heal (/qol heal)
    public bool EnablePortableNurse { get; set; } = true;
    public bool RequireNurseAlive { get; set; } = true;
    public int PortableNurseCooldownSeconds { get; set; } = 30;
    public bool AllowNurseHealDuringBoss { get; set; } = false;

    // Module 26: Structure & Resource Locator (/qol locate)
    public bool EnableStructureLocator { get; set; } = true;
    public int StructureLocatorCooldownSeconds { get; set; } = 5;

    // Module 27: Instant Hellevator Builder (/qol hellevator)
    public bool EnableHellevatorBuilder { get; set; } = true;
    public int HellevatorDefaultWidth { get; set; } = 3;
    public bool HellevatorPlaceRope { get; set; } = true;
    public bool HellevatorPlaceTorches { get; set; } = true;

    public void Normalize()
    {
        BossRecapTopPlayers = Math.Clamp(BossRecapTopPlayers, 1, 10);
        MagnetRadiusTiles = Math.Clamp(MagnetRadiusTiles, 4, 45);
        MagnetPullSpeed = Math.Clamp(MagnetPullSpeed, 4f, 24f);
        MagnetUpdateIntervalTicks = Math.Clamp(MagnetUpdateIntervalTicks, 4, 60);
        ThrowGraceSeconds = Math.Clamp(ThrowGraceSeconds, 1, 30);

        StationScanRadiusTiles = Math.Clamp(StationScanRadiusTiles, 4, 30);
        StationScanIntervalTicks = Math.Clamp(StationScanIntervalTicks, 30, 300);
        StationBuffDurationMinutes = Math.Clamp(StationBuffDurationMinutes, 1, 60);

        SleepRequiredPercentage = Math.Clamp(SleepRequiredPercentage, 0.01f, 1.0f);
        SleepSpeedMultiplier = Math.Clamp(SleepSpeedMultiplier, 2, 15);

        KeepBuffsFallbackMinutes = Math.Clamp(KeepBuffsFallbackMinutes, 1, 60);
        KeepBuffsMinRestoredSeconds = Math.Clamp(KeepBuffsMinRestoredSeconds, 5, 300);
        KeepBuffsBlacklist ??= Array.Empty<int>();

        InfiniteBuffStackThreshold = Math.Clamp(InfiniteBuffStackThreshold, 1, 9999);
        InfiniteBuffsBlacklist ??= Array.Empty<int>();
        ChestFinderMaxResults = Math.Clamp(ChestFinderMaxResults, 1, 15);
        ProtectTownsRadiusTiles = Math.Clamp(ProtectTownsRadiusTiles, 20, 400);
        TeamShareRadiusTiles = Math.Clamp(TeamShareRadiusTiles, 10, 150);
        TeamShareBlacklist ??= Array.Empty<int>();
        FallenStarMultiplier = Math.Clamp(FallenStarMultiplier, 1.0f, 10.0f);

        FastNpcCheckIntervalSeconds = Math.Clamp(FastNpcCheckIntervalSeconds, 5, 300);
        RadarMaxResults = Math.Clamp(RadarMaxResults, 1, 20);
        ExplosionTownProtectRadiusTiles = Math.Clamp(ExplosionTownProtectRadiusTiles, 15, 250);

        FastGrowthIntervalSeconds = Math.Clamp(FastGrowthIntervalSeconds, 2, 120);
        FastGrowthRadiusTiles = Math.Clamp(FastGrowthRadiusTiles, 16, 100);
        FastGrowthChancePercent = Math.Clamp(FastGrowthChancePercent, 1, 100);

        BonusMobLootChance = Math.Clamp(BonusMobLootChance, 0f, 1.0f);
        BonusBossLootChance = Math.Clamp(BonusBossLootChance, 0f, 1.0f);

        PortableNurseCooldownSeconds = Math.Clamp(PortableNurseCooldownSeconds, 0, 600);
        StructureLocatorCooldownSeconds = Math.Clamp(StructureLocatorCooldownSeconds, 0, 120);
        HellevatorDefaultWidth = Math.Clamp(HellevatorDefaultWidth, 2, 5);
    }
}
