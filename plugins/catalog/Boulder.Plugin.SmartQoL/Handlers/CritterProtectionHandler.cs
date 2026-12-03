using Boulder.Engine.Api;
using Boulder.Plugin.SmartQoL.Configuration;
using Boulder.Plugin.SmartQoL.Models;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.SmartQoL.Handlers;

public sealed class CritterProtectionHandler
{
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<PluginConfig> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;

    public CritterProtectionHandler(
        IBoulderEngineAccess engine,
        Func<PluginConfig> getConfig,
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

        PluginConfig config = _getConfig();
        if (!config.EnableCritterProtection)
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

    private static bool IsProtectedCritter(int npcType, PluginConfig config)
    {
        if (npcType == NPCID.EmpressButterfly)
        {
            return config.ProtectPrismaticLacewing;
        }

        return npcType >= 0 &&
               npcType < NPCID.Sets.CountsAsCritter.Length &&
               NPCID.Sets.CountsAsCritter[npcType];
    }
}
