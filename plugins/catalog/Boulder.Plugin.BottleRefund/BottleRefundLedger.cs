using System.Text;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.BottleRefund;

internal readonly record struct SettlementResult(int TotalDrinks, int ToGive, string Detail);

internal sealed class BottleRefundLedger
{
    private const double MatchTimeToleranceSeconds = 0.5;
    private const double IdleQuietSeconds = 1.0;

    // Network slots: 0..TrashItem-1 are main inventory/coins/ammo; TrashItem is trash; >=Bank1_0 are banks.
    private static readonly int SlotRange = PlayerItemSlotID.TrashItem > 0 ? PlayerItemSlotID.TrashItem : 58;

    private readonly Lock _lock = new();
    private readonly Dictionary<int, PlayerLedger> _ledgers = new();
    private readonly Dictionary<int, SlotState> _mirrors = new();
    private readonly Dictionary<long, (short Type, short Stack)> _chestMirror = new();
    private readonly HashSet<int> _potionSet = new();

    private sealed class SlotState
    {
        public readonly short[] Type = new short[SlotRange];
        public readonly short[] Stack = new short[SlotRange];
    }

    internal struct Entry
    {
        public double Time;
        public int Type;
        public int Amount;
        public bool Used;
    }

    internal sealed class PlayerLedger
    {
        public readonly List<Entry> Decreases = [];
        public readonly List<Entry> Increases = [];
        public readonly List<Entry> ChestIncreases = [];
        public readonly List<Entry> DropIncreases = [];
        public double FirstTime = double.MaxValue;
        public double LastTime;
        public int Total;
    }

    internal int PotionCount
    {
        get
        {
            lock (_lock)
            {
                return _potionSet.Count;
            }
        }
    }

    internal int RebuildPotionSet(BottleRefundConfig cfg)
    {
        lock (_lock)
        {
            return RebuildPotionSetUnsafe(cfg);
        }
    }

    internal bool TryEnsurePotionSet(BottleRefundConfig cfg, out int count)
    {
        lock (_lock)
        {
            if (_potionSet.Count > 0)
            {
                count = _potionSet.Count;
                return false;
            }

            count = RebuildPotionSetUnsafe(cfg);
            return count > 0;
        }
    }

    internal void RecordSlotChange(int playerIndex, int slot, short itemType, short stack, double now)
    {
        if (slot < 0 || slot >= SlotRange)
        {
            return;
        }

        lock (_lock)
        {
            SlotState state = GetOrCreateUnsafe(_mirrors, playerIndex);
            int oldType = state.Type[slot];
            int oldStack = state.Stack[slot];
            state.Type[slot] = itemType;
            state.Stack[slot] = stack;

            if (oldType == itemType)
            {
                int delta = stack - oldStack;
                if (delta == 0 || !_potionSet.Contains(itemType))
                {
                    return;
                }

                PlayerLedger ledger = GetOrCreateUnsafe(_ledgers, playerIndex);
                AddEntry(ledger, delta < 0 ? ledger.Decreases : ledger.Increases, now, itemType, Math.Abs(delta));
                return;
            }

            bool trackOld = oldType > 0 && oldStack > 0 && _potionSet.Contains(oldType);
            bool trackNew = itemType > 0 && stack > 0 && _potionSet.Contains(itemType);
            if (!trackOld && !trackNew)
            {
                return;
            }

            PlayerLedger swapLedger = GetOrCreateUnsafe(_ledgers, playerIndex);
            if (trackOld)
            {
                AddEntry(swapLedger, swapLedger.Decreases, now, oldType, oldStack);
            }

            if (trackNew)
            {
                AddEntry(swapLedger, swapLedger.Increases, now, itemType, stack);
            }
        }
    }

    internal void RecordDrop(int playerIndex, int itemType, int stack, double now)
    {
        if (itemType <= 0 || stack <= 0)
        {
            return;
        }

        lock (_lock)
        {
            if (!_potionSet.Contains(itemType))
            {
                return;
            }

            PlayerLedger ledger = GetOrCreateUnsafe(_ledgers, playerIndex);
            AddEntry(ledger, ledger.DropIncreases, now, itemType, stack);
        }
    }

    internal void RecordChestChange(int playerIndex, long chestSlotKey, short itemType, short stack, double now)
    {
        lock (_lock)
        {
            _chestMirror.TryGetValue(chestSlotKey, out (short Type, short Stack) old);
            _chestMirror[chestSlotKey] = (itemType, stack);

            int depositAmount = old.Type == itemType
                ? stack - old.Stack
                : (itemType > 0 && stack > 0 ? stack : 0);

            if (depositAmount > 0 && _potionSet.Contains(itemType))
            {
                PlayerLedger ledger = GetOrCreateUnsafe(_ledgers, playerIndex);
                AddEntry(ledger, ledger.ChestIncreases, now, itemType, depositAmount);
            }
        }
    }

    internal void RemovePlayer(int playerIndex)
    {
        if (playerIndex < 0)
        {
            return;
        }

        lock (_lock)
        {
            bool removedLedger = _ledgers.Remove(playerIndex);
            bool removedMirror = _mirrors.Remove(playerIndex);
            _ = removedLedger || removedMirror;
        }
    }

    internal void ClearAll()
    {
        lock (_lock)
        {
            _ledgers.Clear();
            _mirrors.Clear();
            _chestMirror.Clear();
            _potionSet.Clear();
        }
    }

    internal List<(int PlayerIndex, PlayerLedger Ledger)>? DrainReadyLedgers(
        double now,
        BottleRefundConfig cfg,
        out int droppedCount)
    {
        droppedCount = 0;

        lock (_lock)
        {
            if (_ledgers.Count == 0)
            {
                return null;
            }

            (List<int>? dropped, List<int>? readyIds) = PartitionLedgersUnsafe(now, cfg);
            droppedCount = DropOverflowLedgersUnsafe(dropped);
            return ExtractReadyLedgersUnsafe(readyIds);
        }
    }

    private (List<int>? Dropped, List<int>? ReadyIds) PartitionLedgersUnsafe(double now, BottleRefundConfig cfg)
    {
        List<int>? dropped = null;
        List<int>? readyIds = null;

        foreach (KeyValuePair<int, PlayerLedger> entry in _ledgers)
        {
            PlayerLedger ledger = entry.Value;
            if (ledger.Total == 0)
            {
                continue;
            }

            if (ledger.Total > cfg.LedgerLimit)
            {
                (dropped ??= []).Add(entry.Key);
            }
            else if (IsReadyToSettle(ledger, now, cfg.SettlementDelaySeconds))
            {
                (readyIds ??= []).Add(entry.Key);
            }
        }

        return (dropped, readyIds);
    }

    private static bool IsReadyToSettle(PlayerLedger ledger, double now, double delaySeconds) =>
        now - ledger.FirstTime >= delaySeconds && now - ledger.LastTime >= IdleQuietSeconds;

    private int DropOverflowLedgersUnsafe(List<int>? dropped)
    {
        if (dropped is null)
        {
            return 0;
        }

        foreach (int idx in dropped)
        {
            _ledgers.Remove(idx);
        }

        return dropped.Count;
    }

    private List<(int PlayerIndex, PlayerLedger Ledger)>? ExtractReadyLedgersUnsafe(List<int>? readyIds)
    {
        if (readyIds is null)
        {
            return null;
        }

        var ready = new List<(int PlayerIndex, PlayerLedger Ledger)>(readyIds.Count);
        foreach (int idx in readyIds)
        {
            if (_ledgers.Remove(idx, out PlayerLedger? ledger))
            {
                ready.Add((idx, ledger));
            }
        }

        return ready;
    }

    internal static SettlementResult SettleLedger(
        PlayerLedger ledger,
        BottleRefundConfig cfg,
        Func<double> nextDouble)
    {
        Dictionary<int, List<Entry>> decByType = GroupByType(ledger.Decreases);
        if (decByType.Count == 0)
        {
            return default;
        }

        Dictionary<int, List<Entry>> incByType = GroupByType(ledger.Increases);
        Dictionary<int, List<Entry>> chestByType = GroupByType(ledger.ChestIncreases);
        Dictionary<int, List<Entry>> dropByType = GroupByType(ledger.DropIncreases);

        int totalDrinks = 0;
        int toGive = 0;
        StringBuilder? detail = cfg.VerboseLog ? new StringBuilder() : null;

        foreach (KeyValuePair<int, List<Entry>> kv in decByType)
        {
            int itemType = kv.Key;
            incByType.TryGetValue(itemType, out List<Entry>? incs);
            chestByType.TryGetValue(itemType, out List<Entry>? chest);
            dropByType.TryGetValue(itemType, out List<Entry>? drops);

            (int drinks, int moved, int chested, int dropped, int batch) =
                ClassifyDecreases(kv.Value, incs, chest, drops);

            if (drinks > 0)
            {
                totalDrinks += drinks;
                toGive += RollRefundCount(drinks, cfg, nextDouble);
            }

            if (detail is not null)
            {
                detail.Append(
                    $"\n  [Item {itemType}] drunk x{drinks}, moved x{moved}, chested x{chested}, dropped x{dropped}, batch-ignored x{batch}");
            }
        }

        return new SettlementResult(totalDrinks, toGive, detail?.ToString() ?? string.Empty);
    }

    private static (int Drinks, int Moved, int Chested, int Dropped, int Batch) ClassifyDecreases(
        List<Entry> decreases,
        List<Entry>? incs,
        List<Entry>? chest,
        List<Entry>? drops)
    {
        int drinks = 0;
        int moved = 0;
        int chested = 0;
        int dropped = 0;
        int batch = 0;

        foreach (Entry dec in decreases)
        {
            if (incs is not null && TryMatchExact(incs, dec))
            {
                moved += dec.Amount;
                continue;
            }

            if (chest is not null && TryConsumeFromPool(chest, dec))
            {
                chested += dec.Amount;
                continue;
            }

            if (drops is not null && TryConsumeFromPool(drops, dec))
            {
                dropped += dec.Amount;
                continue;
            }

            if (dec.Amount == 1)
            {
                drinks++;
            }
            else
            {
                batch += dec.Amount;
            }
        }

        return (drinks, moved, chested, dropped, batch);
    }

    private static int RollRefundCount(int drinks, BottleRefundConfig cfg, Func<double> nextDouble)
    {
        int refundPerDrink = Math.Max(0, cfg.RefundCountPerDrink);
        if (refundPerDrink == 0 || cfg.RefundChance <= 0.0)
        {
            return 0;
        }

        int total = 0;
        for (int i = 0; i < drinks; i++)
        {
            if (nextDouble() < cfg.RefundChance)
            {
                total += refundPerDrink;
            }
        }

        return total;
    }

    private int RebuildPotionSetUnsafe(BottleRefundConfig cfg)
    {
        _potionSet.Clear();
        Dictionary<int, Item>? itemsByType = ContentSamples.ItemsByType;
        if (itemsByType is null || itemsByType.Count == 0)
        {
            return 0;
        }

        bool[] isFood = ItemID.Sets.IsFood;
        foreach (KeyValuePair<int, Item> kv in itemsByType)
        {
            int id = kv.Key;
            Item? item = kv.Value;
            if (id <= 0 || item is null || item.stack <= 0)
            {
                continue;
            }

            bool isBuffPotion = item.buffType > 0
                && item.consumable
                && id < isFood.Length
                && !isFood[id];
            if (item.potion || isBuffPotion)
            {
                _potionSet.Add(id);
            }
        }

        foreach (int id in cfg.Blacklist)
        {
            _potionSet.Remove(id);
        }

        return _potionSet.Count;
    }

    private static T GetOrCreateUnsafe<T>(Dictionary<int, T> map, int playerIndex) where T : new()
    {
        if (!map.TryGetValue(playerIndex, out T? value))
        {
            value = new T();
            map[playerIndex] = value;
        }

        return value;
    }

    private static void AddEntry(PlayerLedger ledger, List<Entry> list, double time, int type, int amount)
    {
        list.Add(new Entry { Time = time, Type = type, Amount = amount });
        if (time < ledger.FirstTime)
        {
            ledger.FirstTime = time;
        }

        ledger.LastTime = time;
        ledger.Total++;
    }

    private static Dictionary<int, List<Entry>> GroupByType(List<Entry> list)
    {
        var map = new Dictionary<int, List<Entry>>();
        foreach (Entry entry in list)
        {
            if (!map.TryGetValue(entry.Type, out List<Entry>? bucket))
            {
                bucket = [];
                map[entry.Type] = bucket;
            }

            bucket.Add(entry);
        }

        foreach (List<Entry> bucket in map.Values)
        {
            bucket.Sort((a, b) => a.Time.CompareTo(b.Time));
        }

        return map;
    }

    private static bool TryMatchExact(List<Entry> incs, Entry dec)
    {
        for (int i = 0; i < incs.Count; i++)
        {
            Entry candidate = incs[i];
            if (!candidate.Used && candidate.Amount == dec.Amount && candidate.Time >= dec.Time - MatchTimeToleranceSeconds)
            {
                candidate.Used = true;
                incs[i] = candidate;
                return true;
            }
        }

        return false;
    }

    private static bool TryConsumeFromPool(List<Entry> pool, Entry dec)
    {
        for (int i = 0; i < pool.Count; i++)
        {
            Entry candidate = pool[i];
            if (candidate.Used || candidate.Time < dec.Time - MatchTimeToleranceSeconds || candidate.Amount < dec.Amount)
            {
                continue;
            }

            candidate.Amount -= dec.Amount;
            candidate.Used = candidate.Amount == 0;
            pool[i] = candidate;
            return true;
        }

        return false;
    }
}
