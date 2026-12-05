using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class LootMagnetHandler
{
    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;
    private readonly long[] _ignoredItemUntilTick = new long[Main.maxItems + 1];

    public LootMagnetHandler(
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

    public void OnPlayerItemDrop(PlayerItemDropEvent evt, long currentTick)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        QoLSettings config = _getConfig();
        if (!config.LootAndBuffs.EnableLootMagnet)
        {
            return;
        }

        long graceUntil = currentTick + (config.LootAndBuffs.ThrowGraceSeconds * 60L);

        // Give the throwing player a brief grace window so Shimmering or trading items never yanks them back
        if (evt.Player.IsConnected && evt.Player.Index >= 0 && evt.Player.Index < Main.maxPlayers)
        {
            PlayerQoLState? state = _getPlayerState(evt.Player.Index);
            if (state is not null)
            {
                state.IgnoreMagnetUntilTick = graceUntil;
            }
        }

        if (evt.WorldItemIndex >= 0 && evt.WorldItemIndex < _ignoredItemUntilTick.Length)
        {
            _ignoredItemUntilTick[evt.WorldItemIndex] = graceUntil;
        }
    }

    public void Tick(long currentTick)
    {
        QoLSettings config = _getConfig();
        if (!config.LootAndBuffs.EnableLootMagnet || currentTick % config.LootAndBuffs.MagnetUpdateIntervalTicks != 0)
        {
            return;
        }

        WorldItem[] items = _engine.Items;
        IReadOnlyList<IBoulderPlayer> onlinePlayers = _context.Server.OnlinePlayers;
        if (items is null || onlinePlayers.Count == 0)
        {
            return;
        }

        float maxDistPx = config.LootAndBuffs.MagnetRadiusTiles * 16f;
        float maxDistSq = maxDistPx * maxDistPx;
        float pullSpeed = config.LootAndBuffs.MagnetPullSpeed;
        int maxItems = Math.Min(items.Length, Main.maxItems);

        for (int i = 0; i < maxItems; i++)
        {
            WorldItem? item = items[i];
            if (!IsPullableItem(item, i, currentTick))
            {
                continue;
            }

            bool isCoinOrPickup = IsCoinOrRecoveryPickup(item!.type);
            Player? targetPlayer = FindNearestTargetPlayer(item, isCoinOrPickup, onlinePlayers, currentTick, maxDistSq);
            if (targetPlayer is null)
            {
                continue;
            }

            PullItemTowardPlayer(item, i, targetPlayer, pullSpeed);
        }
    }

    public void Clear() => Array.Clear(_ignoredItemUntilTick);

    private bool IsPullableItem(WorldItem? item, int index, long currentTick)
    {
        if (item is not { active: true } || item.type <= 0 || item.stack <= 0)
        {
            return false;
        }

        return !item.beingGrabbed &&
               !item.shimmered &&
               item.timeSinceItemSpawned >= 20 &&
               _ignoredItemUntilTick[index] <= currentTick;
    }

    private Player? FindNearestTargetPlayer(
        WorldItem item,
        bool isCoinOrPickup,
        IReadOnlyList<IBoulderPlayer> onlinePlayers,
        long currentTick,
        float maxDistSq)
    {
        Player? targetPlayer = null;
        float bestDistSq = maxDistSq;

        for (int p = 0; p < onlinePlayers.Count; p++)
        {
            IBoulderPlayer bp = onlinePlayers[p];
            if (!SmartQoLHelpers.TryGetNativePlayer(bp, _engine, out Player tPlayer, requireAlive: true))
            {
                continue;
            }

            PlayerQoLState? state = _getPlayerState(bp.Index);
            if (state is null || state.MagnetMode == MagnetMode.Off || state.IgnoreMagnetUntilTick > currentTick)
            {
                continue;
            }

            if (state.MagnetMode == MagnetMode.CoinsOnly && !isCoinOrPickup)
            {
                continue;
            }

            float distSq = Vector2.DistanceSquared(item.Center, tPlayer.Center);
            if (distSq < bestDistSq && distSq > 400f)
            {
                bestDistSq = distSq;
                targetPlayer = tPlayer;
            }
        }

        return targetPlayer;
    }

    private void PullItemTowardPlayer(WorldItem item, int itemIndex, Player targetPlayer, float pullSpeed)
    {
        Vector2 direction = targetPlayer.Center - item.Center;
        float dist = direction.Length();
        if (dist <= 1f)
        {
            return;
        }

        Vector2 velocity = (direction / dist) * pullSpeed;
        item.velocity = velocity;
        item.position += velocity * 0.5f;
        _engine.SendNetMessage((int)PacketId.ItemDrop, -1, -1, null, itemIndex);
    }

    private static bool IsCoinOrRecoveryPickup(int itemType)
    {
        return itemType is
            ItemID.CopperCoin or
            ItemID.SilverCoin or
            ItemID.GoldCoin or
            ItemID.PlatinumCoin or
            ItemID.Heart or
            ItemID.CandyApple or
            ItemID.CandyCane or
            ItemID.Star or
            ItemID.SoulCake or
            ItemID.SugarPlum;
    }
}
