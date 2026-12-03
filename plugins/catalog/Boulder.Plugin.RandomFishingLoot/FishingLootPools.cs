using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.RandomFishingLoot;

internal sealed record PendingLootChoice(
    int ItemId,
    string DisplayName,
    int Weight,
    int MinStack,
    int MaxStack,
    int ItemMaxStack,
    string StageId,
    string StageName);

internal sealed record PendingNpcChoice(
    int NpcId,
    string DisplayName);

internal sealed class PendingNetworkCatch(PendingLootChoice choice, int stack)
{
    private int _bonusGranted;

    public PendingLootChoice Choice { get; } = choice;
    public int Stack { get; } = stack;

    public bool TryMarkBonusGranted() => Interlocked.Exchange(ref _bonusGranted, 1) == 0;
}

internal sealed class LootPool
{
    public static readonly LootPool Empty = new(Array.Empty<PendingLootChoice>(), 0);

    private readonly PendingLootChoice[] _items;
    private readonly int _totalWeight;

    private LootPool(PendingLootChoice[] items, int totalWeight)
    {
        _items = items;
        _totalWeight = totalWeight;
    }

    public int Count => _items.Length;

    public PendingLootChoice? Next()
    {
        if (_items.Length == 0 || _totalWeight <= 0)
        {
            return null;
        }

        int roll = Random.Shared.Next(_totalWeight);
        int sum = 0;
        foreach (PendingLootChoice item in _items)
        {
            sum += item.Weight;
            if (roll < sum)
            {
                return item;
            }
        }

        return _items[^1];
    }

    public static LootPool Create(IEnumerable<PendingLootChoice> items)
    {
        PendingLootChoice[] values = items.ToArray();
        if (values.Length == 0)
        {
            return Empty;
        }

        int totalWeight = 0;
        foreach (PendingLootChoice item in values)
        {
            totalWeight += Math.Max(1, item.Weight);
        }

        return new LootPool(values, totalWeight);
    }
}

internal sealed class NpcPool
{
    public static readonly NpcPool Empty = new(Array.Empty<PendingNpcChoice>());

    private readonly PendingNpcChoice[] _items;

    private NpcPool(PendingNpcChoice[] items)
    {
        _items = items;
    }

    public int Count => _items.Length;

    public PendingNpcChoice? Next()
    {
        if (_items.Length == 0)
        {
            return null;
        }

        return _items[Random.Shared.Next(_items.Length)];
    }

    public static NpcPool Create(IEnumerable<PendingNpcChoice> items)
    {
        PendingNpcChoice[] values = items.ToArray();
        return values.Length == 0 ? Empty : new NpcPool(values);
    }
}

internal static class NpcPoolBuilder
{
    public static NpcPool Build(RandomNpcConfig config, bool engineReady)
    {
        if (!engineReady)
        {
            return NpcPool.Empty;
        }

        HashSet<int> blocked = new(config.BlockedNpcIds.Where(id => id > 0));
        List<PendingNpcChoice> choices = new();

        for (int npcId = 1; npcId < NPCID.Count; npcId++)
        {
            if (blocked.Contains(npcId))
            {
                continue;
            }

            if (TryCreateNpcChoice(npcId, config, out PendingNpcChoice? choice) && choice is not null)
            {
                choices.Add(choice);
            }
        }

        return NpcPool.Create(choices);
    }

    private static bool TryCreateNpcChoice(int npcId, RandomNpcConfig config, out PendingNpcChoice? choice)
    {
        choice = null;

        NPC npc = new();
        try
        {
            npc.SetDefaults(npcId);
        }
        catch
        {
            return false;
        }

        if (npc.type <= 0 || npc.lifeMax <= 0)
        {
            return false;
        }

        if ((!config.IncludeTownNPCs && npc.townNPC)
            || (!config.IncludeFriendlyNPCs && npc.friendly)
            || (!config.IncludeBosses && npc.boss)
            || IsNpcObviouslyInvalid(npc))
        {
            return false;
        }

        choice = new PendingNpcChoice(npcId, ResolveNpcDisplayName(npcId));
        return true;
    }

    private static bool IsNpcObviouslyInvalid(NPC npc)
    {
        if (npc.type <= 0)
        {
            return true;
        }

        if (npc.damage <= 0 && !npc.friendly && !npc.boss && npc.lifeMax <= 5)
        {
            return true;
        }

        return npc.type is NPCID.TargetDummy or NPCID.BunnyXmas or NPCID.PresentMimic;
    }

    internal static string ResolveNpcDisplayName(int npcId)
    {
        if (TryGetLocalizedNpcName(npcId, out string localized))
        {
            return localized;
        }

        return NPCID.Search.TryGetName(npcId, out string? searchName) && !string.IsNullOrWhiteSpace(searchName)
            ? searchName
            : $"NPC #{npcId}";
    }

    private static bool TryGetLocalizedNpcName(int npcId, out string name)
    {
        try
        {
            string value = Lang.GetNPCNameValue(npcId);
            if (!string.IsNullOrWhiteSpace(value))
            {
                name = value;
                return true;
            }
        }
        catch (Exception)
        {
            name = string.Empty;
            return false;
        }

        name = string.Empty;
        return false;
    }
}
