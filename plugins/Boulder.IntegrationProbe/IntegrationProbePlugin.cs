using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Engine;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Extensions.Logging;

namespace Boulder.IntegrationProbe;

public sealed record ProbeStateSnapshot(
    string InstanceId,
    int LoadCount,
    long TicksObserved,
    long DuplicateTicksDetected,
    long PacketsObserved,
    int PlayersJoined,
    int PlayersLeft,
    int TileEditsObserved,
    int InventoryChangesObserved,
    int ChatMessagesObserved,
    int NpcSpawnsObserved,
    int NpcKillsObserved,
    string? LastPlayerJoined,
    string? LastTileEdit,
    string? LastInventoryChange,
    string? LastMutation);

/// <summary>
/// Real-runtime integration probe plugin (Boulder v0.5.0).
/// Subscribes to live engine events, inspects real player &amp; world state, performs an allowed
/// state mutation on demand, persists telemetry via IPluginStorage, and detects duplicate
/// handler registrations across hot-reload cycles.
/// </summary>
public sealed class IntegrationProbePlugin : BoulderPluginBase
{
    private const string LoadCountKey = "probe.load_count";
    private const string TotalTicksKey = "probe.total_ticks_all_sessions";
    private const string LastJoinedKey = "probe.last_player_joined";
    private const string LastTileEditKey = "probe.last_tile_edit";
    private const string LastInventoryKey = "probe.last_inventory_change";
    private const string LastMutationKey = "probe.last_mutation";
    private const string LastTileRoundTripKey = "probe.last_tile_roundtrip";
    private const string LastDisableUtcKey = "probe.last_disable_utc";

    private readonly string _instanceId = Guid.NewGuid().ToString("N")[..8];
    private IPluginContext? _context;
    private volatile bool _active;

    private int _loadCount;
    private long _ticksObserved;
    private long _lastTickSeen = -1;
    private long _duplicateTicksDetected;
    private long _packetsObserved;
    private int _playersJoined;
    private int _playersLeft;
    private int _tileEditsObserved;
    private int _inventoryChangesObserved;
    private int _chatMessagesObserved;
    private int _npcSpawnsObserved;
    private int _npcKillsObserved;
    private string? _lastPlayerJoined;
    private string? _lastTileEdit;
    private string? _lastInventoryChange;
    private string? _lastMutation;

    public override PluginMetadata Metadata { get; } = new(
        Id: "boulder.integration.probe",
        Name: "Boulder Integration Probe",
        Version: new Version(0, 5, 0),
        Author: "Boulder Engine Validation",
        Description: "Validates real engine events, world/player state, IPluginStorage, and hot-reload.");

    public override async ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _active = true;

        int previousLoads = await context.Storage.GetAsync<int>(LoadCountKey, cancellationToken).ConfigureAwait(false);
        _loadCount = previousLoads + 1;
        await context.Storage.SetAsync(LoadCountKey, _loadCount, cancellationToken).ConfigureAwait(false);
        _lastPlayerJoined = await context.Storage.GetAsync<string>(LastJoinedKey, cancellationToken).ConfigureAwait(false);
        _lastTileEdit = await context.Storage.GetAsync<string>(LastTileEditKey, cancellationToken).ConfigureAwait(false);
        _lastInventoryChange = await context.Storage.GetAsync<string>(LastInventoryKey, cancellationToken).ConfigureAwait(false);
        _lastMutation = await context.Storage.GetAsync<string>(LastMutationKey, cancellationToken).ConfigureAwait(false);

        context.Subscribe<ServerTickEvent>(OnTick);
        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.Subscribe<TileEditEvent>(OnTileEdit);
        context.Subscribe<PlayerInventoryChangeEvent>(OnInventoryChange);
        context.Subscribe<PlayerChatEvent>(OnPlayerChat);
        context.Subscribe<NpcSpawnEvent>(OnNpcSpawn);
        context.Subscribe<NpcKilledEvent>(OnNpcKilled);
        context.UsePacketMiddleware(new ProbePacketObserver(this));
        context.RegisterCommands(new ProbeCommands(this, context));

        WorldSummary world = context.Server.GetWorldSummary();
        context.Logger.LogInformation(
            "[IntegrationProbe:{Instance}] Enabled (loadCount={LoadCount}, engine='{Engine}', world='{World}' {W}x{H}).",
            _instanceId, _loadCount, context.Server.EngineName, world.Name, world.Width, world.Height);
    }

    public override async ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _active = false;
        if (_context is not null)
        {
            long prevTotal = await _context.Storage.GetAsync<long>(TotalTicksKey, cancellationToken).ConfigureAwait(false);
            long newTotal = prevTotal + Interlocked.Read(ref _ticksObserved);
            await _context.Storage.SetAsync(TotalTicksKey, newTotal, cancellationToken).ConfigureAwait(false);
            await _context.Storage.SetAsync(LastDisableUtcKey, DateTimeOffset.UtcNow.ToString("O"), cancellationToken).ConfigureAwait(false);

            _context.Logger.LogInformation(
                "[IntegrationProbe:{Instance}] Disabled cleanly (sessionTicks={SessionTicks}, totalTicks={TotalTicks}, duplicateTicks={Dups}, packets={Packets}).",
                _instanceId,
                Interlocked.Read(ref _ticksObserved),
                newTotal,
                Interlocked.Read(ref _duplicateTicksDetected),
                Interlocked.Read(ref _packetsObserved));
        }
    }

    internal ProbeStateSnapshot GetSnapshot() => new(
        _instanceId,
        _loadCount,
        Interlocked.Read(ref _ticksObserved),
        Interlocked.Read(ref _duplicateTicksDetected),
        Interlocked.Read(ref _packetsObserved),
        Volatile.Read(ref _playersJoined),
        Volatile.Read(ref _playersLeft),
        Volatile.Read(ref _tileEditsObserved),
        Volatile.Read(ref _inventoryChangesObserved),
        Volatile.Read(ref _chatMessagesObserved),
        Volatile.Read(ref _npcSpawnsObserved),
        Volatile.Read(ref _npcKillsObserved),
        _lastPlayerJoined,
        _lastTileEdit,
        _lastInventoryChange,
        _lastMutation);

    internal async Task<string> VerifyTileRoundTripAsync(CancellationToken ct)
    {
        if (_context is null)
        {
            return "FAIL: probe context unavailable.";
        }

        IWorld? world = _context.Server.World;
        if (world is null || world.Width <= 20 || world.Height <= 20)
        {
            return "SKIP: world not loaded.";
        }

        int x = Math.Clamp(world.SpawnX + 3, 15, world.Width - 15);
        int y = Math.Clamp(world.SpawnY - 6, 15, world.Height - 15);
        TileSnapshot? original = world.GetTile(x, y);

        const ushort probeTileId = 1; // Stone Block
        var tcs = new TaskCompletionSource<(TileSnapshot? AfterSet, TileSnapshot? AfterRestore)>(TaskCreationOptions.RunContinuationsAsynchronously);
        _context.Server.RunOnMainThread(() =>
        {
            try
            {
                world.SetTile(x, y, probeTileId, sync: true);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        // Wait up to 2s for main-thread SetTile to execute and read back
        TileSnapshot? afterSet = null;
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(50, ct).ConfigureAwait(false);
            afterSet = world.GetTile(x, y);
            if (afterSet is { IsActive: true, TileType: probeTileId })
            {
                break;
            }
        }

        bool writeOk = afterSet is { IsActive: true, TileType: probeTileId };

        // Restore original state cleanly
        if (original is { IsActive: true })
        {
            world.SetTile(x, y, original.Value.TileType, sync: true);
        }
        else
        {
            world.ClearTile(x, y, sync: true);
        }

        TileSnapshot? afterRestore = null;
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(50, ct).ConfigureAwait(false);
            afterRestore = world.GetTile(x, y);
            if (original is { IsActive: true }
                ? afterRestore is { IsActive: true } && afterRestore.Value.TileType == original.Value.TileType
                : afterRestore is { IsActive: false })
            {
                break;
            }
        }

        bool restoreOk = original is { IsActive: true }
            ? afterRestore is { IsActive: true } && afterRestore.Value.TileType == original.Value.TileType
            : afterRestore is { IsActive: false };

        string report = $"pos=({x},{y}) origActive={original?.IsActive} setOk={writeOk}(type={afterSet?.TileType}) restoreOk={restoreOk}(active={afterRestore?.IsActive})";
        await _context.Storage.SetAsync(LastTileRoundTripKey, report, ct).ConfigureAwait(false);
        _context.Logger.LogInformation("[IntegrationProbe:{Instance}] TileRoundTrip: {Report}", _instanceId, report);
        return (writeOk && restoreOk ? "PASS: " : "FAIL: ") + report;
    }

    internal async Task<string> ApplyAllowedMutationAsync(string mode, IBoulderPlayer? caller, CancellationToken ct)
    {
        if (_context is null)
        {
            return "Probe context unavailable.";
        }

        string normalized = mode.Trim().ToLowerInvariant();
        string detail;
        switch (normalized)
        {
            case "heal":
                IBoulderPlayer? target = caller ?? _context.Server.OnlinePlayers.FirstOrDefault();
                if (target is null)
                {
                    detail = "heal:skipped(no-online-players)";
                }
                else
                {
                    int before = target.Health;
                    target.Heal(10);
                    detail = $"heal:player={target.Name}(slot={target.Index},hpBefore={before}/{target.MaxHealth},+10)";
                }
                break;

            case "tile":
                IWorld? world = _context.Server.World;
                if (world is null || world.Width <= 0 || world.Height <= 0)
                {
                    detail = "tile:skipped(world-not-loaded)";
                }
                else
                {
                    int x = Math.Clamp(world.SpawnX, 10, Math.Max(10, world.Width - 10));
                    int y = Math.Clamp(world.SpawnY - 4, 10, Math.Max(10, world.Height - 10));
                    TileSnapshot? before = world.GetTile(x, y);
                    // Non-destructive allowed world sync / inspect mutation
                    world.SyncTileSquare(x, y, 1, 1);
                    detail = $"tile:synced({x},{y},active={before?.IsActive},type={before?.TileType})";
                }
                break;

            default:
                string msg = $"[IntegrationProbe:{_instanceId}] Live state mutation verified (load #{_loadCount}).";
                _context.Server.Broadcast(msg, RgbaColor.Accent);
                detail = $"broadcast:sent(instance={_instanceId},load={_loadCount})";
                break;
        }

        _lastMutation = $"{DateTimeOffset.UtcNow:HH:mm:ss}Z {detail}";
        await _context.Storage.SetAsync(LastMutationKey, _lastMutation, ct).ConfigureAwait(false);
        _context.Logger.LogInformation("[IntegrationProbe:{Instance}] Allowed mutation executed: {Detail}", _instanceId, detail);
        return detail;
    }

    private void OnTick(ServerTickEvent evt)
    {
        if (!_active)
        {
            return;
        }

        long prev = Interlocked.Exchange(ref _lastTickSeen, evt.TickNumber);
        if (prev == evt.TickNumber)
        {
            Interlocked.Increment(ref _duplicateTicksDetected);
            _context?.Logger.LogError("[IntegrationProbe:{Instance}] DUPLICATE tick #{Tick} detected!", _instanceId, evt.TickNumber);
        }

        long count = Interlocked.Increment(ref _ticksObserved);
        if (count == 1 || count % 600 == 0)
        {
            _context?.Logger.LogInformation(
                "[IntegrationProbe:{Instance}] Tick milestone #{Count} (engineTick={EngineTick}, delta={Delta:0.00}ms, packets={Packets}, dups={Dups}).",
                _instanceId, count, evt.TickNumber, evt.DeltaMs, Interlocked.Read(ref _packetsObserved), Interlocked.Read(ref _duplicateTicksDetected));
        }
    }

    private void OnPlayerJoined(PlayerJoinedEvent evt)
    {
        Interlocked.Increment(ref _playersJoined);
        IBoulderPlayer p = evt.Player;
        string summary = $"{p.Name} (slot={p.Index}, ip={p.IpAddress}, hp={p.Health}/{p.MaxHealth}, tile={p.TileX},{p.TileY})";
        _lastPlayerJoined = summary;

        _context?.Logger.LogInformation("[IntegrationProbe:{Instance}] PlayerJoined: {Summary}", _instanceId, summary);
        PersistBackground(LastJoinedKey, summary);
    }

    private void OnPlayerLeft(PlayerLeftEvent evt)
    {
        Interlocked.Increment(ref _playersLeft);
        _context?.Logger.LogInformation(
            "[IntegrationProbe:{Instance}] PlayerLeft: {Name} (slot={Slot}, reason={Reason})",
            _instanceId, evt.PlayerName, evt.PlayerIndex, evt.Reason);
    }

    private void OnTileEdit(TileEditEvent evt)
    {
        int count = Interlocked.Increment(ref _tileEditsObserved);
        string summary = $"player={evt.Player.Name} action={evt.Action} pos=({evt.TileX},{evt.TileY}) data={evt.Data} flags={evt.Flags}";
        _lastTileEdit = summary;

        _context?.Logger.LogInformation("[IntegrationProbe:{Instance}] TileEdit #{Count}: {Summary}", _instanceId, count, summary);
        PersistBackground(LastTileEditKey, summary);
    }

    private void OnInventoryChange(PlayerInventoryChangeEvent evt)
    {
        int count = Interlocked.Increment(ref _inventoryChangesObserved);
        string summary = $"player={evt.Player.Name} slot={evt.Slot} item={evt.ItemType} x{evt.Stack} prefix={evt.Prefix}";
        _lastInventoryChange = summary;
        if (count <= 5 || count % 25 == 0)
        {
            _context?.Logger.LogInformation("[IntegrationProbe:{Instance}] InventoryChange #{Count}: {Summary}", _instanceId, count, summary);
        }
        PersistBackground(LastInventoryKey, summary);
    }

    private void OnPlayerChat(PlayerChatEvent evt)
    {
        int count = Interlocked.Increment(ref _chatMessagesObserved);
        _context?.Logger.LogInformation(
            "[IntegrationProbe:{Instance}] PlayerChat #{Count}: <{Player}> {Message}",
            _instanceId, count, evt.Player.Name, evt.Message);
    }

    private void OnNpcSpawn(NpcSpawnEvent evt) => Interlocked.Increment(ref _npcSpawnsObserved);

    private void OnNpcKilled(NpcKilledEvent evt) => Interlocked.Increment(ref _npcKillsObserved);

    private void ObservePacket() => Interlocked.Increment(ref _packetsObserved);

    private void PersistBackground(string key, string value)
    {
        if (_context is null)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _context.Storage.SetAsync(key, value).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _context.Logger.LogError(ex, "[IntegrationProbe:{Instance}] Failed to persist key '{Key}'.", _instanceId, key);
            }
        });
    }

    private sealed class ProbePacketObserver : IPacketMiddleware
    {
        private readonly IntegrationProbePlugin _owner;
        public ProbePacketObserver(IntegrationProbePlugin owner) => _owner = owner;
        public string OwnerId => "boulder.integration.probe";
        public int Priority => 100;

        public void Handle(ref PacketContext context) => _owner.ObservePacket();
    }

    private sealed class ProbeCommands
    {
        private readonly IntegrationProbePlugin _plugin;
        private readonly IPluginContext _context;

        public ProbeCommands(IntegrationProbePlugin plugin, IPluginContext context)
        {
            _plugin = plugin;
            _context = context;
        }

        [Command("probe", Description = "Inspects or exercises Boulder.IntegrationProbe live runtime state.", Usage = "/probe [status|tiletest|mutate [broadcast|tile|heal]|storage]")]
        public async ValueTask ProbeAsync(CommandContext ctx)
        {
            string sub = ctx.ArgOrDefault(0, "status").ToLowerInvariant();
            switch (sub)
            {
                case "tiletest":
                    string rt = await _plugin.VerifyTileRoundTripAsync(ctx.CancellationToken).ConfigureAwait(false);
                    if (rt.StartsWith("PASS")) ctx.ReplySuccess($"[IntegrationProbe] TileTest {rt}");
                    else ctx.ReplyWarning($"[IntegrationProbe] TileTest {rt}");
                    break;

                case "mutate":
                    string mode = ctx.ArgOrDefault(1, "broadcast");
                    string result = await _plugin.ApplyAllowedMutationAsync(mode, ctx.Player, ctx.CancellationToken).ConfigureAwait(false);
                    ctx.ReplySuccess($"[IntegrationProbe] Mutation OK: {result}");
                    break;

                case "storage":
                    IReadOnlyList<string> keys = await _context.Storage.ListKeysAsync(ctx.CancellationToken).ConfigureAwait(false);
                    int loadCount = await _context.Storage.GetAsync<int>(LoadCountKey, ctx.CancellationToken).ConfigureAwait(false);
                    long totalTicks = await _context.Storage.GetAsync<long>(TotalTicksKey, ctx.CancellationToken).ConfigureAwait(false);
                    ctx.ReplyInfo($"[IntegrationProbe Storage] keys=[{string.Join(", ", keys)}] loadCount={loadCount} persistedTicks={totalTicks}");
                    break;

                default:
                    ProbeStateSnapshot s = _plugin.GetSnapshot();
                    WorldSummary w = _context.Server.GetWorldSummary();
                    ctx.Reply($"=== IntegrationProbe [{s.InstanceId}] (load #{s.LoadCount}) ===", RgbaColor.Accent);
                    ctx.ReplyInfo($"World: {w.Name} ({w.Width}x{w.Height}) | Ticks: {s.TicksObserved} (duplicates={s.DuplicateTicksDetected}) | Packets: {s.PacketsObserved}");
                    ctx.ReplyInfo($"Players: joined={s.PlayersJoined}, left={s.PlayersLeft} | Tiles: {s.TileEditsObserved} | Inv: {s.InventoryChangesObserved} | Chat: {s.ChatMessagesObserved} | NPCs: spawn={s.NpcSpawnsObserved}, kill={s.NpcKillsObserved}");
                    if (!string.IsNullOrEmpty(s.LastPlayerJoined)) ctx.ReplyInfo($"LastJoin: {s.LastPlayerJoined}");
                    if (!string.IsNullOrEmpty(s.LastTileEdit)) ctx.ReplyInfo($"LastTileEdit: {s.LastTileEdit}");
                    if (!string.IsNullOrEmpty(s.LastInventoryChange)) ctx.ReplyInfo($"LastInv: {s.LastInventoryChange}");
                    if (!string.IsNullOrEmpty(s.LastMutation)) ctx.ReplyInfo($"LastMutation: {s.LastMutation}");
                    break;
            }
        }
    }
}
