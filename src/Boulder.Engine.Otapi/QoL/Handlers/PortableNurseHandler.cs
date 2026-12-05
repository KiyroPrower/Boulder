using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Protocol;
using Boulder.Sdk;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class PortableNurseHandler
{
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;

    public PortableNurseHandler(
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig,
        Func<int, PlayerQoLState?> getPlayerState)
    {
        _engine = engine;
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
    }

    public void TryHealPlayer(ICommandSender sender, IBoulderPlayer? player, long currentTick)
    {
        QoLSettings config = _getConfig();
        if (!config.Combat.EnablePortableNurse)
        {
            sender.SendInfo("[SmartQoL] Portable Nurse Heal is disabled on this server.");
            return;
        }

        if (player is null || !SmartQoLHelpers.TryGetNativePlayer(player, _engine, out Player tPlayer))
        {
            sender.SendError("This subcommand can only be used in-game.");
            return;
        }

        if (!ValidateHealPreconditions(player, tPlayer, config, currentTick, out PlayerQoLState? state))
        {
            return;
        }

        int missingHp = Math.Max(0, tPlayer.statLifeMax2 - tPlayer.statLife);
        int clearedDebuffs = ClearRemovableDebuffs(player.Index, tPlayer);

        if (missingHp <= 0 && clearedDebuffs == 0)
        {
            player.SendInfo("[SmartQoL] You are already at full health with no removable debuffs.");
            return;
        }

        if (missingHp > 0)
        {
            // Packet 66 (PlayerHealOther) updates vanilla client HP in both SSC and non-SSC.
            tPlayer.statLife = tPlayer.statLifeMax2;
            _engine.SendNetMessage((int)PacketId.PlayerHealOther, -1, -1, null, player.Index, missingHp);
            _engine.SendNetMessage((int)PacketId.PlayerHp, -1, -1, null, player.Index);
        }

        state!.LastNurseHealTick = currentTick;
        SendHealSummary(player, missingHp, clearedDebuffs);
    }

    private bool ValidateHealPreconditions(
        IBoulderPlayer player,
        Player tPlayer,
        QoLSettings config,
        long currentTick,
        out PlayerQoLState? state)
    {
        state = null;
        if (tPlayer.dead)
        {
            player.SendError("[SmartQoL] You cannot use Portable Nurse Heal while dead.");
            return false;
        }

        if (config.Combat.RequireNurseAlive && !NPC.AnyNPCs(NPCID.Nurse))
        {
            player.SendError("[SmartQoL] The Nurse must be moved into your world to use /qol heal.");
            return false;
        }

        if (!config.Combat.AllowNurseHealDuringBoss && SmartQoLHelpers.IsAnyBossActive(_engine.Npcs))
        {
            player.SendError("[SmartQoL] Portable Nurse Heal is disabled during active boss fights.");
            return false;
        }

        state = _getPlayerState(player.Index);
        if (state is null)
        {
            player.SendError("[SmartQoL] Could not load your QoL state.");
            return false;
        }

        long cooldownTicks = (long)config.Combat.PortableNurseCooldownSeconds * 60L;
        if (cooldownTicks > 0 && state.LastNurseHealTick > 0)
        {
            long elapsed = currentTick - state.LastNurseHealTick;
            if (elapsed < cooldownTicks)
            {
                int remainingSec = (int)Math.Ceiling((cooldownTicks - elapsed) / 60.0);
                player.SendError($"[SmartQoL] Portable Nurse Heal is on cooldown ({remainingSec}s remaining).");
                return false;
            }
        }

        return true;
    }

    private int ClearRemovableDebuffs(int playerIndex, Player tPlayer)
    {
        if (tPlayer.buffType is null || tPlayer.buffTime is null)
        {
            return 0;
        }

        int cleared = 0;
        int maxBuffs = Math.Min(Player.maxBuffs, Math.Min(tPlayer.buffType.Length, tPlayer.buffTime.Length));

        for (int i = 0; i < maxBuffs; i++)
        {
            int buffId = tPlayer.buffType[i];
            if (buffId <= 0 || buffId >= Main.debuff.Length || !Main.debuff[buffId])
            {
                continue;
            }

            if (buffId < BuffID.Sets.NurseCannotRemoveDebuff.Length && BuffID.Sets.NurseCannotRemoveDebuff[buffId])
            {
                continue;
            }

            tPlayer.buffType[i] = 0;
            tPlayer.buffTime[i] = 0;
            cleared++;
        }

        if (cleared > 0)
        {
            _engine.SendNetMessage((int)PacketId.PlayerBuff, -1, -1, null, playerIndex);
        }

        return cleared;
    }

    private static void SendHealSummary(IBoulderPlayer player, int missingHp, int clearedDebuffs)
    {
        if (missingHp > 0 && clearedDebuffs > 0)
        {
            player.SendSuccess($"[SmartQoL] Nurse healed +{missingHp} HP and cleared {clearedDebuffs} debuff(s).");
        }
        else if (missingHp > 0)
        {
            player.SendSuccess($"[SmartQoL] Nurse healed +{missingHp} HP to full health.");
        }
        else
        {
            player.SendSuccess($"[SmartQoL] Nurse cleared {clearedDebuffs} debuff(s).");
        }
    }
}
