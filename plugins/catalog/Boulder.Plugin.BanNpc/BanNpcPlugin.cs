using System.Collections.Concurrent;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.BanNpc;

public sealed class BanNpcPlugin : BoulderPluginBase
{
    private readonly Lock _configLock = new();
    private readonly ConcurrentDictionary<int, byte> _bannedIds = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private BanNpcConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.bannpc",
        "BanNpc",
        new Version(1, 0, 0, 8),
        "Patrikk, GK",
        "Prevents configured NPC types from spawning or transforming into banned NPCs.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();
        _config = context.LoadConfig<BanNpcConfig>();
        RebuildBannedLookup();

        context.Subscribe<NpcSpawnAttemptEvent>(OnNpcSpawnAttempt, EventPriority.High);
        context.Subscribe<NpcSpawnEvent>(OnNpcSpawn, EventPriority.High);
        context.Subscribe<NpcAiUpdateEvent>(OnNpcAiUpdate, EventPriority.High);
        context.RegisterCommands(this);

        context.Logger.LogInformation("BanNpc enabled with {Count} blocked NPC ID(s).", _bannedIds.Count);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _bannedIds.Clear();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "bm",
        Permission = "bannpc.use",
        Description = "Manage the blocked NPC spawn list.",
        Usage = "/bm <add|del|list|clear> [name or ID]")]
    public void BanCommand(CommandContext ctx)
    {
        if (ctx.Args.Count == 0)
        {
            ShowUsage(ctx);
            return;
        }

        string action = ctx.Args[0].ToLowerInvariant();
        switch (action)
        {
            case "list":
                HandleList(ctx);
                break;
            case "clear":
                HandleClear(ctx);
                break;
            case "add":
                ModifyBanList(ctx, add: true);
                break;
            case "del":
            case "delete":
            case "remove":
                ModifyBanList(ctx, add: false);
                break;
            default:
                ShowUsage(ctx);
                break;
        }
    }

    private void HandleList(CommandContext ctx)
    {
        int[] ids;
        lock (_configLock)
        {
            ids = _config.BanNpcs.OrderBy(id => id).ToArray();
        }

        if (ids.Length == 0)
        {
            ctx.ReplyInfo("The current NPC block list is empty.");
            return;
        }

        string formatted = string.Join(", ", ids.Select(NpcCatalogLookup.FormatNpc));
        ctx.ReplyInfo($"Blocked NPCs ({ids.Length}): {formatted}");
    }

    private void HandleClear(CommandContext ctx)
    {
        int cleared;
        lock (_configLock)
        {
            cleared = _config.BanNpcs.Count;
            if (cleared == 0)
            {
                ctx.ReplyInfo("The NPC block list is already empty.");
                return;
            }

            _config.BanNpcs.Clear();
            _bannedIds.Clear();
            _context?.SaveConfig(_config);
        }

        ctx.ReplySuccess($"Cleared {cleared} NPC ID(s) from the block list.");
    }

    private void ModifyBanList(CommandContext ctx, bool add)
    {
        if (!TryResolveTargetNpc(ctx, out NpcMatch match))
        {
            return;
        }

        lock (_configLock)
        {
            bool changed = add ? _config.BanNpcs.Add(match.NetId) : _config.BanNpcs.Remove(match.NetId);
            if (!changed)
            {
                string state = add ? "already in" : "not in";
                ctx.ReplyError($"NPC {match.DisplayName} ({match.NetId}) is {state} the block list.");
                return;
            }

            if (add)
            {
                _bannedIds[match.NetId] = 0;
            }
            else
            {
                _bannedIds.TryRemove(match.NetId, out _);
            }

            _context?.SaveConfig(_config);
        }

        string verb = add ? "Added" : "Removed";
        string prep = add ? "to" : "from";
        ctx.ReplySuccess($"{verb} {match.DisplayName} ({match.NetId}) {prep} the block list.");
    }

    private static bool TryResolveTargetNpc(CommandContext ctx, out NpcMatch match)
    {
        match = default;
        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Invalid syntax: /bm <add|del> <name or ID>");
            return false;
        }

        string query = ctx.JoinArgs(1);
        IReadOnlyList<NpcMatch> matches = NpcCatalogLookup.ResolveByIdOrName(query);
        if (matches.Count == 0)
        {
            ctx.ReplyError($"Invalid NPC: '{query}'.");
            return false;
        }

        if (matches.Count > 1)
        {
            string preview = string.Join(", ", matches.Take(8).Select(m => $"{m.DisplayName} ({m.NetId})"));
            string suffix = matches.Count > 8 ? $" (+{matches.Count - 8} more)" : string.Empty;
            ctx.ReplyError($"Multiple NPCs matched '{query}': {preview}{suffix}. Specify the exact name or numeric ID.");
            return false;
        }

        match = matches[0];
        return true;
    }

    private static void ShowUsage(CommandContext ctx)
    {
        ctx.ReplyInfo("Usage: /bm <list|clear|add|del> [name or ID]");
        ctx.ReplyInfo("  /bm list - View blocked NPCs");
        ctx.ReplyInfo("  /bm clear - Clear all blocked NPCs");
        ctx.ReplyInfo("  /bm add <name or ID> - Block an NPC from spawning");
        ctx.ReplyInfo("  /bm del <name or ID> - Unblock an NPC");
    }

    private void OnNpcSpawnAttempt(NpcSpawnAttemptEvent e)
    {
        if (e.IsCancelled || _bannedIds.IsEmpty)
        {
            return;
        }

        if (_bannedIds.ContainsKey(e.NpcType))
        {
            e.Cancel("Blocked by BanNpc.");
        }
    }

    private void OnNpcSpawn(NpcSpawnEvent e) =>
        BlockActiveNpc(e, e.NpcIndex, e.NpcType, "Blocked by BanNpc.");

    private void OnNpcAiUpdate(NpcAiUpdateEvent e) =>
        BlockActiveNpc(e, e.NpcIndex, e.NpcType, "Transformed or active NPC is blocked by BanNpc.");

    private void BlockActiveNpc(CancellableBoulderEvent e, int npcIndex, int npcType, string reason)
    {
        if (e.IsCancelled || _bannedIds.IsEmpty || !IsBannedNpc(npcIndex, npcType))
        {
            return;
        }

        e.Cancel(reason);
        DespawnNpc(npcIndex);
    }

    private bool IsBannedNpc(int npcIndex, int npcType)
    {
        if (_bannedIds.ContainsKey(npcType))
        {
            return true;
        }

        IBoulderEngineAccess? engine = _engine;
        if (engine is not null && (uint)npcIndex < (uint)engine.Npcs.Length)
        {
            NPC? native = engine.Npcs[npcIndex];
            if (native is not null && _bannedIds.ContainsKey(native.netID))
            {
                return true;
            }
        }

        return false;
    }

    private void DespawnNpc(int npcIndex)
    {
        IBoulderEngineAccess? engine = _engine;
        if (engine is not null && (uint)npcIndex < (uint)engine.Npcs.Length)
        {
            NPC? native = engine.Npcs[npcIndex];
            if (native is { active: true })
            {
                native.active = false;
                native.life = 0;
                engine.SendNetMessage((int)PacketId.NpcUpdate, -1, -1, null, npcIndex);
            }

            return;
        }

        _context?.Server.World?.GetNpc(npcIndex)?.Despawn();
    }

    private void RebuildBannedLookup()
    {
        _bannedIds.Clear();
        lock (_configLock)
        {
            foreach (int id in _config.BanNpcs)
            {
                _bannedIds[id] = 0;
            }
        }
    }
}
