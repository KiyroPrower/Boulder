using System.Collections.Concurrent;
using Boulder.Core.Configuration;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Core.Security;
using Boulder.Core.Ssc;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Models;
using Boulder.Sdk.Services;
using Boulder.Storage.Models;
using Boulder.Storage.Repositories;

namespace Boulder.Core.Commands;

/// <summary>
/// Built-in core command suite for Boulder (auth, RBAC, bans, spatial regions, hot-reload plugins, profiler, SSC).
/// </summary>
public sealed class BuiltInCommands
{
    private readonly IBoulderServer _server;
    private readonly BoulderConfig _config;
    private readonly ICommandRegistry _commands;
    private readonly AccountRepository _accounts;
    private readonly GroupRepository _groups;
    private readonly BanRepository _bans;
    private readonly PermissionService _permissions;
    private readonly IRegionService _regions;
    private readonly PluginManager _plugins;
    private readonly TickProfiler _profiler;
    private readonly SscService _ssc;
    private readonly ConcurrentDictionary<int, (int RequesterIndex, DateTimeOffset ExpiresUtc)> _tpaRequests = new();

    public BuiltInCommands(
        IBoulderServer server,
        BoulderConfig config,
        ICommandRegistry commands,
        AccountRepository accounts,
        GroupRepository groups,
        BanRepository bans,
        PermissionService permissions,
        IRegionService regions,
        PluginManager plugins,
        TickProfiler profiler,
        SscService ssc)
    {
        _server = server;
        _config = config;
        _commands = commands;
        _accounts = accounts;
        _groups = groups;
        _bans = bans;
        _permissions = permissions;
        _regions = regions;
        _plugins = plugins;
        _profiler = profiler;
        _ssc = ssc;
    }

    [Command("help", Aliases = new[] { "h", "?" }, Permission = "boulder.help", Description = "Lists available commands.", Usage = "/help [filter]")]
    public void Help(CommandContext ctx)
    {
        string filter = ctx.ArgOrDefault(0).ToLowerInvariant();
        var allowed = _commands.GetAllCommands()
            .Where(c => string.IsNullOrEmpty(c.Permission) || ctx.Sender.HasPermission(c.Permission))
            .Where(c => string.IsNullOrEmpty(filter) || c.Name.Contains(filter) || c.Description.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        ctx.Reply($"=== Boulder Commands ({allowed.Length}) ===", RgbaColor.Accent);
        foreach (RegisteredCommandInfo cmd in allowed)
        {
            ctx.ReplyInfo($"  {cmd.Usage} — {cmd.Description}");
        }
    }

    [Command("status", Aliases = new[] { "boulder", "bstatus", "info" }, Permission = "boulder.status", Description = "Shows Boulder status or reloads boulder.json (/boulder reload).", Usage = "/boulder [reload]")]
    public async ValueTask StatusAsync(CommandContext ctx)
    {
        if (ctx.ArgOrDefault(0).Equals("reload", StringComparison.OrdinalIgnoreCase))
        {
            if (!ctx.Sender.HasPermission("boulder.admin.reload"))
            {
                ctx.ReplyError("Missing permission 'boulder.admin.reload'.");
                return;
            }

            bool ok = await _server.ReloadConfigAsync(ctx.CancellationToken).ConfigureAwait(false);
            if (ok) ctx.ReplySuccess("Reloaded boulder.json successfully.");
            else ctx.ReplyError("Failed to reload boulder.json.");
            return;
        }

        ServerMetricsSnapshot m = _server.GetMetricsSnapshot();
        WorldSummary w = _server.GetWorldSummary();
        int nativeCount = _plugins.GetLoadedPlugins().Count;

        ctx.Reply($"=== Boulder v{_server.Version} ({_server.EngineName}) ===", RgbaColor.Accent);
        ctx.ReplyInfo($"World: {w.Name} ({w.Width}x{w.Height}, {(w.IsHardmode ? "Hardmode" : "Pre-HM")}) | Players: {m.OnlinePlayers}/{m.MaxPlayers}");
        ctx.ReplyInfo($"TPS: {m.CurrentTps:0.0} | Tick Avg/P50/P95/P99/Max: {m.AverageTickMs:0.00}/{m.P50TickMs:0.00}/{m.P95TickMs:0.00}/{m.P99TickMs:0.00}/{m.MaxTickMs:0.00} ms");
        ctx.ReplyInfo($"Memory: {m.WorkingSetMb:0.0} MB (GC {m.GcHeapMb:0.0} MB) | Packets: {m.TotalInboundPackets} in / {m.TotalDroppedPackets} dropped");
        ctx.ReplyInfo($"Plugins: {nativeCount} native hot-reloadable");
    }

    [Command("tps", Permission = "boulder.tps", Description = "Displays 60 TPS health and frame latency.", Usage = "/tps")]
    public void Tps(CommandContext ctx)
    {
        ServerMetricsSnapshot m = _server.GetMetricsSnapshot();
        RgbaColor color = m.CurrentTps >= 58 ? RgbaColor.Success : m.CurrentTps >= 45 ? RgbaColor.Warning : RgbaColor.Error;
        ctx.Reply($"TPS: {m.CurrentTps:0.00}/60 | Avg: {m.AverageTickMs:0.00}ms | P50: {m.P50TickMs:0.00}ms | P95: {m.P95TickMs:0.00}ms | P99: {m.P99TickMs:0.00}ms | Max: {m.MaxTickMs:0.00}ms | Uptime: {m.Uptime:hh\\:mm\\:ss}", color);
    }

    [Command("profiler", Aliases = new[] { "prof" }, Permission = "boulder.admin.profiler", Description = "Inspects per-plugin and subsystem execution times.", Usage = "/profiler [reset]")]
    public void Profiler(CommandContext ctx)
    {
        if (ctx.ArgOrDefault(0).Equals("reset", StringComparison.OrdinalIgnoreCase))
        {
            _profiler.ResetSubsystemTimings();
            ctx.ReplySuccess("Profiler subsystem timings reset.");
            return;
        }

        ServerMetricsSnapshot m = _server.GetMetricsSnapshot();
        ctx.Reply($"=== Boulder 60 TPS Profiler (Top {Math.Min(10, m.SubsystemTimings.Count)} Subsystems) ===", RgbaColor.Accent);
        if (m.SubsystemTimings.Count == 0)
        {
            ctx.ReplyInfo("No subsystem samples recorded yet.");
            return;
        }

        foreach (SubsystemTiming t in m.SubsystemTimings.Take(10))
        {
            ctx.ReplyInfo($"  {t.Name,-28} calls={t.Invocations,-8} total={t.TotalMs,7:0.00}ms avg={t.AvgMs,6:0.000}ms max={t.MaxMs,6:0.000}ms");
        }
    }

    [Command("who", Aliases = new[] { "players", "online" }, Permission = "boulder.who", Description = "Lists currently connected players.", Usage = "/who")]
    public void Who(CommandContext ctx)
    {
        IReadOnlyList<IBoulderPlayer> players = _server.OnlinePlayers;
        if (players.Count == 0)
        {
            ctx.ReplyInfo($"Online (0/{_server.MaxPlayers}): No players connected.");
            return;
        }

        string list = string.Join(", ", players.Select(p => $"{p.Name}[{p.GroupName}]"));
        ctx.ReplyInfo($"Online ({players.Count}/{_server.MaxPlayers}): {list}");
    }

    [Command("plugins", Aliases = new[] { "bplugins", "pl" }, Permission = "boulder.admin.plugins", Description = "Lists, inspects, loads, unloads, or hot-reloads Boulder plugins.", Usage = "/bplugins [list|diag|info <id>|reload <id>|unload <id>|load <file.dll>]")]
    public async ValueTask PluginsAsync(CommandContext ctx)
    {
        string action = ctx.ArgOrDefault(0, "list").ToLowerInvariant();
        switch (action)
        {
            case "list":
                IReadOnlyList<LoadedPluginInfo> all = _plugins.GetLoadedPlugins();
                ctx.Reply($"=== Boulder Native Hot-Reload Plugins ({all.Count}) ===", RgbaColor.Accent);
                foreach (LoadedPluginInfo p in all)
                {
                    ctx.ReplyInfo($"  {p.Id} — {p.Name} v{p.Version} by {p.Author} [{p.State}, reloads: {p.ReloadCount}]");
                }
                break;

            case "diag":
            case "diagnostics":
                IReadOnlyList<PluginDiagnostic> diags = _plugins.GetDiagnostics();
                ctx.Reply($"=== Plugin Lifecycle Diagnostics ({diags.Count}) ===", RgbaColor.Accent);
                foreach (PluginDiagnostic d in diags)
                {
                    string err = string.IsNullOrEmpty(d.ErrorMessage) ? "" : $" | ERROR: {d.ErrorMessage}";
                    ctx.ReplyInfo($"  {d.Id} v{d.Version} [{d.State}] deps=[{string.Join(',', d.Dependencies)}] reloads={d.ReloadCount}{err}");
                }
                break;

            case "info":
                string infoId = ctx.ArgOrDefault(1);
                PluginDiagnostic? diag = _plugins.GetDiagnostics()
                    .FirstOrDefault(d => string.Equals(d.Id, infoId, StringComparison.OrdinalIgnoreCase));
                if (diag is null)
                {
                    ctx.ReplyError($"Plugin '{infoId}' not found.");
                    return;
                }

                ctx.Reply($"=== Plugin Info: {diag.Name} ({diag.Id}) ===", RgbaColor.Accent);
                ctx.ReplyInfo($"  Version: {diag.Version} | State: {diag.State} | Reloads: {diag.ReloadCount}");
                ctx.ReplyInfo($"  Dependencies: {(diag.Dependencies.Count > 0 ? string.Join(", ", diag.Dependencies) : "none")}");
                ctx.ReplyInfo($"  Assembly: {diag.AssemblyPath}");
                if (!string.IsNullOrEmpty(diag.ErrorMessage)) ctx.ReplyError($"  Error: {diag.ErrorMessage}");
                break;

            case "reload":
                string reloadId = ctx.ArgOrDefault(1);
                if (string.IsNullOrWhiteSpace(reloadId))
                {
                    ctx.ReplyError("Usage: /plugins reload <pluginId>");
                    return;
                }

                var reloadResult = await _plugins.HotReloadPluginAsync(reloadId, ctx.CancellationToken).ConfigureAwait(false);
                if (reloadResult.Success)
                {
                    ctx.ReplySuccess(reloadResult.Message);
                }
                else
                {
                    ctx.ReplyError(reloadResult.Message);
                }
                break;

            case "unload":
                string unloadId = ctx.ArgOrDefault(1);
                if (string.IsNullOrWhiteSpace(unloadId))
                {
                    ctx.ReplyError("Usage: /plugins unload <pluginId>");
                    return;
                }

                var unloadResult = await _plugins.UnloadPluginAsync(unloadId, ctx.CancellationToken).ConfigureAwait(false);
                if (unloadResult.Success)
                {
                    ctx.ReplySuccess(unloadResult.Message);
                }
                else
                {
                    ctx.ReplyError(unloadResult.Message);
                }
                break;

            case "load":
                string file = ctx.ArgOrDefault(1);
                if (string.IsNullOrWhiteSpace(file))
                {
                    ctx.ReplyError("Usage: /plugins load <filename.dll>");
                    return;
                }

                string path = Path.IsPathRooted(file) ? file : Path.Combine(_plugins.PluginsDirectory, file);
                LoadedPluginInfo? loaded = await _plugins.LoadPluginAsync(path, ctx.CancellationToken).ConfigureAwait(false);
                if (loaded is not null)
                {
                    ctx.ReplySuccess($"Loaded plugin '{loaded.Name}' ({loaded.Id}) v{loaded.Version}.");
                }
                else
                {
                    ctx.ReplyError($"No IBoulderPlugin implementation found in '{file}'.");
                }
                break;

            default:
                ctx.ReplyError("Usage: /plugins [list|reload <id>|unload <id>|load <file.dll>]");
                break;
        }
    }

    [Command("register", Permission = "boulder.account.register", Description = "Creates a new account with PBKDF2-SHA512 protection.", Usage = "/register <password>", PlayerOnly = true)]
    public async ValueTask RegisterAsync(CommandContext ctx)
    {
        IBoulderPlayer player = ctx.Player!;
        string password = ctx.ArgOrDefault(0);
        if (password.Length < _config.Security.MinPasswordLength)
        {
            ctx.ReplyError($"Password must be at least {_config.Security.MinPasswordLength} characters.");
            return;
        }

        AccountRecord? existing = await _accounts.GetByUsernameAsync(player.Name, ctx.CancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            ctx.ReplyError("An account with your name already exists. Use /login <password>.");
            return;
        }

        int existingCount = await _accounts.CountAsync(ctx.CancellationToken).ConfigureAwait(false);
        string assignedGroup = existingCount == 0 ? "owner" : _config.Security.DefaultRegisteredGroup;
        string hash = PasswordHasher.Hash(password);

        AccountRecord created = await _accounts.CreateAsync(
            player.Name,
            hash,
            assignedGroup,
            player.IpAddress,
            player.ClientUuid,
            ctx.CancellationToken).ConfigureAwait(false);

        player.SetAuthentication(created.Id, created.Username, created.GroupName);
        ctx.ReplySuccess($"Registered and logged in as '{created.Username}' (group: {created.GroupName}).");
    }

    [Command("login", Permission = "boulder.account.login", Description = "Authenticates into your account.", Usage = "/login <password> [username]", PlayerOnly = true)]
    public async ValueTask LoginAsync(CommandContext ctx)
    {
        IBoulderPlayer player = ctx.Player!;
        string password = ctx.ArgOrDefault(0);
        string username = ctx.Args.Count >= 2 ? ctx.Args[1] : player.Name;

        if (string.IsNullOrEmpty(password))
        {
            ctx.ReplyError("Usage: /login <password> [username]");
            return;
        }

        AccountRecord? account = await _accounts.GetByUsernameAsync(username, ctx.CancellationToken).ConfigureAwait(false);
        if (account is null || !PasswordHasher.Verify(password, account.PasswordHash))
        {
            ctx.ReplyError("Invalid username or password.");
            return;
        }

        await _accounts.TouchLoginAsync(account.Id, player.IpAddress, player.ClientUuid, ctx.CancellationToken).ConfigureAwait(false);
        player.SetAuthentication(account.Id, account.Username, account.GroupName);

        if (_ssc.IsEnabled)
        {
            string worldName = _server.GetWorldSummary().Name;
            await _ssc.LoadAndApplyAsync(player, worldName, ctx.CancellationToken).ConfigureAwait(false);
        }

        ctx.ReplySuccess($"Authenticated as '{account.Username}' (group: {account.GroupName}).");
    }

    [Command("kick", Permission = "boulder.kick", Description = "Disconnects a player with a reason.", Usage = "/kick <player> [reason]")]
    public void Kick(CommandContext ctx)
    {
        string targetName = ctx.ArgOrDefault(0);
        if (string.IsNullOrWhiteSpace(targetName))
        {
            ctx.ReplyError("Usage: /kick <player> [reason]");
            return;
        }

        IBoulderPlayer? target = _server.FindPlayerByName(targetName);
        if (target is null)
        {
            ctx.ReplyError($"Player '{targetName}' not found.");
            return;
        }

        string reason = ctx.Args.Count > 1 ? ctx.JoinArgs(1) : "Kicked by administrator.";
        target.Kick(reason);
        ctx.ReplySuccess($"Kicked '{target.Name}': {reason}");
    }

    [Command("ban", Permission = "boulder.ban", Description = "Bans a player permanently or temporarily (e.g., 30m, 2h, 7d).", Usage = "/ban <player> [duration|perm] [reason]")]
    public async ValueTask BanAsync(CommandContext ctx)
    {
        string targetName = ctx.ArgOrDefault(0);
        if (string.IsNullOrWhiteSpace(targetName))
        {
            ctx.ReplyError("Usage: /ban <player> [duration|perm] [reason]");
            return;
        }

        TimeSpan? duration = null;
        int reasonStart = 1;
        if (ctx.Args.Count >= 2 && TryParseDuration(ctx.Args[1], out TimeSpan? parsed))
        {
            duration = parsed;
            reasonStart = 2;
        }

        string reason = ctx.Args.Count > reasonStart ? ctx.JoinArgs(reasonStart) : "Banned by administrator.";
        IBoulderPlayer? online = _server.FindPlayerByName(targetName);

        BanRecord ban = await _bans.AddBanAsync(
            online?.Name ?? targetName,
            online?.IpAddress ?? string.Empty,
            online?.ClientUuid ?? string.Empty,
            reason,
            ctx.Sender.Name,
            duration,
            ctx.CancellationToken).ConfigureAwait(false);

        online?.Kick($"Banned: {ban.Reason}");
        string exp = ban.ExpiresAtUtc.HasValue ? $"until {ban.ExpiresAtUtc:u}" : "permanently";
        ctx.ReplySuccess($"Banned '{ban.TargetName}' {exp} (ID #{ban.Id}).");
    }

    [Command("unban", Permission = "boulder.ban", Description = "Revokes active bans matching a player name, IP, or UUID.", Usage = "/unban <name|ip|uuid>")]
    public async ValueTask UnbanAsync(CommandContext ctx)
    {
        string target = ctx.ArgOrDefault(0);
        if (string.IsNullOrWhiteSpace(target))
        {
            ctx.ReplyError("Usage: /unban <name|ip|uuid>");
            return;
        }

        int revoked = await _bans.RevokeByTargetAsync(target, ctx.CancellationToken).ConfigureAwait(false);
        ctx.ReplySuccess(revoked > 0 ? $"Revoked {revoked} active ban(s) for '{target}'." : $"No active bans found for '{target}'.");
    }

    [Command("group", Permission = "boulder.admin.group", Description = "Manages RBAC groups and permissions.", Usage = "/group <list|addperm|delperm> ...")]
    public async ValueTask GroupAsync(CommandContext ctx)
    {
        string sub = ctx.ArgOrDefault(0, "list").ToLowerInvariant();
        switch (sub)
        {
            case "list":
                ctx.ReplyInfo($"RBAC Groups: {string.Join(", ", _permissions.GetGroupNames())}");
                break;

            case "addperm":
            case "delperm":
                if (ctx.Args.Count < 3)
                {
                    ctx.ReplyError($"Usage: /group {sub} <groupName> <permission>");
                    return;
                }

                string groupName = ctx.Args[1];
                string perm = ctx.Args[2].Trim();
                GroupRecord? existing = _permissions.GetGroup(groupName);
                if (existing is null)
                {
                    ctx.ReplyError($"Group '{groupName}' does not exist.");
                    return;
                }

                var list = existing.Permissions.ToList();
                if (sub == "addperm")
                {
                    if (!list.Contains(perm, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(perm);
                    }
                }
                else
                {
                    list.RemoveAll(p => string.Equals(p, perm, StringComparison.OrdinalIgnoreCase));
                }

                await _groups.UpsertAsync(existing with { Permissions = list }, ctx.CancellationToken).ConfigureAwait(false);
                await _permissions.ReloadAsync(ctx.CancellationToken).ConfigureAwait(false);
                ctx.ReplySuccess($"Updated group '{existing.Name}' ({sub}: {perm}).");
                break;

            default:
                ctx.ReplyError("Usage: /group <list|addperm|delperm> ...");
                break;
        }
    }

    [Command("user", Permission = "boulder.admin.user", Description = "Assigns a user account to an RBAC group.", Usage = "/user setgroup <username> <group>")]
    public async ValueTask UserAsync(CommandContext ctx)
    {
        if (ctx.Args.Count < 3 || !ctx.Args[0].Equals("setgroup", StringComparison.OrdinalIgnoreCase))
        {
            ctx.ReplyError("Usage: /user setgroup <username> <group>");
            return;
        }

        string username = ctx.Args[1];
        string group = ctx.Args[2];
        if (_permissions.GetGroup(group) is null)
        {
            ctx.ReplyError($"Group '{group}' does not exist.");
            return;
        }

        bool updated = await _accounts.SetGroupAsync(username, group, ctx.CancellationToken).ConfigureAwait(false);
        if (!updated)
        {
            ctx.ReplyError($"Account '{username}' not found.");
            return;
        }

        IBoulderPlayer? online = _server.FindPlayerByName(username);
        online?.SetGroup(group);
        ctx.ReplySuccess($"Assigned '{username}' to group '{group}'.");
    }

    [Command("region", Aliases = new[] { "bregion", "rg" }, Permission = "boulder.region.manage", Description = "Manages O(1) spatial regions.", Usage = "/bregion <list|define <name> <x1> <y1> <x2> <y2> [priority]|delete <name>|allow <name> <user>|flag <name> <key> <value>>")]
    public async ValueTask RegionAsync(CommandContext ctx)
    {
        string sub = ctx.ArgOrDefault(0, "list").ToLowerInvariant();
        switch (sub)
        {
            case "list":
                IReadOnlyList<RegionModel> all = _regions.GetAll();
                ctx.Reply($"=== Spatial Regions ({all.Count}) ===", RgbaColor.Accent);
                foreach (RegionModel r in all)
                {
                    ctx.ReplyInfo($"  {r.Name} [{r.MinX},{r.MinY}..{r.MaxX},{r.MaxY}] prio={r.Priority} owner={r.OwnerAccount}");
                }
                break;

            case "define":
                if (ctx.Args.Count < 6 ||
                    !int.TryParse(ctx.Args[2], out int x1) ||
                    !int.TryParse(ctx.Args[3], out int y1) ||
                    !int.TryParse(ctx.Args[4], out int x2) ||
                    !int.TryParse(ctx.Args[5], out int y2))
                {
                    ctx.ReplyError("Usage: /region define <name> <x1> <y1> <x2> <y2> [priority]");
                    return;
                }

                int prio = ctx.Args.Count >= 7 && int.TryParse(ctx.Args[6], out int p) ? p : 0;
                RegionModel created = await _regions.DefineAsync(
                    ctx.Args[1],
                    _server.GetWorldSummary().Name,
                    x1, y1, x2, y2,
                    ctx.Player?.AccountName ?? ctx.Sender.Name,
                    prio,
                    ctx.CancellationToken).ConfigureAwait(false);
                ctx.ReplySuccess($"Defined region '{created.Name}' ({created.MinX},{created.MinY} -> {created.MaxX},{created.MaxY}, priority {created.Priority}).");
                break;

            case "delete":
                if (ctx.Args.Count < 2)
                {
                    ctx.ReplyError("Usage: /region delete <name>");
                    return;
                }

                bool removed = await _regions.DeleteAsync(ctx.Args[1], ctx.CancellationToken).ConfigureAwait(false);
                ctx.ReplySuccess(removed ? $"Deleted region '{ctx.Args[1]}'." : $"Region '{ctx.Args[1]}' not found.");
                break;

            case "allow":
                if (ctx.Args.Count < 3)
                {
                    ctx.ReplyError("Usage: /region allow <regionName> <accountName>");
                    return;
                }

                bool added = await _regions.AddMemberAsync(ctx.Args[1], ctx.Args[2], ctx.CancellationToken).ConfigureAwait(false);
                ctx.ReplySuccess(added ? $"Added '{ctx.Args[2]}' to region '{ctx.Args[1]}'." : $"Region '{ctx.Args[1]}' not found.");
                break;

            case "flag":
                if (ctx.Args.Count < 4)
                {
                    ctx.ReplyError("Usage: /region flag <regionName> <key> <value>");
                    return;
                }

                bool flagged = await _regions.SetFlagAsync(ctx.Args[1], ctx.Args[2], ctx.Args[3], ctx.CancellationToken).ConfigureAwait(false);
                ctx.ReplySuccess(flagged ? $"Set flag '{ctx.Args[2]}={ctx.Args[3]}' on '{ctx.Args[1]}'." : $"Region '{ctx.Args[1]}' not found.");
                break;

            default:
                ctx.ReplyError("Usage: /region <list|define|delete|allow|flag>");
                break;
        }
    }

    [Command("ssc", Permission = "boulder.admin.ssc", Description = "Manages Server-Side Character snapshots and rollbacks.", Usage = "/ssc <versions <account>|rollback <account> <version>>")]
    public async ValueTask SscAsync(CommandContext ctx)
    {
        if (!_ssc.IsEnabled)
        {
            ctx.ReplyWarning("SSC is currently disabled in boulder.json (Ssc.Enabled = false).");
            return;
        }

        string sub = ctx.ArgOrDefault(0).ToLowerInvariant();
        string world = _server.GetWorldSummary().Name;

        if (sub == "versions" && ctx.Args.Count >= 2)
        {
            AccountRecord? acc = await _accounts.GetByUsernameAsync(ctx.Args[1], ctx.CancellationToken).ConfigureAwait(false);
            if (acc is null)
            {
                ctx.ReplyError($"Account '{ctx.Args[1]}' not found.");
                return;
            }

            IReadOnlyList<int> vers = await _ssc.GetVersionsAsync(acc.Id, world, ctx.CancellationToken).ConfigureAwait(false);
            ctx.ReplyInfo($"SSC Snapshots for '{acc.Username}' on '{world}': {(vers.Count > 0 ? string.Join(", ", vers.Select(v => $"v{v}")) : "none")}");
            return;
        }

        if (sub == "rollback" && ctx.Args.Count >= 3 && int.TryParse(ctx.Args[2], out int targetVer))
        {
            AccountRecord? acc = await _accounts.GetByUsernameAsync(ctx.Args[1], ctx.CancellationToken).ConfigureAwait(false);
            if (acc is null)
            {
                ctx.ReplyError($"Account '{ctx.Args[1]}' not found.");
                return;
            }

            IBoulderPlayer? online = _server.FindPlayerByName(acc.Username);
            SscCharacterSnapshot? restored = await _ssc.RollbackAsync(online, acc.Id, world, targetVer, ctx.CancellationToken).ConfigureAwait(false);
            if (restored is null)
            {
                ctx.ReplyError($"Snapshot v{targetVer} not found for '{acc.Username}'.");
                return;
            }

            ctx.ReplySuccess($"Rolled back '{acc.Username}' to v{targetVer} (saved as new v{restored.Version}).");
            return;
        }

        ctx.ReplyError("Usage: /ssc <versions <account>|rollback <account> <version>>");
    }

    [Command("broadcast", Aliases = new[] { "bc", "say" }, Permission = "boulder.admin.broadcast", Description = "Broadcasts a message to all players.", Usage = "/broadcast <message>")]
    public void Broadcast(CommandContext ctx)
    {
        string msg = ctx.JoinArgs();
        if (string.IsNullOrWhiteSpace(msg))
        {
            ctx.ReplyError("Usage: /broadcast <message>");
            return;
        }

        _server.Broadcast($"[Server] {msg}", RgbaColor.Warning);
        ctx.ReplySuccess("Broadcast sent.");
    }

    [Command("save", Permission = "boulder.admin.save", Description = "Saves the world asynchronously.", Usage = "/save")]
    public async ValueTask SaveAsync(CommandContext ctx)
    {
        ctx.ReplyInfo("Saving world...");
        await _server.SaveWorldAsync(ctx.CancellationToken).ConfigureAwait(false);
        ctx.ReplySuccess("World saved successfully.");
    }

    [Command("stop", Aliases = new[] { "exit", "shutdown" }, Permission = "boulder.admin.stop", Description = "Gracefully shuts down the Boulder server.", Usage = "/stop [reason]")]
    public void Stop(CommandContext ctx)
    {
        string reason = ctx.Args.Count > 0 ? ctx.JoinArgs() : "Server shutting down.";
        ctx.ReplyWarning($"Initiating graceful shutdown: {reason}");
        _server.RequestShutdown(reason);
    }

    [Command("spawn", Permission = "boulder.tp.spawn", Description = "Teleports you to the world spawn point.", Usage = "/spawn", PlayerOnly = true)]
    public void Spawn(CommandContext ctx)
    {
        IBoulderPlayer player = ctx.Player!;
        WorldSummary world = _server.GetWorldSummary();
        player.Teleport(world.SpawnX, world.SpawnY);
        ctx.ReplySuccess($"Teleported to world spawn (<{world.SpawnX}, {world.SpawnY}>).");
    }

    [Command("tp", Permission = "boulder.tp.self", Description = "Teleports you to another player, or one player to another.", Usage = "/tp <player> [target]")]
    public void TeleportCommand(CommandContext ctx)
    {
        if (ctx.Args.Count == 0 || ctx.Args.Count > 2)
        {
            ctx.ReplyError("Usage: /tp <player> [target]");
            return;
        }

        if (ctx.Args.Count == 1)
        {
            if (ctx.Player is null)
            {
                ctx.ReplyError("Console usage: /tp <player> <target>");
                return;
            }

            IBoulderPlayer? dest = _server.FindPlayerByName(ctx.Args[0]);
            if (dest is null)
            {
                ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
                return;
            }

            ctx.Player.Teleport(dest.TileX, dest.TileY);
            ctx.ReplySuccess($"Teleported to '{dest.Name}'.");
            return;
        }

        if (!ctx.Sender.HasPermission("boulder.tp.others"))
        {
            ctx.ReplyError("Missing permission 'boulder.tp.others' to teleport other players.");
            return;
        }

        IBoulderPlayer? source = _server.FindPlayerByName(ctx.Args[0]);
        IBoulderPlayer? target = _server.FindPlayerByName(ctx.Args[1]);
        if (source is null || target is null)
        {
            ctx.ReplyError("One or both specified players were not found.");
            return;
        }

        source.Teleport(target.TileX, target.TileY);
        ctx.ReplySuccess($"Teleported '{source.Name}' to '{target.Name}'.");
    }

    [Command("tpa", Permission = "boulder.tp.tpa", Description = "Sends a teleport request to another player.", Usage = "/tpa <player>", PlayerOnly = true)]
    public void TeleportAsk(CommandContext ctx)
    {
        IBoulderPlayer requester = ctx.Player!;
        if (ctx.Args.Count != 1)
        {
            ctx.ReplyError("Usage: /tpa <player>");
            return;
        }

        IBoulderPlayer? target = _server.FindPlayerByName(ctx.Args[0]);
        if (target is null || !target.IsConnected)
        {
            ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
            return;
        }

        if (target.Index == requester.Index)
        {
            ctx.ReplyError("You cannot send a teleport request to yourself.");
            return;
        }

        _tpaRequests[target.Index] = (requester.Index, DateTimeOffset.UtcNow.AddSeconds(60));
        ctx.ReplySuccess($"Teleport request sent to '{target.Name}' (expires in 60s).");
        target.SendInfo($"'{requester.Name}' wants to teleport to you. Type /tpaccept to accept or /tpdeny to decline.");
    }

    [Command("tpaccept", Aliases = new[] { "tpyes" }, Permission = "boulder.tp.tpa", Description = "Accepts a pending /tpa request.", Usage = "/tpaccept", PlayerOnly = true)]
    public void TeleportAccept(CommandContext ctx)
    {
        IBoulderPlayer target = ctx.Player!;
        if (!_tpaRequests.TryRemove(target.Index, out var req) || req.ExpiresUtc < DateTimeOffset.UtcNow)
        {
            ctx.ReplyError("You have no pending teleport requests.");
            return;
        }

        IBoulderPlayer? requester = _server.GetPlayer(req.RequesterIndex);
        if (requester is null || !requester.IsConnected)
        {
            ctx.ReplyError("The requesting player is no longer online.");
            return;
        }

        requester.Teleport(target.TileX, target.TileY);
        requester.SendSuccess($"'{target.Name}' accepted your teleport request.");
        ctx.ReplySuccess($"Accepted teleport request from '{requester.Name}'.");
    }

    [Command("tpdeny", Aliases = new[] { "tpno" }, Permission = "boulder.tp.tpa", Description = "Declines a pending /tpa request.", Usage = "/tpdeny", PlayerOnly = true)]
    public void TeleportDeny(CommandContext ctx)
    {
        IBoulderPlayer target = ctx.Player!;
        if (!_tpaRequests.TryRemove(target.Index, out var req) || req.ExpiresUtc < DateTimeOffset.UtcNow)
        {
            ctx.ReplyError("You have no pending teleport requests.");
            return;
        }

        IBoulderPlayer? requester = _server.GetPlayer(req.RequesterIndex);
        requester?.SendWarning($"'{target.Name}' declined your teleport request.");
        ctx.ReplyInfo("Teleport request declined.");
    }

    private static bool TryParseDuration(string token, out TimeSpan? duration)
    {
        if (token.Equals("perm", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("permanent", StringComparison.OrdinalIgnoreCase))
        {
            duration = null;
            return true;
        }

        if (token.Length >= 2 && int.TryParse(token[..^1], out int amount) && amount > 0)
        {
            char unit = char.ToLowerInvariant(token[^1]);
            duration = unit switch
            {
                'm' => TimeSpan.FromMinutes(amount),
                'h' => TimeSpan.FromHours(amount),
                'd' => TimeSpan.FromDays(amount),
                _ => null
            };
            return duration.HasValue;
        }

        duration = null;
        return false;
    }
}
