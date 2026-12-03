using Terraria.ID;

namespace Boulder.Plugin.RandomFishingLoot;

internal static class DefaultFishingConfigBuilder
{
    public static FishingLootConfig Build()
    {
        List<FishingLootStage> stages = new(10);
        stages.AddRange(BuildPreHardmodeStages());
        stages.AddRange(BuildHardmodeStages());
        stages.AddRange(BuildEndgameStages());

        return new FishingLootConfig
        {
            Version = 3,
            Notes = BuildNotes(),
            Enabled = true,
            Mode = FishingLootConfig.ProgressionItemsMode,
            AnnounceToPlayer = false,
            AllowQuestFish = true,
            AllowCrates = true,
            AlwaysAvailable = BuildAlwaysAvailable(),
            Stages = stages
        };
    }

    private static List<string> BuildNotes() =>
    [
        "Mode supports progression_items and random_npcs. Default is progression_items, replacing fishing loot based on boss progression.",
        "random_npcs mode rolls from all usable NPCs; configure RandomNpc to include bosses, friendly NPCs, town NPCs, and replacement chance.",
        "This is a progression-based fishing loot table unlocked by boss milestones. progression_items uses the highest unlocked stage combined with the AlwaysAvailable base pool.",
        "By default only materials, tools, potions, summon items, and progression utilities are included—no direct combat weapons (swords, staffs, bows, guns, explosives, etc.).",
        "If an entry is a combat weapon, the plugin automatically skips it on load.",
        "ItemId uses Terraria ItemID values. MinStack/MaxStack set the quantity range per catch.",
        "When AllowQuestFish is true, players on an Angler quest roll the current quest fish at vanilla uncommon odds instead of being overridden by the custom loot table.",
        "When AllowCrates is true, vanilla crates (Wooden, Iron, Golden, and biome crates) are preserved instead of being replaced by the custom loot table.",
        "Use /fishrand reload to hot-reload after editing, and /fishrand sample 12 to preview the current stage pool."
    ];

    private static List<LootEntry> BuildAlwaysAvailable() =>
    [
        E(ItemID.Wood, 8, 30, 120),
        E(ItemID.StoneBlock, 8, 30, 150),
        E(ItemID.DirtBlock, 7, 20, 80),
        E(ItemID.Gel, 7, 15, 60),
        E(ItemID.Torch, 7, 10, 50),
        E(ItemID.Rope, 6, 15, 60),
        E(ItemID.Bottle, 4, 2, 12),
        E(ItemID.BottledWater, 4, 2, 12),
        E(ItemID.Worm, 4, 2, 8),
        E(ItemID.ApprenticeBait, 4, 2, 6),
        E(ItemID.JourneymanBait, 3, 1, 4),
        E(ItemID.FishingPotion, 3, 1, 2),
        E(ItemID.SonarPotion, 3, 1, 2),
        E(ItemID.CratePotion, 2, 1, 2),
        E(ItemID.RecallPotion, 5, 1, 3),
        E(ItemID.HealingPotion, 5, 2, 8),
        E(ItemID.MiningPotion, 3, 1, 2),
        E(ItemID.SpelunkerPotion, 3, 1, 2),
        E(ItemID.SwiftnessPotion, 3, 1, 2),
        E(ItemID.IronskinPotion, 3, 1, 2),
        E(ItemID.Feather, 3, 1, 4)
    ];

    private static FishingLootStage[] BuildPreHardmodeStages() =>
    [
        BuildBootstrapStage(),
        BuildPreEvilStage(),
        BuildLatePreHardmodeStage()
    ];

    private static FishingLootStage BuildBootstrapStage() =>
        Stage(
            new StageMeta(
                "bootstrap",
                "Early Game",
                "From world start until Eye of Cthulhu; provides starter ores, early utility accessories, and basic supplies.",
                new UnlockConditions { NotDefeated = ["eye"] }),
            E(ItemID.CopperOre, 6, 12, 30),
            E(ItemID.TinOre, 6, 12, 30),
            E(ItemID.IronOre, 6, 10, 24),
            E(ItemID.LeadOre, 6, 10, 24),
            E(ItemID.SilverOre, 5, 8, 20),
            E(ItemID.TungstenOre, 5, 8, 20),
            E(ItemID.GoldOre, 4, 6, 16),
            E(ItemID.PlatinumOre, 4, 6, 16),
            E(ItemID.Lens, 5, 2, 6),
            E(ItemID.SuspiciousLookingEye, 2),
            E(ItemID.FallenStar, 4, 1, 4),
            E(ItemID.LifeCrystal, 2),
            E(ItemID.IronPickaxe, 1),
            E(ItemID.GoldPickaxe, 1),
            E(ItemID.BugNet, 2),
            E(ItemID.CloudinaBottle, 1),
            E(ItemID.HermesBoots, 1),
            E(ItemID.MagicMirror, 1),
            E(ItemID.RegenerationPotion, 3, 1, 3),
            E(ItemID.ShinePotion, 3, 1, 3),
            E(ItemID.NightOwlPotion, 2, 1, 2),
            E(ItemID.GillsPotion, 2, 1, 2),
            E(ItemID.BuilderPotion, 2, 1, 2));

    private static FishingLootStage BuildPreEvilStage() =>
        Stage(
            new StageMeta(
                "preevil",
                "Evil Ore Tier",
                "After Eye of Cthulhu and before Eater of Worlds / Brain of Cthulhu; provides boss summons and evil ores.",
                new UnlockConditions { Defeated = ["eye"], NotDefeated = ["evilboss"] }),
            E(ItemID.DemoniteOre, 6, 12, 30),
            E(ItemID.CrimtaneOre, 6, 12, 30),
            E(ItemID.WormFood, 2),
            E(ItemID.BloodySpine, 2),
            E(ItemID.RottenChunk, 5, 3, 8),
            E(ItemID.Vertebrae, 5, 3, 8),
            E(ItemID.VilePowder, 3, 2, 6),
            E(ItemID.ViciousPowder, 3, 2, 6),
            E(ItemID.Meteorite, 4, 15, 35),
            E(ItemID.Extractinator, 1),
            E(ItemID.BandofRegeneration, 1),
            E(ItemID.Hook, 2, 1, 2),
            E(ItemID.GravitationPotion, 2, 1, 2),
            E(ItemID.HunterPotion, 2, 1, 2),
            E(ItemID.BattlePotion, 2, 1, 2));

    private static FishingLootStage BuildLatePreHardmodeStage() =>
        Stage(
            new StageMeta(
                "prehardmode",
                "Late Pre-Hardmode",
                "After the Evil Boss and before Wall of Flesh; provides Dungeon, Jungle, and Underworld progression supplies.",
                new UnlockConditions { Defeated = ["evilboss"], NotDefeated = ["wof"] }),
            E(ItemID.ShadowScale, 5, 5, 14),
            E(ItemID.TissueSample, 5, 5, 14),
            E(ItemID.Hellstone, 6, 20, 45),
            E(ItemID.Obsidian, 5, 12, 30),
            E(ItemID.Hellforge, 1),
            E(ItemID.JungleSpores, 4, 4, 12),
            E(ItemID.Stinger, 4, 4, 10),
            E(ItemID.Vine, 3, 1, 3),
            E(ItemID.BeeWax, 3, 3, 10),
            E(ItemID.GuideVoodooDoll, 2),
            E(ItemID.Bone, 5, 20, 50),
            E(ItemID.Cobweb, 5, 20, 60),
            E(ItemID.Book, 3, 4, 10),
            E(ItemID.ShadowKey, 1),
            E(ItemID.NightmarePickaxe, 1),
            E(ItemID.DeathbringerPickaxe, 1),
            E(ItemID.MoltenPickaxe, 1),
            E(ItemID.ObsidianSkinPotion, 3, 1, 3),
            E(ItemID.WaterWalkingPotion, 2, 1, 2),
            E(ItemID.GravitationPotion, 2, 1, 2),
            E(ItemID.HeartreachPotion, 2, 1, 2));

    private static FishingLootStage[] BuildHardmodeStages() =>
    [
        BuildEarlyHardmodeStage(),
        BuildPostMechStage(),
        BuildPostAllMechsStage(),
        BuildPostPlanteraStage()
    ];

    private static FishingLootStage BuildEarlyHardmodeStage() =>
        Stage(
            new StageMeta(
                "hardmode",
                "Early Hardmode",
                "After Wall of Flesh and before the first Mechanical Boss; provides Hardmode ores, souls, and mechanical boss summons.",
                new UnlockConditions { Defeated = ["wof"], NotDefeated = ["anymech"] }),
            E(ItemID.CobaltOre, 6, 20, 60),
            E(ItemID.PalladiumOre, 6, 20, 60),
            E(ItemID.MythrilOre, 5, 18, 48),
            E(ItemID.OrichalcumOre, 5, 18, 48),
            E(ItemID.AdamantiteOre, 4, 15, 36),
            E(ItemID.TitaniumOre, 4, 15, 36),
            E(ItemID.CrystalShard, 4, 6, 18),
            E(ItemID.SoulofLight, 5, 5, 14),
            E(ItemID.SoulofNight, 5, 5, 14),
            E(ItemID.PixieDust, 4, 6, 18),
            E(ItemID.CursedFlame, 3, 5, 12),
            E(ItemID.Ichor, 3, 5, 12),
            E(ItemID.MechanicalEye, 2),
            E(ItemID.MechanicalWorm, 2),
            E(ItemID.MechanicalSkull, 2),
            E(ItemID.SoulofFlight, 2, 5, 14),
            E(ItemID.CobaltPickaxe, 1),
            E(ItemID.PalladiumPickaxe, 1),
            E(ItemID.MythrilPickaxe, 1),
            E(ItemID.OrichalcumPickaxe, 1),
            E(ItemID.AdamantitePickaxe, 1),
            E(ItemID.TitaniumPickaxe, 1),
            E(ItemID.MythrilAnvil, 1),
            E(ItemID.OrichalcumAnvil, 1),
            E(ItemID.AdamantiteForge, 1),
            E(ItemID.TitaniumForge, 1),
            E(ItemID.GreaterHealingPotion, 4, 3, 8),
            E(ItemID.GreaterManaPotion, 3, 3, 8),
            E(ItemID.EndurancePotion, 2, 1, 2),
            E(ItemID.LifeforcePotion, 2, 1, 2),
            E(ItemID.WrathPotion, 2, 1, 2),
            E(ItemID.RagePotion, 2, 1, 2));

    private static FishingLootStage BuildPostMechStage() =>
        Stage(
            new StageMeta(
                "postmech",
                "Post-First Mech Boss",
                "After any Mechanical Boss and before all three Mechanical Bosses; provides Hallowed Bars, Life Fruit, and combat potions.",
                new UnlockConditions { Defeated = ["anymech"], NotDefeated = ["allmechs"] }),
            E(ItemID.HallowedBar, 6, 10, 22),
            E(ItemID.LifeFruit, 3, 1, 3),
            E(ItemID.GreaterHealingPotion, 4, 4, 10),
            E(ItemID.EndurancePotion, 3, 1, 3),
            E(ItemID.LifeforcePotion, 2, 1, 2));

    private static FishingLootStage BuildPostAllMechsStage() =>
        Stage(
            new StageMeta(
                "postallmechs",
                "Post-All Mech Bosses",
                "After all Mechanical Bosses and before Plantera; unlocks mechanical souls, Chlorophyte Ore, and Hallowed-tier mining tools.",
                new UnlockConditions { Defeated = ["allmechs"], NotDefeated = ["plantera"] }),
            E(ItemID.HallowedBar, 6, 12, 28),
            E(ItemID.ChlorophyteOre, 6, 18, 40),
            E(ItemID.SoulofMight, 4, 5, 14),
            E(ItemID.SoulofSight, 4, 5, 14),
            E(ItemID.SoulofFright, 4, 5, 14),
            E(ItemID.LifeFruit, 3, 1, 4),
            E(ItemID.Drax, 1),
            E(ItemID.PickaxeAxe, 1),
            E(ItemID.GreaterHealingPotion, 4, 5, 12),
            E(ItemID.SpelunkerPotion, 3, 1, 3));

    private static FishingLootStage BuildPostPlanteraStage() =>
        Stage(
            new StageMeta(
                "postplantera",
                "Post-Plantera",
                "After Plantera and before Golem; provides Ectoplasm, Lihzahrd Power Cells, and high-tier recovery potions.",
                new UnlockConditions { Defeated = ["plantera"], NotDefeated = ["golem"] }),
            E(ItemID.Ectoplasm, 6, 6, 20),
            E(ItemID.LihzahrdPowerCell, 3, 1, 3),
            E(ItemID.TurtleShell, 2, 1, 3),
            E(ItemID.SpectreBar, 4, 5, 15),
            E(ItemID.ShroomiteBar, 4, 5, 15),
            E(ItemID.ChlorophytePickaxe, 1),
            E(ItemID.ChlorophyteDrill, 1),
            E(ItemID.GreaterHealingPotion, 4, 5, 15),
            E(ItemID.GreaterManaPotion, 4, 5, 15),
            E(ItemID.EndurancePotion, 3, 1, 3),
            E(ItemID.LifeforcePotion, 3, 1, 3));

    private static FishingLootStage[] BuildEndgameStages() =>
    [
        Stage(
            new StageMeta(
                "postgolem",
                "Post-Golem",
                "After Golem and before Lunatic Cultist; provides Beetle Husks, Truffle Worms, and optional event resources.",
                new UnlockConditions { Defeated = ["golem"], NotDefeated = ["cultist"] }),
            E(ItemID.BeetleHusk, 5, 4, 10),
            E(ItemID.TruffleWorm, 3, 1, 2),
            E(ItemID.LunarTabletFragment, 3, 4, 12),
            E(ItemID.Picksaw, 1),
            E(ItemID.GreaterHealingPotion, 4, 8, 20),
            E(ItemID.EndurancePotion, 3, 1, 3),
            E(ItemID.LifeforcePotion, 3, 1, 3)),

        Stage(
            new StageMeta(
                "lunar",
                "Lunar Events",
                "After Lunatic Cultist and before Moon Lord; provides Celestial Fragments and the Celestial Sigil.",
                new UnlockConditions { Defeated = ["cultist"], NotDefeated = ["moonlord"] }),
            E(ItemID.FragmentSolar, 5, 6, 18),
            E(ItemID.FragmentVortex, 5, 6, 18),
            E(ItemID.FragmentNebula, 5, 6, 18),
            E(ItemID.FragmentStardust, 5, 6, 18),
            E(ItemID.CelestialSigil, 2),
            E(ItemID.LunarHook, 1),
            E(ItemID.GreaterHealingPotion, 4, 8, 20),
            E(ItemID.GreaterManaPotion, 4, 8, 20),
            E(ItemID.SuperHealingPotion, 3, 3, 8)),

        Stage(
            new StageMeta(
                "postmoonlord",
                "Post-Moon Lord",
                "After Moon Lord; keeps endgame materials, recovery potions, and mining utility instead of falling back to early-game loot.",
                new UnlockConditions { Defeated = ["moonlord"] }),
            E(ItemID.LunarOre, 6, 10, 30),
            E(ItemID.FragmentSolar, 4, 8, 24),
            E(ItemID.FragmentVortex, 4, 8, 24),
            E(ItemID.FragmentNebula, 4, 8, 24),
            E(ItemID.FragmentStardust, 4, 8, 24),
            E(ItemID.SuperHealingPotion, 4, 5, 15),
            E(ItemID.GreaterManaPotion, 3, 8, 20),
            E(ItemID.SpelunkerPotion, 3, 2, 5),
            E(ItemID.MiningPotion, 3, 2, 5))
    ];

    private readonly record struct StageMeta(string Id, string Name, string Description, UnlockConditions Unlock);

    private static FishingLootStage Stage(StageMeta meta, params LootEntry[] items) => new()
    {
        Id = meta.Id,
        Name = meta.Name,
        Description = meta.Description,
        Unlock = meta.Unlock,
        Items = items.ToList()
    };

    private static LootEntry E(int itemId, int weight, int minStack = 1, int maxStack = 1) => new()
    {
        ItemId = itemId,
        Weight = weight,
        MinStack = minStack,
        MaxStack = maxStack
    };
}
