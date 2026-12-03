using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.RandomFishingLoot;

internal static class QuestFishHelper
{
    // Vanilla fishing crate ItemIDs matching Terraria 1.4.6.1 ItemID.Sets.IsFishingCrate.
    // Named constants keep compile-time safety across Terraria updates.
    private static readonly HashSet<int> CrateItemIds =
    [
        ItemID.WoodenCrate,
        ItemID.IronCrate,
        ItemID.GoldenCrate,
        ItemID.CorruptFishingCrate,
        ItemID.CrimsonFishingCrate,
        ItemID.DungeonFishingCrate,
        ItemID.FloatingIslandFishingCrate,
        ItemID.HallowedFishingCrate,
        ItemID.JungleFishingCrate,
        ItemID.WoodenCrateHard,
        ItemID.IronCrateHard,
        ItemID.GoldenCrateHard,
        ItemID.CorruptFishingCrateHard,
        ItemID.CrimsonFishingCrateHard,
        ItemID.DungeonFishingCrateHard,
        ItemID.FloatingIslandFishingCrateHard,
        ItemID.HallowedFishingCrateHard,
        ItemID.JungleFishingCrateHard,
        ItemID.FrozenCrate,
        ItemID.FrozenCrateHard,
        ItemID.OasisCrate,
        ItemID.OasisCrateHard,
        ItemID.LavaCrate,
        ItemID.LavaCrateHard,
        ItemID.OceanCrate,
        ItemID.OceanCrateHard
    ];

    public static bool IsCrateItem(int itemId) => CrateItemIds.Contains(itemId);

    public static bool TryGetQuestFish(int playerIndex, out int questFish)
    {
        questFish = -1;
        if (Main.player is null || (uint)playerIndex >= (uint)Main.player.Length)
        {
            return false;
        }

        if (Main.anglerQuestFinished
            || Main.anglerQuestItemNetIDs is null
            || (uint)Main.anglerQuest >= (uint)Main.anglerQuestItemNetIDs.Length
            || !NPC.AnyNPCs(NPCID.Angler))
        {
            return false;
        }

        Player? player = Main.player[playerIndex];
        int candidate = Main.anglerQuestItemNetIDs[Main.anglerQuest];
        if (player is null || !player.active || player.HasItem(candidate))
        {
            return false;
        }

        questFish = candidate;
        return true;
    }

    public static bool RollVanillaQuestFishChance(int fishingLevel)
    {
        int threshold = Math.Max(3, 150 * 2 / Math.Max(1, fishingLevel));
        return Random.Shared.Next(150) < threshold;
    }

    public static int GetFinalFishingLevel(int playerIndex)
    {
        if (Main.player is null || (uint)playerIndex >= (uint)Main.player.Length)
        {
            return 50;
        }

        Player? player = Main.player[playerIndex];
        if (player?.active != true)
        {
            return 50;
        }

        try
        {
            return player.GetFishingConditions().FinalFishingLevel;
        }
        catch (Exception)
        {
            return 50;
        }
    }

    public static PendingLootChoice MakeQuestFishChoice(int questFish) => new(
        questFish,
        FishingConfigStore.ResolveItemDisplayName(null, questFish),
        1,
        1,
        1,
        FishingConfigStore.ResolveItemMaxStack(questFish),
        "quest",
        "Quest Fish");
}
