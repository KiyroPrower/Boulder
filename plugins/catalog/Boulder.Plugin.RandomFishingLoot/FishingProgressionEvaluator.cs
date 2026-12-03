using Terraria;

namespace Boulder.Plugin.RandomFishingLoot;

internal static class FishingProgressionEvaluator
{
    public static LootPool BuildCurrentPool(FishingLootConfig config)
    {
        FishingLootStage? activeStage = ResolveActiveStage(config);
        List<PendingLootChoice> entries = new(config.AlwaysAvailable.Count + (activeStage?.Items.Count ?? 0));

        foreach (LootEntry entry in config.AlwaysAvailable)
        {
            entries.Add(ToChoice(entry, "always", "Always Available"));
        }

        if (activeStage is not null)
        {
            foreach (LootEntry entry in activeStage.Items)
            {
                entries.Add(ToChoice(entry, activeStage.Id, activeStage.Name));
            }
        }

        return LootPool.Create(entries);
    }

    public static PendingLootChoice? RollCurrentLootChoice(FishingLootConfig config) =>
        BuildCurrentPool(config).Next();

    public static FishingLootStage? ResolveActiveStage(FishingLootConfig config)
    {
        FishingLootStage? active = null;
        foreach (FishingLootStage stage in config.Stages)
        {
            if (IsStageUnlocked(stage))
            {
                active = stage;
            }
        }

        return active;
    }

    public static bool IsStageUnlocked(FishingLootStage stage)
    {
        UnlockConditions conditions = stage.Unlock;
        if (conditions.HardMode is bool hardMode && Main.hardMode != hardMode)
        {
            return false;
        }

        if (conditions.GameMode is int gameMode && Main.GameMode != gameMode)
        {
            return false;
        }

        foreach (string boss in conditions.Defeated)
        {
            if (!IsBossConditionMet(boss))
            {
                return false;
            }
        }

        foreach (string boss in conditions.NotDefeated)
        {
            if (IsBossConditionMet(boss))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsBossConditionMet(string boss) => boss switch
    {
        "slimeking" or "king_slime" => NPC.downedSlimeKing,
        "eye" or "eyeofcthulhu" or "eye_of_cthulhu" => NPC.downedBoss1,
        "evilboss" or "eaterorbrain" or "eater_or_brain" => NPC.downedBoss2,
        "skeletron" => NPC.downedBoss3,
        "queenbee" or "queen_bee" => NPC.downedQueenBee,
        "wof" or "wallofflesh" or "wall_of_flesh" => Main.hardMode,
        "anymech" or "mechany" or "mech_any" => NPC.downedMechBossAny,
        "twins" => NPC.downedMechBoss2,
        "destroyer" => NPC.downedMechBoss1,
        "skeletronprime" or "skeletron_prime" => NPC.downedMechBoss3,
        "allmechs" or "mechall" or "mech_all" => NPC.downedMechBoss1 && NPC.downedMechBoss2 && NPC.downedMechBoss3,
        "plantera" => NPC.downedPlantBoss,
        "golem" => NPC.downedGolemBoss,
        "cultist" or "lunaticcultist" or "lunatic_cultist" => NPC.downedAncientCultist,
        "moonlord" or "moon_lord" => NPC.downedMoonlord,
        _ => false
    };

    public static int RollStack(int minStack, int maxStack, int itemMaxStack)
    {
        int cappedMax = Math.Max(1, itemMaxStack);
        int min = Math.Clamp(minStack, 1, cappedMax);
        int max = Math.Clamp(maxStack, min, cappedMax);
        return min == max ? min : Random.Shared.Next(min, max + 1);
    }

    private static PendingLootChoice ToChoice(LootEntry entry, string stageId, string stageName)
    {
        int maxStack = entry.ResolvedMaxStack > 0
            ? entry.ResolvedMaxStack
            : FishingConfigStore.ResolveItemMaxStack(entry.ItemId);

        return new PendingLootChoice(
            entry.ItemId,
            FishingConfigStore.ResolveItemDisplayName(entry.Name, entry.ItemId),
            Math.Max(1, entry.Weight),
            entry.MinStack,
            entry.MaxStack,
            maxStack,
            stageId,
            stageName);
    }
}
