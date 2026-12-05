using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class CritterProtectionHandler
{
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;

    public CritterProtectionHandler(
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig,
        Func<int, PlayerQoLState?> getPlayerState)
    {
        _engine = engine;
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
    }

    public void OnNpcHurt(NpcHurtEvent evt)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        QoLSettings config = _getConfig();
        if (!config.NpcsAndSpawns.EnableCritterProtection)
        {
            return;
        }

        IBoulderPlayer? attacker = evt.Attacker;
        if (attacker is not { IsConnected: true } || attacker.Index < 0 || attacker.Index >= Main.maxPlayers)
        {
            return;
        }

        NPC[] npcs = _engine.Npcs;
        if (npcs is null || evt.NpcIndex < 0 || evt.NpcIndex >= npcs.Length || evt.NpcIndex >= Main.maxNPCs)
        {
            return;
        }

        NPC? npc = npcs[evt.NpcIndex];
        if (npc is not { active: true } || npc.boss)
        {
            return;
        }

        PlayerQoLState? state = _getPlayerState(attacker.Index);
        if (state is null || !state.CritterProtectionEnabled || !IsProtectedCritter(npc.type, config))
        {
            return;
        }

        evt.Damage = 0;
        evt.KnockBack = 0f;
        evt.Cancel("Critter Companionship Shield");

        _engine.SendNetMessage((int)PacketId.NpcUpdate, -1, -1, null, npc.whoAmI);
    }

    private static bool IsProtectedCritter(int npcType, QoLSettings config)
    {
        if (npcType == NPCID.EmpressButterfly)
        {
            return config.NpcsAndSpawns.ProtectPrismaticLacewing;
        }

        return npcType >= 0 &&
               npcType < NPCID.Sets.CountsAsCritter.Length &&
               NPCID.Sets.CountsAsCritter[npcType];
    }
}
