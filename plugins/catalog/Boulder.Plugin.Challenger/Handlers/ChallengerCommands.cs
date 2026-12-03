using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Events;

namespace Boulder.Plugin.Challenger.Handlers;

internal sealed class ChallengerCommands
{
    public const string EnablePermission = "challenger.enable";
    public const string StatusPermission = "challenger.status";
    public const string TipPermission = "challenger.tip";
    public const string FunPermission = "challenger.fun";
    public const string AdminPermission = "challenger.admin";

    private readonly ChallengerRuntime _runtime;
    private readonly Action _reloadConfig;

    public ChallengerCommands(ChallengerRuntime runtime, Action reloadConfig)
    {
        _runtime = runtime;
        _reloadConfig = reloadConfig;
    }

    [Command("cenable", Permission = EnablePermission, Description = "Toggle Challenge Mode on or off.", Usage = "/cenable")]
    public void EnableCommand(CommandContext ctx)
    {
        if (ctx.Args.Count > 0)
        {
            ctx.ReplyInfo("Type /cenable to enable Challenge Mode; use again to disable.");
            return;
        }

        ChallengerConfig cfg = _runtime.Config;
        if (cfg.EnableChallenge)
        {
            cfg.EnableChallenge = false;
            _runtime.KillAllCustomProjectiles();
            _runtime.DeactivateAllBosses();
            _runtime.RestoreAllPlayers();
            _runtime.SaveConfig();
            _runtime.Broadcast($"Challenge Mode disabled. Too hard for you? [By: {ctx.Sender.Name}]", new Color(82, 155, 119));
            return;
        }

        cfg.EnableChallenge = true;
        _runtime.SaveConfig();
        _runtime.InitializeOnlinePlayers();
        _runtime.Broadcast($"Challenge Mode enabled. Good luck! [By: {ctx.Sender.Name}]", new Color(255, 82, 165));
    }

    [Command("cboss", Permission = EnablePermission, Description = "Toggle Custom Boss AI (Pre-Hardmode & Hardmode) on or off.", Usage = "/cboss")]
    public void ToggleBossAiCommand(CommandContext ctx)
    {
        ChallengerConfig cfg = _runtime.Config;
        cfg.EnableBossAI = !cfg.EnableBossAI;
        _runtime.SaveConfig();

        if (!cfg.EnableBossAI)
        {
            _runtime.DeactivateAllBosses();
        }

        _runtime.Broadcast(
            cfg.EnableBossAI
                ? $"[Challenger] Custom Boss AI (Pre-Hardmode & Hardmode) ENABLED! [By: {ctx.Sender.Name}]"
                : $"[Challenger] Custom Boss AI DISABLED. [By: {ctx.Sender.Name}]",
            cfg.EnableBossAI ? new Color(255, 110, 90) : new Color(140, 200, 140));
    }

    [Command("cstatus", Permission = StatusPermission, Description = "View Challenge Mode status, world tier, and active skill cooldowns.", Usage = "/cstatus")]
    public void ShowStatusCommand(CommandContext ctx)
    {
        ChallengerConfig cfg = _runtime.Config;
        string tier = HardmodeWorldHandler.GetWorldProgressionTier();
        ctx.ReplyInfo(
            $"[Challenger v{_runtime.PluginVersion}] Mode: {OnOff(cfg.EnableChallenge)} | " +
            $"Boss AI: {OnOff(cfg.EnableBossAI)} (Hardmode Bosses: {OnOff(cfg.EnableHardmodeBossAI)}) | " +
            $"Lunar Gear: {OnOff(cfg.EnableHardmodeGearBonuses)} | " +
            $"Event Escalation: {OnOff(cfg.EnableHardmodeEventEscalation)} | " +
            $"Boss Bounty: {OnOff(cfg.EnableHardmodeBossBounty)}");
        ctx.ReplyInfo($"[Challenger] World Progression Tier: {tier}");
        ReplyPlayerCooldowns(ctx, cfg);
    }

    private static string OnOff(bool value) => value ? "ON" : "OFF";

    private void ReplyPlayerCooldowns(CommandContext ctx, ChallengerConfig cfg)
    {
        if (ctx.Player is not { IsConnected: true } bp
            || (uint)bp.Index >= (uint)_runtime.CPlayers.Length
            || _runtime.CPlayers[bp.Index] is not { IsActive: true } cp
            || (uint)bp.Index >= (uint)Main.player.Length)
        {
            return;
        }

        Item[] armor = Main.player[bp.Index].armor;
        int activeCdSecs = GetActiveSkillCooldownSeconds(armor, cfg);
        string lunarText = FormatRemainingSeconds(cp.LunarActiveSkillTimer, activeCdSecs);
        string aegisText = FormatRemainingSeconds(cp.ShinyStoneTimer, cfg.ShinyStoneCooldownSeconds);
        ctx.ReplyInfo($"[Challenger] Your Active Skill (/cf) CD: {lunarText} | Golem's Aegis CD: {aegisText}");
    }

    private static int GetActiveSkillCooldownSeconds(Item[] armor, ChallengerConfig cfg)
    {
        if (HardmodeGearHandler.IsStardustSet(armor)) return cfg.StardustSkillCooldownSeconds;
        if (HardmodeGearHandler.IsVortexSet(armor)) return cfg.VortexSkillCooldownSeconds;
        if (HardmodeGearHandler.IsNebulaSet(armor)) return cfg.NebulaSkillCooldownSeconds;
        return cfg.SolarSkillCooldownSeconds;
    }

    private string FormatRemainingSeconds(long lastUsedTick, int cooldownSeconds)
    {
        if (lastUsedTick <= 0)
        {
            return "Ready";
        }

        double rem = Math.Max(0, ((cooldownSeconds * 60L) - (_runtime.Timer - lastUsedTick)) / 60.0);
        return rem > 0 ? $"{rem:F1}s" : "Ready";
    }

    [Command("ctip", Permission = TipPermission, Description = "Toggle item and equipment enhancement tips.", Usage = "/ctip", PlayerOnly = true)]
    public void EnableTipsCommand(CommandContext ctx)
    {
        if (ctx.Args.Count > 0)
        {
            ctx.ReplyInfo("Type /ctip to enable item & equipment enhancement tips; use again to disable.");
            return;
        }

        if (!_runtime.Config.EnableChallenge)
        {
            ctx.ReplyInfo("Challenge Mode is disabled; text tips cannot be enabled.");
            return;
        }

        if (ctx.Player is not { IsConnected: true } bp
            || (uint)bp.Index >= (uint)_runtime.CPlayers.Length
            || _runtime.CPlayers[bp.Index] is not { IsActive: true } cp)
        {
            return;
        }

        cp.Tips = !cp.Tips;
        ctx.Reply(cp.Tips ? "Text tips enabled." : "Text tips disabled.", new RgbaColor(45, 187, 45));
    }

    [Command("cf", Permission = FunPermission, Description = "Toggle or trigger equipment skills and states.", Usage = "/cf", PlayerOnly = true)]
    public void FunctionCommand(CommandContext ctx)
    {
        if (!_runtime.Config.EnableChallenge)
        {
            ctx.ReplyInfo("Challenge Mode is not enabled!");
            return;
        }

        if (ctx.Player is not { IsConnected: true } bp || (uint)bp.Index >= (uint)Main.player.Length)
        {
            ctx.ReplyInfo("Please use this command in-game.");
            return;
        }

        try
        {
            if (HardmodeGearHandler.TryTriggerActiveSkill(_runtime, bp))
            {
                return;
            }

            Player native = Main.player[bp.Index];
            if (TryToggleHallowedAura(bp, native))
            {
                return;
            }

            if (TryTriggerAccessoryFunction(bp, native))
            {
                return;
            }

            ctx.ReplyInfo("No active set bonus or accessory skill found.");
        }
        catch (Exception ex)
        {
            ctx.ReplyInfo($"Abnormal state, failed to use: {ex.Message}");
            _runtime.Logger.LogError(ex, "[Challenger] /cf command failed for {Player}.", bp.Name);
        }
    }

    [Command("creload", Permission = AdminPermission, Description = "Reload Challenger configuration from disk.", Usage = "/creload")]
    public void ReloadCommand(CommandContext ctx)
    {
        _reloadConfig();
        ctx.ReplySuccess("[Challenger] Configuration reloaded successfully.");
    }

    [Command("challenger", Permission = AdminPermission, Description = "Challenger admin command.", Usage = "/challenger reload | status")]
    public void ChallengerAdminCommand(CommandContext ctx)
    {
        string sub = ctx.ArgOrDefault(0).ToLowerInvariant();
        switch (sub)
        {
            case "reload":
                _reloadConfig();
                ctx.ReplySuccess("[Challenger] Configuration reloaded successfully.");
                break;
            case "status":
                ShowStatusCommand(ctx);
                break;
            default:
                ctx.ReplyInfo("Usage: /challenger reload | status (or /cenable, /cboss, /cstatus, /ctip, /cf, /creload)");
                break;
        }
    }

    private bool TryToggleHallowedAura(IBoulderPlayer bp, Player native)
    {
        if (!ArmorEffectHandler.IsHallowedSet(native.armor)
            || (uint)bp.Index >= (uint)_runtime.CPlayers.Length
            || _runtime.CPlayers[bp.Index] is not { } cp)
        {
            return false;
        }

        cp.HallowedArmorState = !cp.HallowedArmorState;
        Color color = cp.HallowedArmorState ? new Color(255, 255, 0) : new Color(255, 0, 255);
        string msg = cp.HallowedArmorState ? "Hallowed Blade aura enabled" : "Night's Edge aura enabled";
        _runtime.SendCombatText(bp, msg, color, native.Center);
        bp.SendMessage(msg, new RgbaColor(color.R, color.G, color.B, color.A));
        return true;
    }

    private bool TryTriggerAccessoryFunction(IBoulderPlayer bp, Player native)
    {
        Item[] armor = native.armor;
        for (int i = 3; i < 10; i++)
        {
            switch (armor[i].type)
            {
                case 3223:
                    TriggerBrainOfConfusion(bp, native);
                    return true;
                case 5113:
                    TriggerRadioThing(bp);
                    return true;
            }
        }

        return false;
    }

    private void TriggerBrainOfConfusion(IBoulderPlayer bp, Player native)
    {
        NPC[] nearby = _runtime.NearAllHostileNpcs(native.Center, 360000f);
        int confused = 0;
        foreach (NPC npc in nearby)
        {
            if (npc.active)
            {
                confused++;
                _runtime.SendNetMessage((int)PacketId.NpcAddBuff, number: npc.whoAmI, number2: 31f, number3: 300f);
            }
        }

        _runtime.Broadcast($"{bp.Name} activated Brain of Confusion, confusing {confused} nearby enemies.", new Color(241, 108, 108));
    }

    private void TriggerRadioThing(IBoulderPlayer bp)
    {
        int roll = Main.rand.Next(Main.hardMode ? 19 : 23);
        if (roll is >= 6 and <= 10 && !Main.hardMode)
        {
            roll = 15;
        }

        Color weatherColor = new(167, 218, 251);
        Color prophetColor = new(72, 182, 252);
        string nightWindow = Main.dayTime ? "tonight" : "tomorrow night";

        switch (roll)
        {
            case 0:
            case 11:
                Main.StartRain();
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s Weather Forecast Broadcast: Rain is coming soon.", weatherColor);
                _runtime.SendNetMessage((int)PacketId.WorldInfo);
                break;
            case 1:
            case 12:
                Main.StopRain();
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s Weather Forecast Broadcast: It won't rain.", weatherColor);
                _runtime.SendNetMessage((int)PacketId.WorldInfo);
                break;
            case 2:
            case 13:
                Main.windSpeedTarget = 0f;
                Main.windSpeedCurrent = 0f;
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s Weather Forecast Broadcast: There will be no wind.", weatherColor);
                _runtime.SendNetMessage((int)PacketId.WorldInfo);
                break;
            case 3:
            case 14:
                Main.windSpeedTarget = 1f;
                Main.windSpeedCurrent = 1f;
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s Weather Forecast Broadcast: Wind is picking up soon.", weatherColor);
                _runtime.SendNetMessage((int)PacketId.WorldInfo);
                break;
            case 4:
                Main.windSpeedTarget = 2f;
                Main.windSpeedCurrent = 2f;
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s Weather Forecast Broadcast: Strong winds are coming soon.", weatherColor);
                _runtime.SendNetMessage((int)PacketId.WorldInfo);
                break;
            case 5:
                ToggleSandstorm(bp, weatherColor);
                break;
            case 6:
                _runtime.WorldEvent = 1;
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s World Prophet Broadcast: Full Moon {nightWindow}.", prophetColor);
                break;
            case 7:
                _runtime.WorldEvent = 2;
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s World Prophet Broadcast: Blood Moon {nightWindow}.", prophetColor);
                break;
            case 8:
                _runtime.WorldEvent = 3;
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s World Prophet Broadcast: Solar Eclipse tomorrow.", prophetColor);
                break;
            case 9:
                _runtime.WorldEvent = 4;
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s World Prophet Broadcast: Lantern Night {nightWindow}.", prophetColor);
                break;
            case 10:
                _runtime.WorldEvent = 5;
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s World Prophet Broadcast: Meteor landing {nightWindow}.", prophetColor);
                break;
            default:
                _runtime.WorldEvent = 0;
                _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s Weather Forecast Broadcast: All is calm; no events will occur.", weatherColor);
                break;
        }
    }

    private void ToggleSandstorm(IBoulderPlayer bp, Color weatherColor)
    {
        if (Sandstorm.Happening)
        {
            Sandstorm.StopSandstorm();
            _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s Weather Forecast Broadcast: There will be no sandstorm.", weatherColor);
        }
        else
        {
            Sandstorm.StartSandstorm();
            _runtime.Broadcast($"{bp.Name} tuned into {Main.worldName}'s Weather Forecast Broadcast: A sandstorm is coming soon.", weatherColor);
        }
    }
}
