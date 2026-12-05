using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class KeepBuffsHandler
{
    private const int RestoreDelayTicksAfterSpawn = 20;

    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;
    private Dictionary<int, int>? _defaultBuffDurations;

    public KeepBuffsHandler(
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

    public void OnPlayerBuffApply(PlayerBuffApplyEvent evt, long currentTick)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        QoLSettings config = _getConfig();
        if (!config.LootAndBuffs.EnableKeepBuffsOnDeath || !SmartQoLHelpers.TryGetNativePlayer(evt.Player, _engine, out _, requireAlive: true))
        {
            return;
        }

        PlayerQoLState? state = _getPlayerState(evt.Player.Index);
        if (state is null || state.IsAwaitingBuffRestore || !IsRestorableBuff(evt.BuffType, config))
        {
            return;
        }

        int duration = evt.DurationTicks > 0 ? evt.DurationTicks : GetDefaultDurationTicks(evt.BuffType, config);
        long proposedExpiry = currentTick + duration;
        if (!state.TrackedBuffExpiresAtTick.TryGetValue(evt.BuffType, out long existing) ||
            existing <= currentTick ||
            (evt.DurationTicks > 0 && proposedExpiry > existing))
        {
            state.TrackedBuffExpiresAtTick[evt.BuffType] = proposedExpiry;
        }
    }

    public void OnPlayerBuffRemove(PlayerBuffRemoveEvent evt)
    {
        if (evt.IsCancelled || !evt.Player.IsConnected)
        {
            return;
        }

        PlayerQoLState? state = _getPlayerState(evt.Player.Index);
        if (state is null || state.IsAwaitingBuffRestore)
        {
            return;
        }

        state.TrackedBuffExpiresAtTick.Remove(evt.BuffType);
    }

    public void OnPlayerDeath(PlayerDeathEvent evt, long currentTick)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        QoLSettings config = _getConfig();
        if (!config.LootAndBuffs.EnableKeepBuffsOnDeath || !SmartQoLHelpers.TryGetNativePlayer(evt.Player, _engine, out Player tPlayer))
        {
            return;
        }

        PlayerQoLState? state = _getPlayerState(evt.Player.Index);
        if (state is null || !state.KeepBuffsOnDeath)
        {
            return;
        }

        // Capture any eligible buffs currently on TPlayer that hadn't been synced into tracking yet
        SyncTrackedBuffsFromPlayer(tPlayer, state, config, currentTick, removeMissing: false);
        SaveRestorableBuffsForRespawn(state, config, currentTick);
    }

    public void OnPlayerRespawn(PlayerRespawnEvent evt, long currentTick)
    {
        QoLSettings config = _getConfig();
        if (!config.LootAndBuffs.EnableKeepBuffsOnDeath || !evt.Player.IsConnected)
        {
            return;
        }

        PlayerQoLState? state = _getPlayerState(evt.Player.Index);
        if (state is null || !state.IsAwaitingBuffRestore || state.SavedDeathBuffs.Count == 0)
        {
            return;
        }

        state.RestoreBuffsAtTick = currentTick + RestoreDelayTicksAfterSpawn;
    }

    public void Tick(long currentTick)
    {
        QoLSettings config = _getConfig();
        if (!config.LootAndBuffs.EnableKeepBuffsOnDeath)
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;
        bool runPeriodicSync = currentTick % 30 == 0;

        for (int i = 0; i < players.Count; i++)
        {
            IBoulderPlayer bp = players[i];
            if (!SmartQoLHelpers.TryGetNativePlayer(bp, _engine, out Player tPlayer))
            {
                continue;
            }

            PlayerQoLState? state = _getPlayerState(bp.Index);
            if (state is null)
            {
                continue;
            }

            ProcessPlayerTick(bp, tPlayer, state, config, currentTick, runPeriodicSync);
        }
    }

    private void ProcessPlayerTick(
        IBoulderPlayer bp,
        Player tPlayer,
        PlayerQoLState state,
        QoLSettings config,
        long currentTick,
        bool runPeriodicSync)
    {
        if (state.IsAwaitingBuffRestore)
        {
            if (tPlayer.dead)
            {
                return;
            }

            // Fallback schedule in case another plugin intercepted respawn
            if (state.RestoreBuffsAtTick == 0)
            {
                state.RestoreBuffsAtTick = currentTick + RestoreDelayTicksAfterSpawn;
                return;
            }

            if (currentTick >= state.RestoreBuffsAtTick)
            {
                RestoreSavedBuffs(bp.Index, tPlayer, state, config, currentTick);
            }

            return;
        }

        if (runPeriodicSync && !tPlayer.dead)
        {
            SyncTrackedBuffsFromPlayer(tPlayer, state, config, currentTick);
        }
    }

    private void SaveRestorableBuffsForRespawn(PlayerQoLState state, QoLSettings config, long currentTick)
    {
        state.SavedDeathBuffs.Clear();
        int minTicks = config.LootAndBuffs.KeepBuffsMinRestoredSeconds * 60;

        foreach (var kv in state.TrackedBuffExpiresAtTick)
        {
            int buffId = kv.Key;
            if (!IsRestorableBuff(buffId, config))
            {
                continue;
            }

            long remainingLong = config.LootAndBuffs.KeepBuffsFullDuration
                ? GetDefaultDurationTicks(buffId, config)
                : kv.Value - currentTick;

            if (remainingLong <= 0)
            {
                continue;
            }

            int restoredTicks = (int)Math.Clamp(remainingLong, minTicks, int.MaxValue - 60);
            state.SavedDeathBuffs[buffId] = restoredTicks;
        }

        if (state.SavedDeathBuffs.Count > 0)
        {
            state.IsAwaitingBuffRestore = true;
            state.RestoreBuffsAtTick = 0;
        }
    }

    private void RestoreSavedBuffs(int playerIndex, Player tPlayer, PlayerQoLState state, QoLSettings config, long currentTick)
    {
        int restoredCount = 0;
        state.TrackedBuffExpiresAtTick.Clear();

        foreach (var kv in state.SavedDeathBuffs)
        {
            int buffId = kv.Key;
            int durationTicks = kv.Value;

            if (!IsRestorableBuff(buffId, config) || durationTicks <= 0)
            {
                continue;
            }

            SmartQoLHelpers.EnsureBuff(_engine, playerIndex, tPlayer, new BuffGrant(buffId, durationTicks));
            state.TrackedBuffExpiresAtTick[buffId] = currentTick + durationTicks;
            restoredCount++;
        }

        state.SavedDeathBuffs.Clear();
        state.IsAwaitingBuffRestore = false;
        state.RestoreBuffsAtTick = 0;

        if (restoredCount > 0)
        {
            SmartQoLHelpers.SendCombatText(
                _engine,
                playerIndex,
                $"Buffs Restored ({restoredCount})",
                new Color(120, 255, 165),
                tPlayer.Center.X,
                tPlayer.Center.Y - 28f);
        }
    }

    private void SyncTrackedBuffsFromPlayer(Player tPlayer, PlayerQoLState state, QoLSettings config, long currentTick, bool removeMissing = true)
    {
        HashSet<int>? activeNow = removeMissing && state.TrackedBuffExpiresAtTick.Count > 0 ? new HashSet<int>() : null;

        int maxBuffs = Math.Min(tPlayer.buffType.Length, Player.maxBuffs);
        for (int i = 0; i < maxBuffs; i++)
        {
            int buffId = tPlayer.buffType[i];
            if (buffId <= 0 || !IsRestorableBuff(buffId, config))
            {
                continue;
            }

            activeNow?.Add(buffId);

            if (!state.TrackedBuffExpiresAtTick.TryGetValue(buffId, out long expiresAt) || expiresAt <= currentTick)
            {
                state.TrackedBuffExpiresAtTick[buffId] = currentTick + GetDefaultDurationTicks(buffId, config);
            }
        }

        if (removeMissing && state.TrackedBuffExpiresAtTick.Count > 0)
        {
            PruneExpiredOrMissingBuffs(state, activeNow, currentTick);
        }
    }

    private static void PruneExpiredOrMissingBuffs(PlayerQoLState state, HashSet<int>? activeNow, long currentTick)
    {
        List<int>? toRemove = null;
        foreach (var kv in state.TrackedBuffExpiresAtTick)
        {
            if (kv.Value <= currentTick || (activeNow is not null && !activeNow.Contains(kv.Key)))
            {
                toRemove ??= new List<int>();
                toRemove.Add(kv.Key);
            }
        }

        if (toRemove is not null)
        {
            foreach (int id in toRemove)
            {
                state.TrackedBuffExpiresAtTick.Remove(id);
            }
        }
    }

    private int GetDefaultDurationTicks(int buffId, QoLSettings config)
    {
        EnsureBuffDurationLookup();

        if (_defaultBuffDurations is not null && _defaultBuffDurations.TryGetValue(buffId, out int duration) && duration > 0)
        {
            return duration;
        }

        return config.LootAndBuffs.KeepBuffsFallbackMinutes * 60 * 60;
    }

    private void EnsureBuffDurationLookup()
    {
        if (_defaultBuffDurations is not null || ContentSamples.ItemsByType is null || ContentSamples.ItemsByType.Count == 0)
        {
            return;
        }

        var map = new Dictionary<int, int>(128);
        foreach (Item item in ContentSamples.ItemsByType.Values)
        {
            if (item is null || item.buffType <= 0 || item.buffTime <= 0)
            {
                continue;
            }

            if (!map.TryGetValue(item.buffType, out int existing) || item.buffTime > existing)
            {
                map[item.buffType] = item.buffTime;
            }
        }

        // Standard click-station buff durations (not attached to consumable items)
        map.TryAdd(BuffID.Clairvoyance, 10 * 60 * 60);
        map.TryAdd(BuffID.AmmoBox, 10 * 60 * 60);
        map.TryAdd(BuffID.Bewitched, 10 * 60 * 60);
        map.TryAdd(BuffID.Sharpened, 10 * 60 * 60);
        map.TryAdd(BuffID.WarTable, 10 * 60 * 60);
        map.TryAdd(BuffID.SugarRush, 2 * 60 * 60);

        _defaultBuffDurations = map;
    }

    private static bool IsRestorableBuff(int buffId, QoLSettings config)
    {
        if (!SmartQoLHelpers.IsStandardConsumableBuffFlagValid(buffId))
        {
            return false;
        }

        return config.LootAndBuffs.KeepBuffsBlacklist is not { Length: > 0 } || Array.IndexOf(config.LootAndBuffs.KeepBuffsBlacklist, buffId) < 0;
    }
}
