using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class BossEventHandler
{
    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Dictionary<int, (int NpcType, int SummonerIndex, string SummonerName, int ItemId)> _trackedSummons = new();

    private static readonly Dictionary<int, int> BossToSummonItem = new()
    {
        { NPCID.KingSlime, ItemID.SlimeCrown },
        { NPCID.EyeofCthulhu, ItemID.SuspiciousLookingEye },
        { NPCID.EaterofWorldsHead, ItemID.WormFood },
        { NPCID.BrainofCthulhu, ItemID.BloodySpine },
        { NPCID.QueenBee, ItemID.Abeemination },
        { NPCID.Deerclops, ItemID.DeerThing },
        { NPCID.QueenSlimeBoss, ItemID.QueenSlimeCrystal },
        { NPCID.Retinazer, ItemID.MechanicalEye },
        { NPCID.TheDestroyer, ItemID.MechanicalWorm },
        { NPCID.SkeletronPrime, ItemID.MechanicalSkull },
        { NPCID.Golem, ItemID.LihzahrdPowerCell },
        { NPCID.DukeFishron, ItemID.TruffleWorm },
        { NPCID.MoonLordCore, ItemID.CelestialSigil }
    };

    public BossEventHandler(
        QoLHostContext context,
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
    }

    public void OnNpcSpawn(NpcSpawnEvent evt)
    {
        QoLSettings config = _getConfig();
        if (!config.Combat.EnableBossSummonRefund || evt.NpcIndex < 0 || evt.NpcIndex >= Main.maxNPCs)
        {
            return;
        }

        NPC[] npcs = _engine.Npcs;
        if (npcs is null || evt.NpcIndex >= npcs.Length)
        {
            return;
        }

        NPC? npc = npcs[evt.NpcIndex];
        if (npc is not { active: true } || !BossToSummonItem.TryGetValue(npc.type, out int summonItemId))
        {
            return;
        }

        // Only record a refundable summon if an online player is actually holding/using the matching summon item
        IBoulderPlayer? summoner = FindSummoningPlayer(summonItemId);
        if (summoner is null)
        {
            return;
        }

        _trackedSummons[evt.NpcIndex] = (npc.type, summoner.Index, summoner.Name, summonItemId);
    }

    public void OnNpcDeath(NpcDeathEvent evt)
    {
        // Boss was defeated legitimately — remove without refunding
        _trackedSummons.Remove(evt.NpcIndex);
    }

    public void Tick(long currentTick)
    {
        if (currentTick % 60 != 0 || _trackedSummons.Count == 0)
        {
            return;
        }

        QoLSettings config = _getConfig();
        NPC[] npcs = _engine.Npcs;
        List<int>? escaped = null;

        foreach (var kv in _trackedSummons)
        {
            int idx = kv.Key;
            var info = kv.Value;

            bool stillAlive = npcs is not null && idx >= 0 && idx < npcs.Length && idx < Main.maxNPCs &&
                              npcs[idx] is { active: true } npc &&
                              npc.type == info.NpcType &&
                              npc.life > 0;

            if (stillAlive)
            {
                continue;
            }

            // For The Twins, skip refund if Spazmatism is still alive
            if (info.NpcType == NPCID.Retinazer && NPC.AnyNPCs(NPCID.Spazmatism))
            {
                continue;
            }

            escaped ??= new List<int>();
            escaped.Add(idx);

            if (config.Combat.EnableBossSummonRefund)
            {
                RefundSummon(info.SummonerIndex, info.SummonerName, info.ItemId);
            }
        }

        if (escaped is not null)
        {
            foreach (int idx in escaped)
            {
                _trackedSummons.Remove(idx);
            }
        }
    }

    public void CancelActiveEvents(ICommandSender caller)
    {
        if (!_getConfig().Combat.EnableCancelEventCommand)
        {
            caller.SendInfo("[SmartQoL] /qol cancelevent is disabled in configuration.");
            return;
        }

        List<string> cancelled = StopAllActiveEvents();
        if (cancelled.Count == 0)
        {
            caller.SendInfo("[SmartQoL] No active world events or invasions to cancel.");
            return;
        }

        _engine.SendNetMessage((int)PacketId.WorldInfo);
        _context.Server.Broadcast(
            $"[SmartQoL] {caller.Name} cancelled active event(s): {string.Join(", ", cancelled)}.",
            new RgbaColor(145, 225, 255));
    }

    public void Clear() => _trackedSummons.Clear();

    private static List<string> StopAllActiveEvents()
    {
        var cancelled = new List<string>();

        if (Main.invasionType != 0 && Main.invasionSize > 0)
        {
            Main.invasionType = 0;
            Main.invasionSize = 0;
            Main.invasionDelay = 0;
            cancelled.Add("Invasion");
        }

        if (Main.bloodMoon)
        {
            Main.bloodMoon = false;
            cancelled.Add("Blood Moon");
        }

        if (Main.eclipse)
        {
            Main.eclipse = false;
            cancelled.Add("Solar Eclipse");
        }

        if (Main.pumpkinMoon)
        {
            Main.pumpkinMoon = false;
            cancelled.Add("Pumpkin Moon");
        }

        if (Main.snowMoon)
        {
            Main.snowMoon = false;
            cancelled.Add("Frost Moon");
        }

        if (Main.slimeRain)
        {
            Main.StopSlimeRain(announce: false);
            cancelled.Add("Slime Rain");
        }

        if (Sandstorm.Happening)
        {
            Sandstorm.StopSandstorm();
            cancelled.Add("Sandstorm");
        }

        if (DD2Event.Ongoing)
        {
            DD2Event.StopInvasion();
            cancelled.Add("Old One's Army");
        }

        return cancelled;
    }

    private IBoulderPlayer? FindSummoningPlayer(int summonItemId)
    {
        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;
        for (int i = 0; i < players.Count; i++)
        {
            IBoulderPlayer player = players[i];
            if (!SmartQoLHelpers.TryGetNativePlayer(player, _engine, out Player tp))
            {
                continue;
            }

            if (tp.selectedItem < 0 || tp.selectedItem >= tp.inventory.Length)
            {
                continue;
            }

            Item? held = tp.inventory[tp.selectedItem];
            if (held is null)
            {
                continue;
            }

            if (held.type == summonItemId)
            {
                return player;
            }

            // Fishing rod check for Truffle Worm (Duke Fishron)
            if (summonItemId == ItemID.TruffleWorm && held.fishingPole > 0)
            {
                return player;
            }
        }

        return null;
    }

    private void RefundSummon(int playerIndex, string playerName, int itemId)
    {
        IBoulderPlayer? candidate = _context.Server.GetPlayer(playerIndex);
        if (candidate is not { IsConnected: true } || !string.Equals(candidate.Name, playerName, StringComparison.Ordinal))
        {
            return;
        }

        string itemName = ContentSamples.ItemsByType.TryGetValue(itemId, out Item? sample) && sample is not null
            ? sample.Name
            : $"Item #{itemId}";

        candidate.GiveItem(itemId, 1);
        _context.Server.Broadcast(
            $"[SmartQoL] Boss escaped! Refunded 1x {itemName} to {candidate.Name}.",
            new RgbaColor(255, 210, 120));
    }
}
