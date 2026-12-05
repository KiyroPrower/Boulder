using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Sdk.Events;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class BonusLootHandler
{
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private bool _isGrantingBonusLoot;

    private static readonly HashSet<int> ExcludedWorldEventNpcs = new()
    {
        NPCID.TargetDummy,
        NPCID.WallofFlesh,
        NPCID.WallofFleshEye,
        NPCID.CultistBoss,
        NPCID.LunarTowerSolar,
        NPCID.LunarTowerVortex,
        NPCID.LunarTowerNebula,
        NPCID.LunarTowerStardust,
        NPCID.EaterofWorldsHead,
        NPCID.EaterofWorldsBody,
        NPCID.EaterofWorldsTail,
        NPCID.Creeper
    };

    public BonusLootHandler(IBoulderEngineAccess engine, Func<QoLSettings> getConfig)
    {
        _engine = engine;
        _getConfig = getConfig;
    }

    public void OnNpcDeath(NpcDeathEvent evt)
    {
        if (_isGrantingBonusLoot)
        {
            return;
        }

        QoLSettings config = _getConfig();
        if (!config.Combat.EnableBonusMobLoot)
        {
            return;
        }

        NPC[] npcs = _engine.Npcs;
        if (npcs is null || evt.NpcIndex < 0 || evt.NpcIndex >= npcs.Length || evt.NpcIndex >= Main.maxNPCs)
        {
            return;
        }

        NPC? npc = npcs[evt.NpcIndex];
        if (!IsEligibleForBonusLoot(npc))
        {
            return;
        }

        float chance = npc!.boss ? config.Combat.BonusBossLootChance : config.Combat.BonusMobLootChance;
        if (chance <= 0f || Random.Shared.NextDouble() >= chance)
        {
            return;
        }

        try
        {
            _isGrantingBonusLoot = true;
            npc.NPCLoot();

            SmartQoLHelpers.SendCombatText(
                _engine,
                -1,
                "Bonus Loot!",
                new Color(255, 220, 90),
                npc.Center.X,
                npc.Top.Y - 8f);
        }
        finally
        {
            _isGrantingBonusLoot = false;
        }
    }

    private static bool IsEligibleForBonusLoot(NPC? npc)
    {
        if (npc is null || npc.friendly || npc.townNPC || npc.SpawnedFromStatue || npc.lifeMax <= 5)
        {
            return false;
        }

        int type = npc.type;
        if (type <= 0 || ExcludedWorldEventNpcs.Contains(type))
        {
            return false;
        }

        return type >= NPCID.Sets.CountsAsCritter.Length || !NPCID.Sets.CountsAsCritter[type];
    }
}
