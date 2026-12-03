using System.Collections.Concurrent;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.PermaBuff;

public sealed class PermaBuffPlugin : BoulderPluginBase
{
    public const string PermissionUse = "permabuff.use";
    public const string PermissionAdmin = "permabuff.admin";
    public const string PermissionGive = "gpermabuff.use";
    public const string PermissionClear = "clearbuffs.use";
    public const string PermissionClearAdmin = "clearbuffs.admin";

    private const int BuffDurationTicks = 18000;

    private readonly PermaBuffStore _store = new();
    private readonly ConcurrentDictionary<int, IBoulderPlayer> _onlinePlayers = new();

    private IPluginContext? _context;
    private PermaBuffConfig _config = new();
    private IDisposable? _refreshTimer;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.permabuff",
        "PermaBuff",
        new Version(1, 0, 8, 1),
        "ShaoSiMing (少司命)",
        "Grants and persists permanent player buffs that automatically refresh on a configurable interval.");

    public override async ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        LoadConfiguration(context);
        await _store.LoadAllAsync(context.Storage, cancellationToken).ConfigureAwait(false);

        _onlinePlayers.Clear();
        foreach (IBoulderPlayer online in context.Server.OnlinePlayers)
        {
            if (online.IsConnected)
            {
                _onlinePlayers[online.Index] = online;
            }
        }

        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.RegisterCommands(this);

        ScheduleRefreshTimer(context);

        context.Logger.LogInformation(
            "[PermaBuff] Enabled (Players={Players}, RestrictedBuffs={Restricted}, RefreshIntervalSeconds={Interval}).",
            _store.PlayerCount,
            _config.RestrictedBuffs.Count,
            _config.RefreshIntervalSeconds);
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _refreshTimer?.Dispose();
        _refreshTimer = null;
        _onlinePlayers.Clear();
        _store.ClearCache();
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "permabuff",
        Aliases = ["pbuff"],
        Description = "Toggle a permanent buff on yourself or reload config with '/permabuff reload'.",
        Usage = "/permabuff <buffid|reload>")]
    public async Task PermaBuffCommandAsync(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count > 0 && string.Equals(ctx.Args[0], "reload", StringComparison.OrdinalIgnoreCase))
        {
            HandleReloadCommand(context, ctx);
            return;
        }

        if (!ctx.Sender.HasPermission(PermissionUse))
        {
            ctx.ReplyError("You do not have permission to use permanent buffs.");
            return;
        }

        IBoulderPlayer? player = ctx.Player;
        if (player is null)
        {
            ctx.ReplyError("Only in-game players can toggle their own permanent buffs. Use '/gpermabuff <buffid> <player>' or '/permabuff reload'.");
            return;
        }

        if (ctx.Args.Count != 1)
        {
            ctx.ReplyError("Invalid syntax! Usage: /permabuff <buffid>");
            return;
        }

        if (!TryParseAllowedBuffId(ctx.Args[0], ctx, out int buffId))
        {
            return;
        }

        (bool added, string buffName) = await TogglePlayerBuffAsync(context, player, buffId, ctx.CancellationToken).ConfigureAwait(false);
        ctx.ReplySuccess(added
            ? $"Successfully added permanent buff: {buffName}!"
            : $"Removed permanent buff: {buffName}!");
    }

    [Command(
        "gpermabuff",
        Aliases = ["gpbuff"],
        Permission = PermissionGive,
        Description = "Toggle a permanent buff on another online player.",
        Usage = "/gpermabuff <buffid> <player>")]
    public async Task GivePermaBuffCommandAsync(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Invalid syntax! Usage: /gpermabuff <buffid> <player>");
            return;
        }

        IBoulderPlayer? target = FindOnlinePlayer(context, ctx.JoinArgs(1));
        if (target is null)
        {
            ctx.ReplyError("Player does not exist or is not online!");
            return;
        }

        if (!TryParseAllowedBuffId(ctx.Args[0], ctx, out int buffId))
        {
            return;
        }

        (bool added, string buffName) = await TogglePlayerBuffAsync(context, target, buffId, ctx.CancellationToken).ConfigureAwait(false);
        if (added)
        {
            ctx.ReplySuccess($"Successfully added permanent buff {buffName} to {target.Name}!");
            target.SendSuccess($"{ctx.Sender.Name} granted you a permanent buff: {buffName}.");
            return;
        }

        ctx.ReplySuccess($"Successfully removed permanent buff {buffName} from {target.Name}!");
        target.SendSuccess($"{ctx.Sender.Name} removed your permanent buff: {buffName}.");
    }

    private async Task<(bool Added, string BuffName)> TogglePlayerBuffAsync(
        IPluginContext context,
        IBoulderPlayer target,
        int buffId,
        CancellationToken cancellationToken)
    {
        bool added = await _store.ToggleBuffAsync(context.Storage, target.Name, buffId, cancellationToken).ConfigureAwait(false);
        if (added)
        {
            target.AddBuff(buffId, BuffDurationTicks);
        }
        else
        {
            target.ClearBuff(buffId);
        }

        return (added, ResolveBuffName(buffId));
    }

    [Command(
        "clearbuffs",
        Aliases = ["cbuff"],
        Permission = PermissionClear,
        Description = "Clear your permanent buffs, or all players' permanent buffs with '/clearbuffs all'.",
        Usage = "/clearbuffs [all]")]
    public async Task ClearBuffsCommandAsync(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count == 0)
        {
            await ClearSelfBuffsAsync(context, ctx).ConfigureAwait(false);
            return;
        }

        if (string.Equals(ctx.Args[0], "all", StringComparison.OrdinalIgnoreCase))
        {
            await ClearAllPlayersBuffsAsync(context, ctx).ConfigureAwait(false);
            return;
        }

        ctx.ReplyError("Unknown parameter. Please use '/clearbuffs' or '/cbuff all'.");
    }

    private async Task ClearSelfBuffsAsync(IPluginContext context, CommandContext ctx)
    {
        IBoulderPlayer? player = ctx.Player;
        if (player is null)
        {
            ctx.ReplyError("Console must specify '/clearbuffs all'.");
            return;
        }

        int[] removed = await _store.ClearPlayerAsync(context.Storage, player.Name, ctx.CancellationToken).ConfigureAwait(false);
        if (removed.Length == 0)
        {
            ctx.ReplySuccess("You have no permanent buffs to clear.");
            return;
        }

        foreach (int buffId in removed)
        {
            player.ClearBuff(buffId);
        }

        ctx.ReplySuccess("Cleared all of your permanent buffs.");
    }

    private async Task ClearAllPlayersBuffsAsync(IPluginContext context, CommandContext ctx)
    {
        if (!ctx.Sender.IsConsole && !ctx.Sender.HasPermission(PermissionClearAdmin))
        {
            ctx.ReplyError("Insufficient permissions to execute this command.");
            return;
        }

        Dictionary<string, int[]> previous = await _store.ClearAllAsync(context.Storage, ctx.CancellationToken).ConfigureAwait(false);
        foreach (IBoulderPlayer player in _onlinePlayers.Values)
        {
            if (!player.IsConnected)
            {
                continue;
            }

            if (previous.TryGetValue(PermaBuffStore.NormalizeKey(player.Name), out int[]? buffs))
            {
                foreach (int buffId in buffs)
                {
                    player.ClearBuff(buffId);
                }
            }
        }

        ctx.ReplySuccess("Cleared all players' permanent buffs.");
    }

    private void HandleReloadCommand(IPluginContext context, CommandContext ctx)
    {
        if (!ctx.Sender.IsConsole && !ctx.Sender.HasPermission(PermissionAdmin))
        {
            ctx.ReplyError("Insufficient permissions to reload PermaBuff.");
            return;
        }

        try
        {
            LoadConfiguration(context);
            ScheduleRefreshTimer(context);
            context.Logger.LogInformation(
                "[PermaBuff] Configuration reloaded (RestrictedBuffs={Restricted}, RefreshIntervalSeconds={Interval}).",
                _config.RestrictedBuffs.Count,
                _config.RefreshIntervalSeconds);
            ctx.ReplySuccess(
                $"[PermaBuff] Configuration reloaded (RestrictedBuffs: {_config.RestrictedBuffs.Count}, RefreshIntervalSeconds: {_config.RefreshIntervalSeconds}s).");
        }
        catch (Exception ex)
        {
            context.Logger.LogError(ex, "[PermaBuff] Failed to reload configuration.");
            ctx.ReplyError("[PermaBuff] Failed to reload configuration.");
        }
    }

    private void LoadConfiguration(IPluginContext context)
    {
        PermaBuffConfig loaded = context.LoadConfig<PermaBuffConfig>();
        if (loaded.Normalize())
        {
            context.Logger.LogWarning(
                "[PermaBuff] Invalid RefreshIntervalSeconds in config; falling back to default {Default}s.",
                PermaBuffConfig.DefaultRefreshIntervalSeconds);
        }

        context.SaveConfig(loaded);
        _config = loaded;
    }

    private void ScheduleRefreshTimer(IPluginContext context)
    {
        _refreshTimer?.Dispose();
        TimeSpan interval = TimeSpan.FromSeconds(Math.Max(0.1, _config.RefreshIntervalSeconds));
        _refreshTimer = context.RunEvery(interval, RefreshOnlineBuffs);
    }

    private void RefreshOnlineBuffs()
    {
        HashSet<int> restricted = _config.RestrictedBuffs;
        foreach (IBoulderPlayer player in _onlinePlayers.Values)
        {
            if (!player.IsConnected || player.IsDead)
            {
                continue;
            }

            ApplyStoredBuffs(player, restricted);
        }
    }

    private void ApplyStoredBuffs(IBoulderPlayer player, HashSet<int> restricted)
    {
        int[] buffs = _store.GetBuffSnapshot(player.Name);
        for (int i = 0; i < buffs.Length; i++)
        {
            int buffId = buffs[i];
            if (!restricted.Contains(buffId))
            {
                player.AddBuff(buffId, BuffDurationTicks);
            }
        }
    }

    private void OnPlayerJoined(PlayerJoinedEvent e)
    {
        _onlinePlayers[e.Player.Index] = e.Player;
        ApplyStoredBuffs(e.Player, _config.RestrictedBuffs);
    }

    private void OnPlayerLeft(PlayerLeftEvent e)
    {
        _onlinePlayers.TryRemove(e.PlayerIndex, out _);
    }

    private bool TryParseAllowedBuffId(string rawArg, CommandContext ctx, out int buffId)
    {
        if (!int.TryParse(rawArg, out buffId) || buffId <= 0 || buffId >= BuffID.Count)
        {
            ctx.ReplyError("Invalid buff ID.");
            return false;
        }

        if (_config.RestrictedBuffs.Contains(buffId))
        {
            ctx.ReplyError("This buff cannot be added!");
            return false;
        }

        return true;
    }

    private static IBoulderPlayer? FindOnlinePlayer(IPluginContext context, string query)
    {
        foreach (IBoulderPlayer online in context.Server.OnlinePlayers)
        {
            if (online.IsConnected && string.Equals(online.Name, query, StringComparison.OrdinalIgnoreCase))
            {
                return online;
            }
        }

        IBoulderPlayer? found = context.Server.FindPlayerByName(query);
        return found is { IsConnected: true } ? found : null;
    }

    private static string ResolveBuffName(int buffId)
    {
        string name = Lang.GetBuffName(buffId);
        return string.IsNullOrWhiteSpace(name) ? $"Buff #{buffId}" : name;
    }
}
