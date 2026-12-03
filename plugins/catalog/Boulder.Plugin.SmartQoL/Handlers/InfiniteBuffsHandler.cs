using Boulder.Engine.Api;
using Boulder.Plugin.SmartQoL.Configuration;
using Boulder.Plugin.SmartQoL.Models;
using Boulder.Sdk;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.SmartQoL.Handlers;

public sealed class InfiniteBuffsHandler
{
    private readonly IPluginContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<PluginConfig> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;
    private readonly Dictionary<int, int> _stackScratch = new(64);
    private readonly HashSet<int> _buffScratch = new();

    public InfiniteBuffsHandler(
        IPluginContext context,
        IBoulderEngineAccess engine,
        Func<PluginConfig> getConfig,
        Func<int, PlayerQoLState?> getPlayerState)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
    }

    public void Tick(long currentTick)
    {
        PluginConfig config = _getConfig();
        if (!config.EnableInfinitePotionBuffs || currentTick % 120 != 0)
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;
        int threshold = config.InfiniteBuffStackThreshold;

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

    private void CollectEligibleBuffs(Player tPlayer, PluginConfig config, int threshold)
    {
        _stackScratch.Clear();
        _buffScratch.Clear();

        AccumulateItems(tPlayer.inventory, config);
        if (config.InfiniteBuffsCheckBanks)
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

    private void AccumulateItems(Item[]? items, PluginConfig config)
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

    private static bool IsEligibleInfiniteBuff(int buffId, PluginConfig config)
    {
        if (!SmartQoLHelpers.IsStandardConsumableBuffFlagValid(buffId))
        {
            return false;
        }

        return config.InfiniteBuffsBlacklist is not { Length: > 0 } || Array.IndexOf(config.InfiniteBuffsBlacklist, buffId) < 0;
    }
}
