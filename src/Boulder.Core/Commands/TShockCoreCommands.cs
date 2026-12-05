using System.Collections.Concurrent;
using Boulder.Core.Configuration;
using Boulder.Core.Events;
using Boulder.Core.Regions;
using Boulder.Core.Security;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Boulder.Sdk.Services;
using Boulder.Storage.Models;
using Boulder.Storage.Repositories;

namespace Boulder.Core.Commands;

/// <summary>
/// Engine-agnostic TShock-compatible base command suite (accounts, messaging, warps, godmode, server info).
/// </summary>
public sealed class TShockCoreCommands
{
    public sealed record WarpPoint(string Name, int TileX, int TileY);

    private readonly IBoulderServer _server;
    private readonly BoulderConfig _config;
    private readonly AccountRepository _accounts;
    private readonly PermissionService _permissions;
    private readonly SpatialRegionIndex _regions;
    private readonly IPluginStorage _warpStorage;
    private readonly DateTimeOffset _startedUtc = DateTimeOffset.UtcNow;
    private readonly ConcurrentDictionary<int, int> _lastWhisperSender = new();
    private readonly ConcurrentDictionary<int, byte> _godmodePlayers = new();

    public TShockCoreCommands(
        IBoulderServer server,
        BoulderConfig config,
        AccountRepository accounts,
        PermissionService permissions,
        SpatialRegionIndex regions,
        IEventBus events,
        IPluginStorage warpStorage)
    {
        _server = server;
        _config = config;
        _accounts = accounts;
        _permissions = permissions;
        _regions = regions;
        _warpStorage = warpStorage;

        events.Subscribe<PlayerHurtEvent>("boulder.core", evt =>
        {
            if (_godmodePlayers.ContainsKey(evt.Player.Index))
            {
                evt.Cancel();
            }
        });

        events.Subscribe<PlayerLeftEvent>("boulder.core", evt =>
        {
            _godmodePlayers.TryRemove(evt.PlayerIndex, out _);
            _lastWhisperSender.TryRemove(evt.PlayerIndex, out _);
        });
    }

    [Command("logout", Permission = "boulder.account.logout", Description = "Logs out of your account and returns to the guest group.", Usage = "/logout", PlayerOnly = true)]
    public void Logout(CommandContext ctx)
    {
        IBoulderPlayer player = ctx.Player!;
        if (!player.IsAuthenticated)
        {
            ctx.ReplyWarning("You are not currently logged in.");
            return;
        }

        player.SetGroup(_config.Security.DefaultGuestGroup);
        ctx.ReplySuccess($"Logged out. Group reset to '{_config.Security.DefaultGuestGroup}'.");
    }

    [Command("password", Permission = "boulder.account.password", Description = "Changes your account password.", Usage = "/password <oldPassword> <newPassword>", PlayerOnly = true)]
    public async ValueTask ChangePasswordAsync(CommandContext ctx)
    {
        IBoulderPlayer player = ctx.Player!;
        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Usage: /password <oldPassword> <newPassword>");
            return;
        }

        string accountName = player.AccountName ?? player.Name;
        AccountRecord? account = await _accounts.GetByUsernameAsync(accountName, ctx.CancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            ctx.ReplyError("No registered account found for your user.");
            return;
        }

        if (!PasswordHasher.Verify(ctx.Args[0], account.PasswordHash))
        {
            ctx.ReplyError("Current password is incorrect.");
            return;
        }

        if (ctx.Args[1].Length < _config.Security.MinPasswordLength)
        {
            ctx.ReplyError($"New password must be at least {_config.Security.MinPasswordLength} characters.");
            return;
        }

        await _accounts.SetPasswordHashAsync(account.Username, PasswordHasher.Hash(ctx.Args[1]), ctx.CancellationToken).ConfigureAwait(false);
        ctx.ReplySuccess("Password updated successfully.");
    }

    [Command("accountinfo", Permission = "boulder.admin.accountinfo", Description = "Displays registered account details.", Usage = "/accountinfo <username>")]
    public async ValueTask AccountInfoAsync(CommandContext ctx)
    {
        if (!TryRequireArg(ctx, "Usage: /accountinfo <username>", out string username))
        {
            return;
        }

        AccountRecord? account = await _accounts.GetByUsernameAsync(username, ctx.CancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            ctx.ReplyError($"Account '{username}' not found.");
            return;
        }

        ctx.ReplyInfo($"Account #{account.Id}: {account.Username} | Group: {account.GroupName} | Last IP: {account.LastIp} | Last Login: {account.LastLoginUtc:u}");
    }

    [Command("userinfo", Permission = "boulder.admin.userinfo", Description = "Displays connected player details.", Usage = "/userinfo <player>")]
    public void UserInfo(CommandContext ctx)
    {
        if (!TryFindTargetPlayer(ctx, "Usage: /userinfo <player>", out IBoulderPlayer target))
        {
            return;
        }

        ctx.ReplyInfo(
            $"Player '{target.Name}' (slot={target.Index}): Group={target.GroupName} | Account={target.AccountName ?? "unauthenticated"} | " +
            $"IP={target.IpAddress} | HP={target.Health}/{target.MaxHealth} | Mana={target.Mana}/{target.MaxMana} | Pos=<{target.TileX},{target.TileY}>");
    }

    private static bool TryRequireArg(CommandContext ctx, string usage, out string value)
    {
        value = ctx.ArgOrDefault(0);
        if (!string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        ctx.ReplyError(usage);
        return false;
    }

    private bool TryFindTargetPlayer(CommandContext ctx, string usage, out IBoulderPlayer target)
    {
        target = null!;
        if (!TryRequireArg(ctx, usage, out string name))
        {
            return false;
        }

        IBoulderPlayer? found = _server.FindPlayerByName(name);
        if (found is null)
        {
            ctx.ReplyError($"Player '{name}' not found.");
            return false;
        }

        target = found;
        return true;
    }

    [Command("tempgroup", Permission = "boulder.admin.tempgroup", Description = "Temporarily assigns an online player to a group.", Usage = "/tempgroup <player> <group>")]
    public void TempGroup(CommandContext ctx)
    {
        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Usage: /tempgroup <player> <group>");
            return;
        }

        IBoulderPlayer? target = _server.FindPlayerByName(ctx.Args[0]);
        if (target is null)
        {
            ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
            return;
        }

        string group = ctx.Args[1];
        if (_permissions.GetGroup(group) is null)
        {
            ctx.ReplyError($"Group '{group}' does not exist.");
            return;
        }

        target.SetGroup(group);
        target.SendInfo($"Your group has been temporarily changed to '{group}'.");
        ctx.ReplySuccess($"Temporarily assigned '{target.Name}' to group '{group}'.");
    }

    [Command("whisper", Aliases = new[] { "w", "tell", "pm" }, Permission = "boulder.chat.whisper", Description = "Sends a private message to an online player.", Usage = "/whisper <player> <message>")]
    public void Whisper(CommandContext ctx)
    {
        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Usage: /whisper <player> <message>");
            return;
        }

        IBoulderPlayer? target = _server.FindPlayerByName(ctx.Args[0]);
        if (target is null || !target.IsConnected)
        {
            ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
            return;
        }

        SendPrivateMessage(ctx, target, ctx.JoinArgs(1));
    }

    [Command("reply", Aliases = new[] { "r" }, Permission = "boulder.chat.whisper", Description = "Replies to the last player who whispered you.", Usage = "/reply <message>", PlayerOnly = true)]
    public void Reply(CommandContext ctx)
    {
        IBoulderPlayer sender = ctx.Player!;
        if (ctx.Args.Count == 0)
        {
            ctx.ReplyError("Usage: /reply <message>");
            return;
        }

        if (!_lastWhisperSender.TryGetValue(sender.Index, out int targetIdx) ||
            _server.GetPlayer(targetIdx) is not { IsConnected: true } target)
        {
            ctx.ReplyError("No one has whispered you recently (or they went offline).");
            return;
        }

        SendPrivateMessage(ctx, target, ctx.JoinArgs());
    }

    private void SendPrivateMessage(CommandContext ctx, IBoulderPlayer target, string message)
    {
        var whisperColor = new RgbaColor(215, 160, 255);
        target.SendMessage($"[PM from {ctx.Sender.Name}]: {message}", whisperColor);
        ctx.Reply($"[PM to {target.Name}]: {message}", whisperColor);
        if (ctx.Player is { } senderPlayer)
        {
            _lastWhisperSender[target.Index] = senderPlayer.Index;
        }
    }

    [Command("me", Permission = "boulder.chat", Description = "Broadcasts an action message.", Usage = "/me <action>", PlayerOnly = true)]
    public void Me(CommandContext ctx)
    {
        if (ctx.Args.Count == 0)
        {
            ctx.ReplyError("Usage: /me <action>");
            return;
        }

        _server.Broadcast($"* {ctx.Player!.Name} {ctx.JoinArgs()}", new RgbaColor(200, 175, 255));
    }

    [Command("motd", Permission = "boulder.motd", Description = "Displays the server Message of the Day.", Usage = "/motd")]
    public void Motd(CommandContext ctx)
    {
        WorldSummary world = _server.GetWorldSummary();
        string msg = string.IsNullOrWhiteSpace(_config.Server.Motd)
            ? $"Welcome to {world.Name} on {_config.Server.Name}!"
            : _config.Server.Motd.Replace("%map%", world.Name, StringComparison.OrdinalIgnoreCase);
        ctx.Reply(msg, RgbaColor.Accent);
    }

    [Command("serverinfo", Permission = "boulder.info", Description = "Displays server status, uptime, and runtime details.", Usage = "/serverinfo")]
    public void ServerInfo(CommandContext ctx)
    {
        WorldSummary world = _server.GetWorldSummary();
        TimeSpan uptime = DateTimeOffset.UtcNow - _startedUtc;
        ctx.ReplyInfo(
            $"Boulder v{_server.Version} ({_server.EngineName}) | World: {world.Name} ({world.Width}x{world.Height}) | " +
            $"Players: {_server.OnlinePlayers.Count}/{_server.MaxPlayers} | Uptime: {uptime:dd\\.hh\\:mm\\:ss}");
    }

    [Command("version", Permission = "boulder.version", Description = "Displays Boulder and .NET runtime version.", Usage = "/version")]
    public void Version(CommandContext ctx) =>
        ctx.ReplyInfo($"Boulder v{_server.Version} | Engine: {_server.EngineName} | .NET {Environment.Version}");

    [Command("playing", Permission = "boulder.who", Description = "Lists currently connected players.", Usage = "/playing")]
    public void Playing(CommandContext ctx)
    {
        IReadOnlyList<IBoulderPlayer> players = _server.OnlinePlayers;
        string list = players.Count == 0 ? "none" : string.Join(", ", players.Select(p => p.Name));
        ctx.ReplyInfo($"Online ({players.Count}/{_server.MaxPlayers}): {list}");
    }

    [Command("pos", Permission = "boulder.tp.pos.self", Description = "Displays your current tile and world coordinates.", Usage = "/pos", PlayerOnly = true)]
    public void Pos(CommandContext ctx)
    {
        IBoulderPlayer player = ctx.Player!;
        ctx.ReplyInfo($"Position: Tile <{player.TileX}, {player.TileY}> | World ({player.PositionX:0.0}, {player.PositionY:0.0})");
    }

    [Command("off", Permission = "boulder.admin.stop", Description = "Saves and shuts down the Boulder server.", Usage = "/off [reason]")]
    public void Off(CommandContext ctx) => ShutdownWithReason(ctx, saveFirst: true, "Server shutting down.");

    [Command("off-nosave", Permission = "boulder.admin.stop", Description = "Shuts down the Boulder server immediately.", Usage = "/off-nosave [reason]")]
    public void OffNoSave(CommandContext ctx) => ShutdownWithReason(ctx, saveFirst: false, "Server shutting down (nosave).");

    private void ShutdownWithReason(CommandContext ctx, bool saveFirst, string fallbackReason)
    {
        string reason = string.Join(' ', ctx.Args).Trim();
        if (reason.Length == 0)
        {
            reason = fallbackReason;
        }

        if (saveFirst)
        {
            ctx.ReplyInfo("Saving world before shutdown...");
        }

        ctx.Sender.SendMessage($"[Boulder] Shutdown requested: {reason}", RgbaColor.Warning);
        _server.RequestShutdown(reason);
    }

    [Command("reload", Permission = "boulder.admin.reload", Description = "Reloads RBAC groups and spatial regions from disk.", Usage = "/reload")]
    public async ValueTask ReloadAsync(CommandContext ctx)
    {
        await Task.WhenAll(
            _permissions.ReloadAsync(ctx.CancellationToken).AsTask(),
            _regions.LoadForWorldAsync(ct: ctx.CancellationToken).AsTask()).ConfigureAwait(false);
        ctx.ReplySuccess($"Reloaded {_permissions.GetGroupNames().Count} RBAC group(s) and spatial regions.");
    }

    [Command("godmode", Aliases = new[] { "god" }, Permission = "boulder.admin.godmode", Description = "Toggles invulnerability for yourself or another player.", Usage = "/godmode [player]")]
    public void Godmode(CommandContext ctx)
    {
        IBoulderPlayer? target = ctx.Args.Count > 0 ? _server.FindPlayerByName(ctx.Args[0]) : ctx.Player;
        if (target is null)
        {
            ctx.ReplyError(ctx.Args.Count > 0 ? $"Player '{ctx.Args[0]}' not found." : "Specify a player from console: /godmode <player>");
            return;
        }

        bool enabled = _godmodePlayers.TryAdd(target.Index, 1);
        if (!enabled)
        {
            _godmodePlayers.TryRemove(target.Index, out _);
        }

        target.SendInfo(enabled ? "Godmode enabled." : "Godmode disabled.");
        if (!ReferenceEquals(target, ctx.Player))
        {
            ctx.ReplySuccess($"{(enabled ? "Enabled" : "Disabled")} godmode for '{target.Name}'.");
        }
    }

    [Command("warp", Permission = "boulder.warp", Description = "Teleports to a warp or manages warps (list|add|del).", Usage = "/warp <name|list|add <name>|del <name>>")]
    public async ValueTask WarpAsync(CommandContext ctx)
    {
        string sub = ctx.ArgOrDefault(0, "list").ToLowerInvariant();
        if (sub == "list")
        {
            IReadOnlyList<string> keys = await _warpStorage.ListKeysAsync(ctx.CancellationToken).ConfigureAwait(false);
            ctx.ReplyInfo(keys.Count == 0 ? "No warps defined." : $"Warps ({keys.Count}): {string.Join(", ", keys.OrderBy(k => k))}");
            return;
        }

        if (sub is "add" or "set")
        {
            if (!ctx.Sender.HasPermission("boulder.admin.warp"))
            {
                ctx.ReplyError("Missing permission 'boulder.admin.warp'.");
                return;
            }
            if (ctx.Player is not { } player || ctx.Args.Count < 2)
            {
                ctx.ReplyError("Usage (in-game): /warp add <name>");
                return;
            }

            string name = ctx.Args[1].Trim().ToLowerInvariant();
            await _warpStorage.SetAsync(name, new WarpPoint(name, player.TileX, player.TileY), ctx.CancellationToken).ConfigureAwait(false);
            ctx.ReplySuccess($"Warp '{name}' set at <{player.TileX}, {player.TileY}>.");
            return;
        }

        if (sub is "del" or "delete" or "remove")
        {
            if (!ctx.Sender.HasPermission("boulder.admin.warp"))
            {
                ctx.ReplyError("Missing permission 'boulder.admin.warp'.");
                return;
            }
            if (ctx.Args.Count < 2)
            {
                ctx.ReplyError("Usage: /warp del <name>");
                return;
            }

            string name = ctx.Args[1].Trim().ToLowerInvariant();
            bool deleted = await _warpStorage.DeleteAsync(name, ctx.CancellationToken).ConfigureAwait(false);
            ctx.ReplySuccess(deleted ? $"Deleted warp '{name}'." : $"Warp '{name}' not found.");
            return;
        }

        if (ctx.Player is not { } caller)
        {
            ctx.ReplyError("Only in-game players can teleport to warps.");
            return;
        }

        string targetName = ctx.Args[0].Trim().ToLowerInvariant();
        WarpPoint? warp = await _warpStorage.GetAsync<WarpPoint>(targetName, ctx.CancellationToken).ConfigureAwait(false);
        if (warp is null)
        {
            ctx.ReplyError($"Warp '{targetName}' not found.");
            return;
        }

        caller.Teleport(warp.TileX, warp.TileY);
        ctx.ReplySuccess($"Warped to '{warp.Name}' (<{warp.TileX}, {warp.TileY}>).");
    }
}
