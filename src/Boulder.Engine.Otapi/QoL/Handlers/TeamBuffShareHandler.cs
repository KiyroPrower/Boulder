using System.Collections.Frozen;
using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class TeamBuffShareHandler
{
    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;
    private HashSet<int>? _consumablePotionBuffs;

    private static readonly HashSet<int> StationBuffIds = new()
    {
        BuffID.Clairvoyance,
        BuffID.AmmoBox,
        BuffID.Bewitched,
        BuffID.Sharpened,
        BuffID.WarTable,
        BuffID.SugarRush
    };

    public TeamBuffShareHandler(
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
        if (!config.LootAndBuffs.EnableTeamBuffShare || currentTick % 120 != 0)
        {
            return;
        }

        EnsureConsumableBuffLookup();
        if (_consumablePotionBuffs is null)
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;
        if (players.Count < 2)
        {
            return;
        }

        float maxDistPx = config.LootAndBuffs.TeamShareRadiusTiles * 16f;
        float maxDistSq = maxDistPx * maxDistPx;

        for (int a = 0; a < players.Count; a++)
        {
            IBoulderPlayer sourceBp = players[a];
            if (!TryGetTeamShareParticipant(sourceBp, out Player sourcePlayer) || sourcePlayer.team <= 0)
            {
                continue;
            }

            ShareToMatchingTeammates(players, a, sourcePlayer, maxDistSq, config);
        }
    }

    private void ShareToMatchingTeammates(
        IReadOnlyList<IBoulderPlayer> players,
        int sourceSlot,
        Player sourcePlayer,
        float maxDistSq,
        QoLSettings config)
    {
        for (int b = 0; b < players.Count; b++)
        {
            if (b == sourceSlot)
            {
                continue;
            }

            IBoulderPlayer targetBp = players[b];
            if (!TryGetTeamShareParticipant(targetBp, out Player targetPlayer) ||
                targetPlayer.team != sourcePlayer.team ||
                Vector2.DistanceSquared(sourcePlayer.Center, targetPlayer.Center) > maxDistSq)
            {
                continue;
            }

            ShareEligibleBuffs(sourcePlayer, targetBp.Index, targetPlayer, config);
        }
    }

    private bool TryGetTeamShareParticipant(IBoulderPlayer bp, out Player nativePlayer)
    {
        if (!SmartQoLHelpers.TryGetNativePlayer(bp, _engine, out nativePlayer, requireAlive: true))
        {
            return false;
        }

        PlayerQoLState? state = _getPlayerState(bp.Index);
        return state is { TeamBuffShareEnabled: true };
    }

    private void ShareEligibleBuffs(Player source, int targetIndex, Player target, QoLSettings config)
    {
        int maxBuffs = Math.Min(source.buffType.Length, Player.maxBuffs);
        for (int i = 0; i < maxBuffs; i++)
        {
            int buffId = source.buffType[i];
            if (!IsShareableBuff(buffId, config) || IsGrantedByEquippedGear(source, buffId))
            {
                continue;
            }

            SmartQoLHelpers.EnsureBuff(_engine, targetIndex, target, new BuffGrant(buffId, 240, 121));
        }
    }

    private bool IsShareableBuff(int buffId, QoLSettings config)
    {
        if (!SmartQoLHelpers.IsStandardConsumableBuffFlagValid(buffId))
        {
            return false;
        }

        if (config.LootAndBuffs.TeamShareBlacklist is { Length: > 0 } && Array.IndexOf(config.LootAndBuffs.TeamShareBlacklist, buffId) >= 0)
        {
            return false;
        }

        // Strict allowlist: only consumable potions/foods/flasks (and optionally click-station buffs).
        if (_consumablePotionBuffs is not null && _consumablePotionBuffs.Contains(buffId))
        {
            return true;
        }

        return config.LootAndBuffs.TeamShareIncludeStations && StationBuffIds.Contains(buffId);
    }

    private void EnsureConsumableBuffLookup()
    {
        if (_consumablePotionBuffs is not null || ContentSamples.ItemsByType is null || ContentSamples.ItemsByType.Count == 0)
        {
            return;
        }

        var allowed = new HashSet<int>();
        foreach (Item item in ContentSamples.ItemsByType.Values)
        {
            if (IsConsumablePotionOrFoodItem(item) && SmartQoLHelpers.IsStandardConsumableBuffFlagValid(item.buffType))
            {
                allowed.Add(item.buffType);
            }
        }

        _consumablePotionBuffs = allowed;
    }

    private static bool IsConsumablePotionOrFoodItem(Item? item)
    {
        if (item is null || !item.consumable || item.buffType <= 0 || item.buffTime <= 0)
        {
            return false;
        }

        if (item.accessory || item.headSlot >= 0 || item.bodySlot >= 0 || item.legSlot >= 0 || item.mountType >= 0)
        {
            return false;
        }

        return item.useStyle is ItemUseStyleID.DrinkLiquid
            or ItemUseStyleID.EatFood
            or ItemUseStyleID.DrinkLong
            or ItemUseStyleID.DrinkOld;
    }

    /// <summary>
    /// Excludes buffs passively granted by the source player's equipped armor sets or accessories.
    /// </summary>
    private static bool IsGrantedByEquippedGear(Player source, int buffId)
    {
        Item[]? armor = source.armor;
        if (armor is null || armor.Length < 10)
        {
            return false;
        }

        for (int i = 0; i < 10; i++)
        {
            Item? eq = armor[i];
            if (eq is not null && eq.type > 0 && eq.buffType == buffId)
            {
                return true;
            }
        }

        return IsGrantedByArmorSet(armor, buffId) || IsGrantedByAccessory(armor, buffId);
    }

    private static readonly FrozenSet<int> MiningSetBuffs = FrozenSet.ToFrozenSet([BuffID.Mining, BuffID.SugarRush]);
    private static readonly FrozenSet<int> AnglerSetBuffs = FrozenSet.ToFrozenSet([BuffID.Calm, BuffID.Fishing, BuffID.Sonar, BuffID.Crate]);
    private static readonly FrozenSet<int> MoltenSetBuffs = FrozenSet.ToFrozenSet([BuffID.ObsidianSkin, BuffID.Inferno, 172]);
    private static readonly FrozenSet<int> BeeSetBuffs = FrozenSet.ToFrozenSet([BuffID.Honey]);
    private static readonly FrozenSet<int> SpectreSetBuffs = FrozenSet.ToFrozenSet([BuffID.ManaRegeneration, BuffID.MagicPower, 178, 181]);
    private static readonly FrozenSet<int> SolarSetBuffs = FrozenSet.ToFrozenSet([BuffID.Inferno]);

    private static readonly FrozenDictionary<(int Head, int Body, int Legs), FrozenSet<int>> ArmorSetBuffLookup =
        new Dictionary<(int Head, int Body, int Legs), FrozenSet<int>>
        {
            [(88, 410, 411)] = MiningSetBuffs,
            [(4008, 410, 411)] = MiningSetBuffs,
            [(2367, 2368, 2369)] = AnglerSetBuffs,
            [(231, 232, 233)] = MoltenSetBuffs,
            [(2361, 2362, 2363)] = BeeSetBuffs,
            [(1503, 1504, 1505)] = SpectreSetBuffs,
            [(2189, 1504, 1505)] = SpectreSetBuffs,
            [(ItemID.SolarFlareHelmet, ItemID.SolarFlareBreastplate, ItemID.SolarFlareLeggings)] = SolarSetBuffs,
        }.ToFrozenDictionary();

    private static bool IsGrantedByArmorSet(Item[] armor, int buffId)
    {
        var key = (GetArmorType(armor, 0), GetArmorType(armor, 1), GetArmorType(armor, 2));
        return ArmorSetBuffLookup.TryGetValue(key, out FrozenSet<int>? buffs) && buffs.Contains(buffId);
    }

    private static int GetArmorType(Item[] armor, int slot) => armor[slot]?.type ?? 0;

    private static bool IsGrantedByAccessory(Item[] armor, int buffId)
    {
        for (int i = 3; i < 10; i++)
        {
            int accType = armor[i]?.type ?? 0;
            bool matched = accType switch
            {
                ItemID.AnkhShield => buffId is BuffID.Endurance or BuffID.Warmth,
                ItemID.WormScarf => buffId is BuffID.Ironskin or BuffID.Endurance or 215,
                ItemID.MagicQuiver or ItemID.MoltenQuiver or ItemID.StalkersQuiver =>
                    buffId is BuffID.Archery or BuffID.AmmoBox or BuffID.AmmoReservation,
                _ => false
            };

            if (matched)
            {
                return true;
            }
        }

        return false;
    }
}
