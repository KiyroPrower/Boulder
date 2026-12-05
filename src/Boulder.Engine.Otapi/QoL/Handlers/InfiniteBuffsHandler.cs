using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Sdk;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class InfiniteBuffsHandler
{
    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;
    private readonly Dictionary<int, int> _stackScratch = new(64);
    private readonly HashSet<int> _buffScratch = new();

    public InfiniteBuffsHandler(
        QoLHostContext context,
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig,
        Func<int, PlayerQoLState?> getPlayerState)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
    }

    public void Tick(long currentTick)
    {
        QoLSettings config = _getConfig();
        if (!config.LootAndBuffs.EnableInfinitePotionBuffs || currentTick % 120 != 0)
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;
        int threshold = config.LootAndBuffs.InfiniteBuffStackThreshold;

        for (int p = 0; p < players.Count; p++)
        {
            IBoulderPlayer bp = players[p];
            if (!SmartQoLHelpers.TryGetNativePlayer(bp, _engine, out Player tPlayer, requireAlive: true))
            {
                continue;
            }

            PlayerQoLState? state = _getPlayerState(bp.Index);
            if (state is null || !state.InfiniteBuffsEnabled)
            {
                continue;
            }

            CollectEligibleBuffs(tPlayer, config, threshold);
            foreach (int buffId in _buffScratch)
            {
                SmartQoLHelpers.EnsureBuff(_engine, bp.Index, tPlayer, new BuffGrant(buffId, 3600, 240));
            }
        }
    }

    private void CollectEligibleBuffs(Player tPlayer, QoLSettings config, int threshold)
    {
        _stackScratch.Clear();
        _buffScratch.Clear();

        AccumulateItems(tPlayer.inventory, config);
        if (config.LootAndBuffs.InfiniteBuffsCheckBanks)
        {
            AccumulateItems(tPlayer.bank?.item, config);
            AccumulateItems(tPlayer.bank2?.item, config);
            AccumulateItems(tPlayer.bank3?.item, config);
            AccumulateItems(tPlayer.bank4?.item, config);
        }

        foreach (var kv in _stackScratch)
        {
            if (kv.Value < threshold)
            {
                continue;
            }

            if (ContentSamples.ItemsByType.TryGetValue(kv.Key, out Item? sample) &&
                sample is not null &&
                IsEligibleInfiniteBuff(sample.buffType, config))
            {
                _buffScratch.Add(sample.buffType);
            }
        }
    }

    private void AccumulateItems(Item[]? items, QoLSettings config)
    {
        if (items is null)
        {
            return;
        }

        for (int i = 0; i < items.Length; i++)
        {
            Item? item = items[i];
            if (item is null || item.type <= 0 || item.stack <= 0 || !item.consumable || item.buffType <= 0 || item.buffTime <= 0)
            {
                continue;
            }

            if (!IsEligibleInfiniteBuff(item.buffType, config))
            {
                continue;
            }

            _stackScratch.TryGetValue(item.type, out int existing);
            _stackScratch[item.type] = existing + item.stack;
        }
    }

    private static bool IsEligibleInfiniteBuff(int buffId, QoLSettings config)
    {
        if (!SmartQoLHelpers.IsStandardConsumableBuffFlagValid(buffId))
        {
            return false;
        }

        return config.LootAndBuffs.InfiniteBuffsBlacklist is not { Length: > 0 } || Array.IndexOf(config.LootAndBuffs.InfiniteBuffsBlacklist, buffId) < 0;
    }
}
