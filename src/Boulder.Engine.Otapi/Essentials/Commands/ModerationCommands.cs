using Boulder.Engine.Api;
using Boulder.Engine.Otapi.Essentials.Storage;
using Boulder.Engine.Otapi.Essentials.Utilities;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Models;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Localization;

namespace Boulder.Engine.Otapi.Essentials.Commands;

internal sealed class ModerationCommands
{
    private readonly BoulderEssentialsService _plugin;

    internal ModerationCommands(BoulderEssentialsService plugin) => _plugin = plugin;

    [Command(
        "freezetime",
        Permission = EssentialsPermissions.FreezeTime,
        Description = "Toggles freezing the world time.",
        Usage = "/freezetime")]
    public void FreezeTime(CommandContext ctx) => _plugin.ToggleFreezeTime(ctx.Sender);

    [Command(
        "kickall",
        Permission = EssentialsPermissions.KickAll,
        Description = "Kicks everyone on the server with lower kickall permission.",
        Usage = "/kickall [-nosave] [reason]")]
    public void KickAll(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        if (context is null)
        {
            return;
        }

        int switchCount = 0;
        while (switchCount < ctx.Args.Count && ctx.Args[switchCount].StartsWith('-'))
        {
            string flag = ctx.Args[switchCount][1..];
            if (!string.Equals(flag, "nosave", StringComparison.OrdinalIgnoreCase))
            {
                ctx.ReplySuccess("Valid /kickall switches:");
                ctx.ReplyInfo("-nosave: Kicks without forcing an extra SSC save.");
                return;
            }

            switchCount++;
        }

        string tail = EssentialsTextHelper.ExtractTailAfterTokens(ctx.RawInput, switchCount);
        string reason = string.IsNullOrWhiteSpace(tail) ? "No reason." : tail;
        int callerLevel = EssentialsPermissions.GetDynamicPermission(ctx.Sender, EssentialsPermissions.KickAll);

        foreach (IBoulderPlayer player in context.Server.OnlinePlayers)
        {
            if (!player.IsConnected)
            {
                continue;
            }

            if (EssentialsPermissions.GetDynamicPermission(player, EssentialsPermissions.KickAll) < callerLevel)
            {
                player.Kick("Kicked: " + reason);
            }
        }

        ctx.ReplySuccess($"Kicked everyone for '{reason}'.");
    }

    [Command(
        "=",
        Permission = EssentialsPermissions.LastCommand,
        Description = "Repeats your last executed command.",
        Usage = "/=")]
    public async Task RepeatLastAsync(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        if (context is null)
        {
            return;
        }

        string? lastCommand = _plugin.GetSession(ctx.Sender).LastCommand;
        if (string.IsNullOrWhiteSpace(lastCommand))
        {
            ctx.ReplyError("You don't have a last command!");
            return;
        }

        if (ctx.Player is { } player && _plugin.IsCommandBlockedInPvp(player, ExtractCommandName(lastCommand)))
        {
            ctx.ReplyError("This command is blocked while in PvP!");
            return;
        }

        ctx.ReplySuccess($"Repeated last command '/{lastCommand}'!");
        await context.Server.ExecuteCommandAsync(ctx.Sender, lastCommand, ctx.CancellationToken).ConfigureAwait(false);
    }

    [Command(
        "more",
        Aliases = ["stack"],
        Permission = EssentialsPermissions.More,
        Description = "Maximizes stack size of your held item (or 'all'/'fall' for full inventory).",
        Usage = "/more [all|fall]",
        PlayerOnly = true)]
    public async Task MoreAsync(CommandContext ctx)
    {
        IBoulderPlayer? player = ctx.Player;
        IBoulderEngineAccess? engine = _plugin.Engine;
        if (player is null)
        {
            return;
        }

        if (engine is null)
        {
            ctx.ReplyError("Cannot refill item stacks while the Terraria engine is unavailable.");
            return;
        }

        string mode = ctx.ArgOrDefault(0).ToLowerInvariant();
        if (mode is "all" or "fall")
        {
            bool includePrefixed = mode == "fall";
            bool refilled = await _plugin
                .InvokeOnMainThreadAsync(() => FillInventoryStacks(engine, player, includePrefixed), ctx.CancellationToken)
                .ConfigureAwait(false);

            if (!refilled)
            {
                ctx.ReplyError("Your inventory is already full.");
                return;
            }

            ctx.ReplySuccess(includePrefixed
                ? "Filled all your items (including prefixed items)."
                : "Filled all your items.");
            return;
        }

        (bool foundItem, bool refilledHeld, string itemName) = await _plugin
            .InvokeOnMainThreadAsync(() => FillHeldItemStack(engine, player), ctx.CancellationToken)
            .ConfigureAwait(false);

        if (!foundItem)
        {
            ctx.ReplyError("You are not holding an item.");
            return;
        }

        if (refilledHeld)
        {
            ctx.ReplySuccess($"Filled up your {itemName}.");
        }
        else
        {
            ctx.ReplyError($"Your {itemName} is already full.");
        }
    }

    [Command(
        "mute",
        Permission = EssentialsPermissions.Mute,
        Description = "Manages persistent player mutes.",
        Usage = "/mute <add <name> [time]|del <name>|list|help>")]
    public Task MuteAsync(CommandContext ctx)
    {
        string subCommand = ctx.ArgOrDefault(0, "help").ToLowerInvariant();
        return subCommand switch
        {
            "add" => MuteAddAsync(ctx),
            "del" or "delete" => MuteDeleteAsync(ctx),
            "list" => MuteList(ctx),
            _ => MuteHelp(ctx)
        };
    }

    [Command(
        "pvpget",
        Permission = EssentialsPermissions.PvP,
        Description = "Toggles your PvP status.",
        Usage = "/pvpget",
        PlayerOnly = true)]
    public void PvP(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        IBoulderPlayer? player = ctx.Player;
        if (context is null || player is null)
        {
            return;
        }

        bool newHostile = !_plugin.IsPlayerHostile(player);
        player.SetPvp(newHostile, sync: true);

        string key = newHostile ? "LegacyMultiplayer.11" : "LegacyMultiplayer.12";
        string message = Language.GetTextValue(key, player.Name);
        if (string.IsNullOrWhiteSpace(message) || string.Equals(message, key, StringComparison.Ordinal))
        {
            message = newHostile
                ? $"{player.Name} has enabled PvP!"
                : $"{player.Name} has disabled PvP!";
        }

        RgbaColor teamColor = ResolveTeamColor(player.Team);
        context.Server.Broadcast(message, teamColor);
    }

    [Command(
        "send",
        Permission = EssentialsPermissions.Send,
        Description = "Broadcasts a message in a custom RGB color.",
        Usage = "/send [r,g,b] <text...>")]
    public void Send(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count == 0)
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /send [r,g,b] <text...>");
            return;
        }

        RgbaColor color = RgbaColor.White;
        int tokensToSkip = 0;

        if (ctx.Args.Count >= 2)
        {
            if (TryParseRgbToken(ctx.Args[0], out bool isRgbShape, out RgbaColor parsedColor))
            {
                color = parsedColor;
                tokensToSkip = 1;
            }
            else if (isRgbShape)
            {
                ctx.ReplyError("Invalid color!");
                return;
            }
        }

        string text = EssentialsTextHelper.ExtractTailAfterTokens(ctx.RawInput, tokensToSkip);
        if (string.IsNullOrWhiteSpace(text))
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /send [r,g,b] <text...>");
            return;
        }

        context.Server.Broadcast(text, color);
    }

    [Command(
        "sudo",
        Permission = EssentialsPermissions.Sudo,
        Description = "Executes a command as another online player.",
        Usage = "/sudo [-f|-force] <player> <command...>")]
    public async Task SudoAsync(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        if (context is null)
        {
            return;
        }

        if (!TryParseLeadingSwitch(ctx, SudoSwitch, out bool force, out int flagCount))
        {
            return;
        }

        if (ctx.Args.Count - flagCount < 2)
        {
            SendSwitchUsage(ctx, SudoSwitch);
            return;
        }

        string targetQuery = ctx.Args[flagCount];
        string commandText = StripCommandPrefix(EssentialsTextHelper.ExtractTailAfterTokens(ctx.RawInput, flagCount + 1));
        if (string.IsNullOrWhiteSpace(commandText))
        {
            SendSwitchUsage(ctx, SudoSwitch);
            return;
        }

        IReadOnlyList<IBoulderPlayer> matches = EssentialsTextHelper.FindOnlinePlayers(context.Server, targetQuery);
        if (matches.Count == 0)
        {
            ctx.ReplyError($"Invalid player '{targetQuery}'!");
            return;
        }

        if (matches.Count > 1)
        {
            ctx.ReplyError($"More than one player matched: {string.Join(", ", matches.Select(p => p.Name))}");
            return;
        }

        IBoulderPlayer target = matches[0];
        if (!CanSudoTarget(ctx.Sender, target))
        {
            ctx.ReplyError($"You cannot force {target.Name} to execute /{commandText}!");
            return;
        }

        ctx.ReplySuccess($"Forced {target.Name} to execute /{commandText}.");
        if (!ctx.Sender.HasPermission(EssentialsPermissions.SudoInvisible))
        {
            target.SendInfo($"{ctx.Sender.Name} forced you to execute /{commandText}.");
        }

        ICommandSender executor = force ? new ForcedSudoPlayerWrapper(target) : target;
        await context.Server.ExecuteCommandAsync(executor, commandText, ctx.CancellationToken).ConfigureAwait(false);
    }

    [Command(
        "timecmd",
        Permission = EssentialsPermissions.TimeCmd,
        Description = "Executes a command after a given time interval (or repeats with -repeat).",
        Usage = "/timecmd [-r|-repeat] <time> <command...> | /timecmd cancel")]
    public void TimeCmd(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count == 1 && string.Equals(ctx.Args[0], "cancel", StringComparison.OrdinalIgnoreCase))
        {
            CancelSenderTimeCmds(ctx);
            return;
        }

        if (!TryParseLeadingSwitch(ctx, TimeCmdSwitch, out bool repeat, out int flagCount))
        {
            return;
        }

        if (ctx.Args.Count - flagCount < 2)
        {
            SendSwitchUsage(ctx, TimeCmdSwitch);
            return;
        }

        string timeArg = ctx.Args[flagCount];
        if (!EssentialsTextHelper.TryParseDuration(timeArg, out TimeSpan interval))
        {
            ctx.ReplyError($"Invalid time '{timeArg}'!");
            return;
        }

        string commandText = StripCommandPrefix(EssentialsTextHelper.ExtractTailAfterTokens(ctx.RawInput, flagCount + 1));
        if (string.IsNullOrWhiteSpace(commandText))
        {
            SendSwitchUsage(ctx, TimeCmdSwitch);
            return;
        }

        ScheduleTimeCommand(context, ctx.Sender, interval, repeat, commandText);
        ctx.ReplySuccess(repeat
            ? $"Queued command '/{commandText}' indefinitely. Use /cancel to cancel!"
            : $"Queued command '/{commandText}'. Use /cancel to cancel!");
    }

    [Command(
        "cancel",
        Description = "Cancels all pending /timecmd commands you scheduled.",
        Usage = "/cancel")]
    public void Cancel(CommandContext ctx) => CancelSenderTimeCmds(ctx);

    [Command(
        "essentialsplus",
        Aliases = ["eplus"],
        Permission = EssentialsPermissions.Admin,
        Description = "Shows EssentialsPlus status or reloads config and storage caches.",
        Usage = "/essentialsplus [reload|status]")]
    public async Task AdminAsync(CommandContext ctx)
    {
        string action = ctx.ArgOrDefault(0, "status").ToLowerInvariant();
        if (action == "reload")
        {
            await _plugin.ReloadAllAsync(ctx.CancellationToken).ConfigureAwait(false);
            ctx.ReplySuccess("[EssentialsPlus] Reloaded configuration, homes, mutes, and tpallow data!");
            return;
        }

        ctx.ReplySuccess("=== Boulder Essentials (Built-in) ===");
        ctx.ReplyInfo(
            $"Homes: {_plugin.Homes.TotalHomeCount} | Active Mutes: {_plugin.Mutes.ActiveCount} | " +
            $"TpAllow Records: {_plugin.TpAllows.Count} | Time Frozen: {(_plugin.IsTimeFrozen ? "Yes" : "No")}");
        ctx.ReplyInfo(
            $"Back History: {_plugin.Config.BackPositionHistory} | MuteCheckIP: {_plugin.Config.MuteCheckIp} | " +
            $"PvP Blocked: {string.Join(", ", _plugin.Config.DisabledCommandsInPvp)}");
    }

    private async Task MuteAddAsync(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count < 2 || ctx.Args.Count > 3)
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /mute add <name> [time]");
            return;
        }

        TimeSpan duration = TimeSpan.FromSeconds(EssentialsTextHelper.MaxDurationSeconds);
        if (ctx.Args.Count == 3 && !EssentialsTextHelper.TryParseDuration(ctx.Args[2], out duration))
        {
            ctx.ReplyError($"Invalid time '{ctx.Args[2]}'!");
            return;
        }

        string targetQuery = ctx.Args[1];
        DateTime expirationUtc = DateTime.UtcNow.Add(duration);
        IReadOnlyList<IBoulderPlayer> matches = EssentialsTextHelper.FindOnlinePlayers(context.Server, targetQuery);

        if (matches.Count > 1)
        {
            ctx.ReplyError($"More than one player matched: {string.Join(", ", matches.Select(p => p.Name))}");
            return;
        }

        if (matches.Count == 1)
        {
            IBoulderPlayer target = matches[0];
            if (EssentialsPermissions.GetDynamicPermission(target, EssentialsPermissions.Mute) >=
                EssentialsPermissions.GetDynamicPermission(ctx.Sender, EssentialsPermissions.Mute))
            {
                ctx.ReplyError($"You can't mute {target.Name}!");
                return;
            }

            await _plugin.Mutes.AddMuteAsync(context.Storage, target, expirationUtc, ctx.CancellationToken).ConfigureAwait(false);
            _plugin.ScheduleMuteAutoUnmute(target, expirationUtc);
            context.Server.Broadcast($"{ctx.Sender.Name} muted {target.Name}.", RgbaColor.Info);
            return;
        }

        await _plugin.Mutes.AddOfflineMuteAsync(context.Storage, targetQuery, expirationUtc, ctx.CancellationToken).ConfigureAwait(false);
        context.Server.Broadcast($"{ctx.Sender.Name} muted {targetQuery}.", RgbaColor.Info);
    }

    private async Task MuteDeleteAsync(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count != 2)
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /mute del <name>");
            return;
        }

        string targetQuery = ctx.Args[1];
        IReadOnlyList<IBoulderPlayer> matches = EssentialsTextHelper.FindOnlinePlayers(context.Server, targetQuery);

        if (matches.Count > 1)
        {
            ctx.ReplyError($"More than one player matched: {string.Join(", ", matches.Select(p => p.Name))}");
            return;
        }

        if (matches.Count == 1)
        {
            IBoulderPlayer target = matches[0];
            bool removed = await _plugin.Mutes
                .DeleteMuteAsync(context.Storage, target, _plugin.Config.MuteCheckIp, ctx.CancellationToken)
                .ConfigureAwait(false);

            if (!removed)
            {
                ctx.ReplyError($"Player '{target.Name}' is not currently muted.");
                return;
            }

            _plugin.GetPlayerSession(target.Index).ReplaceMuteTimer(null);
            context.Server.Broadcast($"{ctx.Sender.Name} unmuted {target.Name}.", RgbaColor.Info);
            return;
        }

        bool removedOffline = await _plugin.Mutes
            .DeleteMuteByNameAsync(context.Storage, targetQuery, ctx.CancellationToken)
            .ConfigureAwait(false);

        if (removedOffline)
        {
            context.Server.Broadcast($"{ctx.Sender.Name} unmuted {targetQuery}.", RgbaColor.Info);
        }
        else
        {
            ctx.ReplyError($"Invalid player or active mute '{targetQuery}'!");
        }
    }

    private Task MuteList(CommandContext ctx)
    {
        IReadOnlyList<MuteRecord> active = _plugin.Mutes.GetActiveMutes();
        if (active.Count == 0)
        {
            ctx.ReplyInfo("There are no active mutes.");
            return Task.CompletedTask;
        }

        DateTime now = DateTime.UtcNow;
        ctx.ReplySuccess($"Active Mutes ({active.Count}):");
        foreach (MuteRecord mute in active)
        {
            string remaining = EssentialsTextHelper.FormatRemaining(mute.ExpirationUtc - now);
            ctx.ReplyInfo($"- {mute.Name} (remaining: {remaining})");
        }

        return Task.CompletedTask;
    }

    private static Task MuteHelp(CommandContext ctx)
    {
        ctx.ReplySuccess("Mute Sub-Commands:");
        ctx.ReplyInfo("add <name> [time] - Mutes a player.");
        ctx.ReplyInfo("del <name> - Unmutes a player.");
        ctx.ReplyInfo("list - Lists active mutes.");
        return Task.CompletedTask;
    }

    private void ScheduleTimeCommand(
        EssentialsHostContext context,
        ICommandSender sender,
        TimeSpan interval,
        bool repeat,
        string commandText)
    {
        PlayerSessionState session = _plugin.GetSession(sender);
        IDisposable? handle = null;

        Action callback = () =>
        {
            if (sender is IBoulderPlayer p && !p.IsConnected)
            {
                if (handle is not null)
                {
                    session.RemoveTimeCmdHandle(handle);
                    handle.Dispose();
                }

                return;
            }

            if (!repeat && handle is not null)
            {
                session.RemoveTimeCmdHandle(handle);
            }

            _plugin.RunScheduledCommandBackground(sender, commandText);
        };

        handle = repeat
            ? context.RunEvery(interval, callback)
            : context.RunAfter(interval, callback);
        session.AddTimeCmdHandle(handle);
    }

    private void CancelSenderTimeCmds(CommandContext ctx)
    {
        int cancelled = _plugin.GetSession(ctx.Sender).CancelAllTimeCmds();
        if (cancelled > 0)
        {
            ctx.ReplySuccess("Cancelled all time commands!");
        }
        else
        {
            ctx.ReplyInfo("You have no active time commands to cancel.");
        }
    }

    private static bool FillInventoryStacks(IBoulderEngineAccess engine, IBoulderPlayer player, bool includePrefixed)
    {
        Player? native = GetNativePlayer(engine, player.Index);
        if (native?.inventory is null)
        {
            return false;
        }

        bool refilledAny = false;
        foreach (Item? item in native.inventory)
        {
            if (item is null || item.type <= 0 || item.stack <= 0 || item.IsACoin)
            {
                continue;
            }

            int amountToAdd = item.maxStack - item.stack;
            if (amountToAdd <= 0 || (!includePrefixed && item.prefix != 0))
            {
                continue;
            }

            refilledAny = true;
            player.GiveItem(item.type, amountToAdd, includePrefixed ? item.prefix : (byte)0);
        }

        return refilledAny;
    }

    private static (bool Found, bool Refilled, string ItemName) FillHeldItemStack(
        IBoulderEngineAccess engine,
        IBoulderPlayer player)
    {
        Player? native = GetNativePlayer(engine, player.Index);
        if (native?.inventory is null)
        {
            return (false, false, string.Empty);
        }

        int slot = native.selectedItem;
        if ((uint)slot >= (uint)native.inventory.Length)
        {
            return (false, false, string.Empty);
        }

        Item? item = native.inventory[slot];
        if (item is null || item.type <= 0 || item.stack <= 0)
        {
            return (false, false, string.Empty);
        }

        int amountToAdd = item.maxStack - item.stack;
        if (amountToAdd <= 0)
        {
            return (true, false, item.Name);
        }

        player.GiveItem(item.type, amountToAdd, item.prefix);
        return (true, true, item.Name);
    }

    private static Player? GetNativePlayer(IBoulderEngineAccess engine, int index) =>
        (uint)index < (uint)engine.Players.Length ? engine.Players[index] : null;

    private readonly record struct CommandSwitchSpec(
        string CommandName,
        string ShortFlag,
        string LongFlag,
        string? RequiredPermission,
        string SyntaxHint,
        string SwitchHelp);

    private static readonly CommandSwitchSpec SudoSwitch = new(
        "sudo",
        "f",
        "force",
        EssentialsPermissions.SudoForce,
        "/sudo [-switches...] <player> <command...>",
        "-f, -force: Force sudo, ignoring permissions.");

    private static readonly CommandSwitchSpec TimeCmdSwitch = new(
        "timecmd",
        "r",
        "repeat",
        null,
        "/timecmd [-switches...] <time> <command...>",
        "-r, -repeat: Repeats the time command indefinitely.");

    private static bool TryParseLeadingSwitch(
        CommandContext ctx,
        CommandSwitchSpec spec,
        out bool enabled,
        out int flagCount)
    {
        enabled = false;
        flagCount = 0;

        while (flagCount < ctx.Args.Count && ctx.Args[flagCount].StartsWith('-'))
        {
            string flag = ctx.Args[flagCount][1..];
            if (flag.Equals(spec.ShortFlag, StringComparison.OrdinalIgnoreCase) ||
                flag.Equals(spec.LongFlag, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(spec.RequiredPermission) &&
                    !ctx.Sender.HasPermission(spec.RequiredPermission))
                {
                    ctx.ReplyError($"You do not have access to the switch '-{flag}'!");
                    return false;
                }

                enabled = true;
                flagCount++;
                continue;
            }

            SendSwitchUsage(ctx, spec);
            return false;
        }

        return true;
    }

    private static void SendSwitchUsage(CommandContext ctx, CommandSwitchSpec spec)
    {
        ctx.ReplyError($"Invalid syntax! Proper syntax: {spec.SyntaxHint}");
        ctx.ReplySuccess($"Valid /{spec.CommandName} switches:");
        ctx.ReplyInfo(spec.SwitchHelp);
    }

    private static bool CanSudoTarget(ICommandSender caller, IBoulderPlayer target)
    {
        if (caller.IsConsole || caller.HasPermission(EssentialsPermissions.SudoSuper))
        {
            return true;
        }

        return EssentialsPermissions.GetDynamicPermission(caller, EssentialsPermissions.Sudo) >
            EssentialsPermissions.GetDynamicPermission(target, EssentialsPermissions.Sudo);
    }

    private static bool TryParseRgbToken(string token, out bool isRgbShape, out RgbaColor color)
    {
        color = RgbaColor.White;
        string[] parts = token.Split(',');
        if (parts.Length != 3 || parts.Any(p => p.Length == 0 || !p.All(char.IsDigit)))
        {
            isRgbShape = false;
            return false;
        }

        isRgbShape = true;
        if (!byte.TryParse(parts[0], out byte r) ||
            !byte.TryParse(parts[1], out byte g) ||
            !byte.TryParse(parts[2], out byte b))
        {
            return false;
        }

        color = new RgbaColor(r, g, b);
        return true;
    }

    private static RgbaColor ResolveTeamColor(byte team)
    {
        if (Main.teamColor is not null && team < Main.teamColor.Length)
        {
            Color c = Main.teamColor[team];
            return new RgbaColor(c.R, c.G, c.B, c.A);
        }

        return RgbaColor.White;
    }

    private static string StripCommandPrefix(string commandText)
    {
        string trimmed = commandText.Trim();
        return trimmed.StartsWith('/') || trimmed.StartsWith('.') ? trimmed[1..].TrimStart() : trimmed;
    }

    private static string ExtractCommandName(string commandText)
    {
        string stripped = StripCommandPrefix(commandText);
        int space = stripped.IndexOf(' ');
        return space > 0 ? stripped[..space] : stripped;
    }
}
