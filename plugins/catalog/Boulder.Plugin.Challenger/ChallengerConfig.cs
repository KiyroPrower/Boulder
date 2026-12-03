using System.Text.Json.Serialization;

namespace Boulder.Plugin.Challenger;

public sealed class ChallengerConfig
{
    [JsonPropertyName("Enable Challenge Mode"), JsonPropertyOrder(-5)]
    public bool EnableChallenge { get; set; } = true;

    [JsonPropertyName("Enable Custom Boss AI"), JsonPropertyOrder(-5)]
    public bool EnableBossAI { get; set; } = true;

    [JsonPropertyName("Enable Hardmode Boss AI Suite"), JsonPropertyOrder(-5)]
    public bool EnableHardmodeBossAI { get; set; } = true;

    [JsonPropertyName("Enable Lunar Armor & Hardmode Accessory Bonuses"), JsonPropertyOrder(-5)]
    public bool EnableHardmodeGearBonuses { get; set; } = true;

    [JsonPropertyName("Enable Hardmode Event Escalation (Blood Moon / Solar Eclipse)"), JsonPropertyOrder(-5)]
    public bool EnableHardmodeEventEscalation { get; set; } = true;

    [JsonPropertyName("Enable Hardmode Boss Victory Bounty"), JsonPropertyOrder(-5)]
    public bool EnableHardmodeBossBounty { get; set; } = true;

    [JsonPropertyName("Enable Chatterbox Mode"), JsonPropertyOrder(-5)]
    public bool EnableConsumptionMode { get; set; } = false;

    [JsonPropertyName("Enable Broadcast Chatterbox Mode"), JsonPropertyOrder(-5)]
    public bool EnableBroadcastConsumptionMode { get; set; } = true;

    [JsonPropertyName("Enable Monster Lifesteal"), JsonPropertyOrder(-4)]
    public bool EnableMonsterSucksBlood { get; set; } = true;

    [JsonPropertyName("Monster Lifesteal Ratio"), JsonPropertyOrder(-4)]
    public float BloodAbsorptionRatio { get; set; } = 0.25f;

    [JsonPropertyName("Boss Lifesteal Ratio"), JsonPropertyOrder(-4)]
    public float BloodAbsorptionRatioForBoss { get; set; } = 0.5f;

    [JsonPropertyName("Monster Heal Cap (Mobs Despawn Above 1.5x)"), JsonPropertyOrder(-4)]
    public float BloodAbsorptionRatioMax { get; set; } = 1.5f;

    [JsonPropertyName("All Monster Health Multiplier (Requires Custom Boss AI)"), JsonPropertyOrder(-3)]
    public float LifeXnum { get; set; } = 1.0f;

    [JsonPropertyName("Dash Accessory Dodge Cooldown (Seconds, Default 12)"), JsonPropertyOrder(-2)]
    public int CthulhuShieldTime { get; set; } = 5;

    [JsonPropertyName("Hive Pack Throw Bee Grenades")]
    public bool HivePack { get; set; } = true;

    [JsonPropertyName("Hive Pack Initial Projectile ID")]
    public int HivePackInitialProjId { get; set; } = 183;

    [JsonPropertyName("Hive Pack Initial Projectile Damage")]
    public int HivePackInitialProjDamage { get; set; } = 30;

    [JsonPropertyName("Hive Pack Initial Projectile Knockback")]
    public float HivePackInitialProjKnockback { get; set; } = 10f;

    [JsonPropertyName("Hive Pack Projectile Spawn Chance Denominator")]
    public int HivePackSpawnInterval { get; set; } = 3;

    [JsonPropertyName("Hive Pack Post-Explosion Projectile ID")]
    public int HivePackSecondaryProjId { get; set; } = 566;

    [JsonPropertyName("Hive Pack Post-Explosion Projectile Damage")]
    public int HivePackSecondaryProjDamage { get; set; } = 30;

    [JsonPropertyName("Hive Pack Post-Explosion Projectile Knockback")]
    public float HivePackSecondaryProjKnockback { get; set; } = 0f;

    [JsonPropertyName("Hive Pack Secondary Projectile Interval (Frames)")]
    public int HivePackSecondaryInterval { get; set; } = 240;

    [JsonPropertyName("Fossil Set Spawn Amber Light Orb")]
    public bool FossilArmorEffect { get; set; } = true;

    [JsonPropertyName("Fossil Set Projectile ID")]
    public int FossilArmorProjId { get; set; } = 732;

    [JsonPropertyName("Fossil Set Projectile Range")]
    public float FossilArmorProjSpeed { get; set; } = 48f;

    [JsonPropertyName("Fossil Set Enemy Detection Range")]
    public float FossilArmorDetectionRange { get; set; } = 3750f;

    [JsonPropertyName("Fossil Set Projectile Damage")]
    public int FossilArmorDamage { get; set; } = 25;

    [JsonPropertyName("Fossil Set Projectile Knockback")]
    public float FossilArmorKnockback { get; set; } = 8f;

    [JsonPropertyName("Fossil Set Projectile Interval (Frames)")]
    public float FossilArmorTime { get; set; } = 10f;

    [JsonPropertyName("Jungle Set Spawn Orbiting Spores")]
    public bool JungleArmorEffect { get; set; } = true;

    [JsonPropertyName("Jungle Set Projectile Range/Speed")]
    public float JungleArmorProjSpeed { get; set; } = 1.5f;

    [JsonPropertyName("Jungle Set Projectile ID 1")]
    public int JungleArmorProjId1 { get; set; } = 569;

    [JsonPropertyName("Jungle Set Projectile ID 2")]
    public int JungleArmorProjId2 { get; set; } = 572;

    [JsonPropertyName("Jungle Set Projectile Damage")]
    public int JungleArmorProjDamage { get; set; } = 35;

    [JsonPropertyName("Jungle Set Projectile Knockback")]
    public float JungleArmorProjKnockback { get; set; } = 8f;

    [JsonPropertyName("Jungle Set Projectile Interval (Frames)")]
    public int JungleArmorProjInterval { get; set; } = 1;

    [JsonPropertyName("Ninja Set Enable Dodge")]
    public bool NinjaArmorEffect { get; set; } = true;

    [JsonPropertyName("Ninja Set Dodge Chance Random Divisor (0 = 100%)")]
    public int NinjaArmorDodgeDivisor { get; set; } = 2;

    [JsonPropertyName("Ninja Set Dodge Projectile ID")]
    public int NinjaArmorProjId { get; set; } = 196;

    [JsonPropertyName("Ninja Set Dodge Projectile Damage")]
    public int NinjaArmorProjDamage { get; set; } = 0;

    [JsonPropertyName("Ninja Set Dodge Projectile Knockback")]
    public float NinjaArmorProjKnockback { get; set; } = 0f;

    [JsonPropertyName("Shadow Set Projectile ID")]
    public int ShadowArmorProjId { get; set; } = 307;

    [JsonPropertyName("Shadow Set Projectile Damage")]
    public int ShadowArmorProjDamage { get; set; } = 40;

    [JsonPropertyName("Shadow Set Projectile Knockback")]
    public float ShadowArmorProjKnockback { get; set; } = 2f;

    [JsonPropertyName("Shadow Set Projectile Interval (Frames)")]
    public int ShadowArmorInterval { get; set; } = 180;

    [JsonPropertyName("Crimson Set Projectile ID")]
    public int CrimsonArmorProjId { get; set; } = 305;

    [JsonPropertyName("Crimson Set Projectile Damage")]
    public int CrimsonArmorProjDamage { get; set; } = 0;

    [JsonPropertyName("Crimson Set Projectile Knockback")]
    public float CrimsonArmorProjKnockback { get; set; } = 0f;

    [JsonPropertyName("Crimson Set Projectile Interval (Frames)")]
    public int CrimsonArmorInterval { get; set; } = 300;

    [JsonPropertyName("Meteor Set Drop Falling Stars")]
    public bool MeteorArmorEffect { get; set; } = true;

    [JsonPropertyName("Meteor Set Projectile ID")]
    public int MeteorArmorProjId { get; set; } = 725;

    [JsonPropertyName("Meteor Set Projectile Range")]
    public int MeteorArmorProjDamage { get; set; } = 1000;

    [JsonPropertyName("Meteor Set Projectile Speed (Per Frame)")]
    public float MeteorArmorProjSpeed { get; set; } = 8f;

    [JsonPropertyName("Meteor Set Projectile Interval (Frames)")]
    public int MeteorArmorInterval { get; set; } = 120;

    [JsonPropertyName("Necro Set Spawn Extra Projectiles")]
    public bool NecroArmor { get; set; } = true;

    [JsonPropertyName("Necro Set On-Hit Projectile ID")]
    public int NecroArmorHurtProjId { get; set; } = 532;

    [JsonPropertyName("Necro Set On-Hit Projectile Damage")]
    public int NecroArmorHurtProjDamage { get; set; } = 20;

    [JsonPropertyName("Necro Set On-Hit Projectile Knockback")]
    public float NecroArmorHurtProjKnockback { get; set; } = 5f;

    [JsonPropertyName("Necro Set On-Hit Projectile Interval (Frames)")]
    public int NecroArmorHurtInterval { get; set; } = 4;

    [JsonPropertyName("Necro Set Attack Projectile ID")]
    public int NecroArmorAttackProjId { get; set; } = 117;

    [JsonPropertyName("Necro Set Attack Projectile Damage")]
    public int NecroArmorAttackProjDamage { get; set; } = 20;

    [JsonPropertyName("Necro Set Attack Projectile Knockback")]
    public float NecroArmorAttackProjKnockback { get; set; } = 2f;

    [JsonPropertyName("Necro Set Attack Projectile Interval (Frames)")]
    public int NecroArmorAttackInterval { get; set; } = 1;

    [JsonPropertyName("Obsidian Set Double Loot Drops")]
    public bool ObsidianArmorEffect { get; set; } = true;

    [JsonPropertyName("Obsidian Set Max Loot Rarity")]
    public int ObsidianArmorMaxRarity { get; set; } = 2;

    [JsonPropertyName("Crystal Assassin Set Release Crystal Shards")]
    public bool CrystalAssassinArmorEffect { get; set; } = true;

    [JsonPropertyName("Crystal Assassin Set Auto Projectile ID")]
    public int CrystalAssassinAutoProjId { get; set; } = 90;

    [JsonPropertyName("Crystal Assassin Set On-Hit Projectile ID")]
    public int CrystalAssassinHurtProjId { get; set; } = 94;

    [JsonPropertyName("Crystal Assassin Set Projectile Interval (Frames)")]
    public int CrystalAssassinInterval { get; set; } = 50;

    [JsonPropertyName("Spider Set NPC Debuff 1 ID")]
    public int SpiderArmorDebuff1Id { get; set; } = 70;

    [JsonPropertyName("Spider Set NPC Debuff 1 Duration")]
    public int SpiderArmorDebuff1Duration { get; set; } = 180;

    [JsonPropertyName("Spider Set NPC Debuff 2 ID")]
    public int SpiderArmorDebuff2Id { get; set; } = 20;

    [JsonPropertyName("Spider Set NPC Debuff 2 Duration")]
    public int SpiderArmorDebuff2Duration { get; set; } = 360;

    [JsonPropertyName("Forbidden Set Release Projectiles")]
    public bool ForbiddenArmorEffect { get; set; } = true;

    [JsonPropertyName("Forbidden Set Projectile ID")]
    public int ForbiddenArmorProjId { get; set; } = 950;

    [JsonPropertyName("Forbidden Set Projectile Damage")]
    public int ForbiddenArmorProjDamage { get; set; } = 125;

    [JsonPropertyName("Forbidden Set Projectile Chance Denominator")]
    public int ForbiddenArmorChanceDivisor { get; set; } = 15;

    [JsonPropertyName("Forbidden Set Projectile Range")]
    public int ForbiddenArmorRange { get; set; } = 300;

    [JsonPropertyName("Frost Set Drop Projectiles")]
    public bool FrostArmorEffect { get; set; } = true;

    [JsonPropertyName("Frost Set Projectile ID")]
    public int FrostArmorProjId { get; set; } = 297;

    [JsonPropertyName("Frost Set Projectile Damage")]
    public int FrostArmorProjDamage { get; set; } = 40;

    [JsonPropertyName("Frost Set Projectile Knockback")]
    public float FrostArmorProjKnockback { get; set; } = 5f;

    [JsonPropertyName("Frost Set Projectile Interval (Frames)")]
    public int FrostArmorInterval { get; set; } = 60;

    [JsonPropertyName("Hallowed Set Extra Projectile Damage Ratio (Default 55%)")]
    public double HallowedArmorDamageRatio { get; set; } = 0.35;

    [JsonPropertyName("Hallowed Set Projectile ID 1")]
    public int HallowedArmorProjId1 { get; set; } = 156;

    [JsonPropertyName("Hallowed Set Projectile ID 2")]
    public int HallowedArmorProjId2 { get; set; } = 157;

    [JsonPropertyName("Hallowed Set Projectile Interval (Frames)")]
    public int HallowedArmorInterval { get; set; } = 2;

    [JsonPropertyName("Chlorophyte Set Bonus Max HP")]
    public int ChlorophyteArmorBonusHp { get; set; } = 100;

    [JsonPropertyName("Turtle Set Bonus Max HP")]
    public int TurtleArmorBonusHp { get; set; } = 120;

    [JsonPropertyName("Turtle Set Projectile ID")]
    public int TurtleArmorProjId { get; set; } = 338;

    [JsonPropertyName("Turtle Set Projectile Damage")]
    public int TurtleArmorProjDamage { get; set; } = 50;

    [JsonPropertyName("Turtle Set Projectile Interval (Seconds, Default 3)")]
    public int TurtleArmorIntervalSeconds { get; set; } = 3;

    [JsonPropertyName("Tiki Set Bonus Max HP")]
    public int TikiArmorBonusHp { get; set; } = 200;

    [JsonPropertyName("Tiki Set Projectile ID")]
    public int TikiArmorProjId { get; set; } = 523;

    [JsonPropertyName("Tiki Set Projectile Damage Multiplier")]
    public float TikiArmorDamageMultiplier { get; set; } = 1.2f;

    [JsonPropertyName("Tiki Set Projectile Interval (Frames)")]
    public int TikiArmorInterval { get; set; } = 2;

    [JsonPropertyName("Spooky Set Spawn Projectiles")]
    public bool SpookyArmorEffect { get; set; } = true;

    [JsonPropertyName("Spooky Set Daytime Projectile ID")]
    public int SpookyArmorDayProjId { get; set; } = 316;

    [JsonPropertyName("Spooky Set Nighttime Projectile ID")]
    public int SpookyArmorNightProjId { get; set; } = 321;

    [JsonPropertyName("Spooky Set Projectile Damage Multiplier (Default 0.2)")]
    public double SpookyArmorDamageMultiplier { get; set; } = 0.8;

    [JsonPropertyName("Spooky Set Projectile Interval (Frames)")]
    public int SpookyArmorInterval { get; set; } = 10;

    [JsonPropertyName("Shroomite Set Spawn Projectiles")]
    public bool ShroomiteArmorEffect { get; set; } = true;

    [JsonPropertyName("Shroomite Set Projectile ID")]
    public int ShroomiteArmorProjId { get; set; } = 819;

    [JsonPropertyName("Shroomite Set Projectile Damage Multiplier")]
    public float ShroomiteArmorDamageMultiplier { get; set; } = 0.6f;

    [JsonPropertyName("Shroomite Set Projectile Knockback")]
    public float ShroomiteArmorKnockback { get; set; } = 1.14514f;

    [JsonPropertyName("Shroomite Set Projectile Interval (Frames)")]
    public int ShroomiteArmorInterval { get; set; } = 1;

    [JsonPropertyName("Beetle Set Bonus Max HP")]
    public int BeetleArmorBonusHp { get; set; } = 180;

    [JsonPropertyName("Beetle Set Ally Heal Conversion Ratio (Default 30%)")]
    public double BeetleArmorHealRatio { get; set; } = 0.5;

    [JsonPropertyName("Beetle Set Heal Amount Reduction (Default 0)")]
    public int OtherPlayerHealAmount { get; set; } = 15;

    [JsonPropertyName("Beetle Set Paladin Shield Projectile Damage Multiplier (Default 90%)")]
    public float BeetleArmorPaladinMultiplier { get; set; } = 1.5f;

    [JsonPropertyName("Beetle Set Projectile ID")]
    public int BeetleArmorProjId { get; set; } = 866;

    [JsonPropertyName("Beetle Set Healing Projectile Interval (Frames)")]
    public int BeetleArmorHealInterval { get; set; } = 1;

    [JsonPropertyName("Beetle Set Attack Projectile Interval (Frames)")]
    public int BeetleArmorAttackInterval { get; set; } = 1;

    [JsonPropertyName("Royal Gel Enable Item Rain"), JsonPropertyOrder(1)]
    public bool RoyalGel { get; set; } = true;

    [JsonPropertyName("Royal Gel Item Rain Chance"), JsonPropertyOrder(1)]
    public int RoyalGelChance { get; set; } = 25;

    [JsonPropertyName("Royal Gel Item Rain Interval (Frames)"), JsonPropertyOrder(1)]
    public int RoyalGelTimer { get; set; } = 180;

    [JsonPropertyName("Royal Gel Item Rain List"), JsonPropertyOrder(1)]
    public int[] RoyalGelList { get; set; } = [75];

    [JsonPropertyName("Volatile Gelatin On-Hit Drop Item List"), JsonPropertyOrder(1)]
    public int[] VolatileGelatin { get; set; } = [72, 75, 501, 502];

    [JsonPropertyName("Spectre Set Bonus Max HP and Mana"), JsonPropertyOrder(2)]
    public int SpectreArmorBonusStat { get; set; } = 80;

    [JsonPropertyName("Spectre Hood Spawn Projectiles"), JsonPropertyOrder(2)]
    public bool SpectreHoodSpawnProjs { get; set; } = true;

    [JsonPropertyName("Spectre Mask Spawn Projectiles"), JsonPropertyOrder(2)]
    public bool SpectreMaskSpawnProjs { get; set; } = false;

    [JsonPropertyName("Spectre Set Projectile ID"), JsonPropertyOrder(2)]
    public int SpectreArmorAttackProjId { get; set; } = 79;

    [JsonPropertyName("Spectre Set Projectile Damage Multiplier"), JsonPropertyOrder(2)]
    public float SpectreArmorAttackDamageScale { get; set; } = 50f;

    [JsonPropertyName("Spectre Set Projectile Knockback"), JsonPropertyOrder(2)]
    public float SpectreArmorAttackKnockback { get; set; } = 0f;

    [JsonPropertyName("Spectre Set Orbiting Projectile ID"), JsonPropertyOrder(2)]
    public int SpectreArmorOrbitProjId { get; set; } = 299;

    [JsonPropertyName("Spectre Set Orbiting Projectile Damage"), JsonPropertyOrder(2)]
    public int SpectreArmorOrbitDamage { get; set; } = 0;

    [JsonPropertyName("Spectre Set Orbiting Projectile Knockback"), JsonPropertyOrder(2)]
    public float SpectreArmorOrbitKnockback { get; set; } = 0f;

    [JsonPropertyName("Spectre Set Attack Projectile Interval (Frames)"), JsonPropertyOrder(2)]
    public int SpectreArmorAttackInterval { get; set; } = 2;

    [JsonPropertyName("Spectre Set Permanent Buffs"), JsonPropertyOrder(2)]
    public int[] SpectreArmorPermanentBuffs { get; set; } = [6, 7, 181, 178];

    [JsonPropertyName("Bee Set Release Projectiles"), JsonPropertyOrder(3)]
    public bool BeeArmorEffect { get; set; } = true;

    [JsonPropertyName("Bee Set Buff Duration (Frames)"), JsonPropertyOrder(3)]
    public int BeeArmorBuffDuration { get; set; } = 150;

    [JsonPropertyName("Bee Set Projectile Interval (Frames)"), JsonPropertyOrder(3)]
    public int BeeArmorBuffInterval { get; set; } = 120;

    [JsonPropertyName("Bee Set Permanent Buffs"), JsonPropertyOrder(3)]
    public int[] BeeArmorPermanentBuffs { get; set; } = [48];

    [JsonPropertyName("Molten Set Permanent Buffs"), JsonPropertyOrder(4)]
    public int[] MoltenArmorPermanentBuffs { get; set; } = [1, 172];

    [JsonPropertyName("Angler Set Permanent Buffs"), JsonPropertyOrder(5)]
    public int[] AnglerArmorPermanentBuffs { get; set; } = [106, 123, 121, 122];

    [JsonPropertyName("Mining Set Enable Vein Miner"), JsonPropertyOrder(6)]
    public bool MiningArmorVeinMiner { get; set; } = true;

    [JsonPropertyName("Mining Set Permanent Buffs"), JsonPropertyOrder(6)]
    public int[] MiningArmorPermanentBuffs { get; set; } = [104, 192];

    [JsonPropertyName("Mining Set Vein Miner Tile IDs"), JsonPropertyOrder(6)]
    public int[] VeinMinerTileIds { get; set; } =
    [
        6, 7, 8, 9, 166, 167, 168, 169, 22, 221, 222, 223, 224, 232,
        37, 404, 408, 48, 481, 482, 483, 56, 571, 58, 63, 64, 65, 66,
        67, 68, 107, 108, 111, 123, 178, 204, 211, 229, 230
    ];

    [JsonPropertyName("Worm Scarf Enable Buff Immunity"), JsonPropertyOrder(7)]
    public bool EnableWormScarf { get; set; } = true;

    [JsonPropertyName("Worm Scarf Buff Slots Checked"), JsonPropertyOrder(7)]
    public int WormScarfBuffSlotsChecked { get; set; } = 22;

    [JsonPropertyName("Worm Scarf Immune Debuff List (Clears All Buffs When Triggered)"), JsonPropertyOrder(7)]
    public int[] WormScarfImmuneList { get; set; } = [];

    [JsonPropertyName("Worm Scarf Permanent Buffs"), JsonPropertyOrder(7)]
    public int[] WormScarfPermanentBuffs { get; set; } = [5, 114, 215];

    [JsonPropertyName("Magic Quiver Enable Ammo Refill"), JsonPropertyOrder(8)]
    public bool RefillEnabled { get; set; } = true;

    [JsonPropertyName("Magic Quiver Refill Interval (Frames)"), JsonPropertyOrder(8)]
    public int RefillInterval { get; set; } = 20;

    [JsonPropertyName("Magic Quiver Refill Stack Size"), JsonPropertyOrder(8)]
    public int RefillStackSize { get; set; } = 99;

    [JsonPropertyName("Magic Quiver Refill Ammo IDs"), JsonPropertyOrder(8)]
    public int[] RefillAmmoIds { get; set; } = [40, 41, 47, 51, 516, 545, 988, 1235, 1334, 1341, 3003, 3568, 5348];

    [JsonPropertyName("Magic Quiver Permanent Buffs"), JsonPropertyOrder(8)]
    public int[] RefillPermanentBuffs { get; set; } = [16, 93, 112];

    [JsonPropertyName("Solar Flare Set Bonus Max HP"), JsonPropertyOrder(9)]
    public int SolarArmorMaxLife { get; set; } = 120;

    [JsonPropertyName("Solar Flare Set Active Skill Cooldown (Seconds)"), JsonPropertyOrder(9)]
    public int SolarSkillCooldownSeconds { get; set; } = 15;

    [JsonPropertyName("Vortex Set Active Skill Cooldown (Seconds)"), JsonPropertyOrder(9)]
    public int VortexSkillCooldownSeconds { get; set; } = 15;

    [JsonPropertyName("Nebula Set Bonus Max Mana"), JsonPropertyOrder(9)]
    public int NebulaArmorMaxMana { get; set; } = 80;

    [JsonPropertyName("Nebula Set Active Skill Cooldown (Seconds)"), JsonPropertyOrder(9)]
    public int NebulaSkillCooldownSeconds { get; set; } = 15;

    [JsonPropertyName("Stardust Set Bonus Max HP"), JsonPropertyOrder(9)]
    public int StardustArmorMaxLife { get; set; } = 80;

    [JsonPropertyName("Stardust Set Active Skill Cooldown (Seconds)"), JsonPropertyOrder(9)]
    public int StardustSkillCooldownSeconds { get; set; } = 18;

    [JsonPropertyName("Shiny Stone Aegis Heal Amount"), JsonPropertyOrder(10)]
    public int ShinyStoneHealAmount { get; set; } = 60;

    [JsonPropertyName("Shiny Stone Aegis Cooldown (Seconds)"), JsonPropertyOrder(10)]
    public int ShinyStoneCooldownSeconds { get; set; } = 20;

    [JsonPropertyName("Soaring Insignia Prismatic Burst Cooldown (Seconds)"), JsonPropertyOrder(10)]
    public int SoaringInsigniaCooldownSeconds { get; set; } = 12;

    [JsonPropertyName("Ankh Shield Retaliation Cooldown (Seconds)"), JsonPropertyOrder(10)]
    public int AnkhShieldCooldownSeconds { get; set; } = 3;

    [JsonPropertyName("Hardmode Boss AI Projectile Damage Multiplier"), JsonPropertyOrder(11)]
    public float HardmodeBossDamageMultiplier { get; set; } = 1.0f;
}
