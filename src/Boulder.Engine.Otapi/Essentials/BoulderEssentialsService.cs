using System.Collections.Concurrent;
using System.Globalization;
using Boulder.Core.Configuration;
using Boulder.Engine.Api;
using Boulder.Engine.Otapi.Essentials.Commands;
using Boulder.Engine.Otapi.Essentials.Storage;
using Boulder.Engine.Otapi.Essentials.Utilities;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Boulder.Sdk.Networking;
using Boulder.Sdk.Services;
using Boulder.Sdk.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Engine.Otapi.Essentials;

/// <summary>
/// Built-in core Essentials service (teleportation, homes, mutes, ruler, lookup, and command scheduling)
/// backed by <see cref="BoulderConfig.Essentials"/>.
/// </summary>
public sealed class BoulderEssentialsService : IAsyncDisposable
{
    public const string OwnerId = "boulder.essentials";

    private static readonly HashSet<string> TeleportCommandNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "tp", "tppos", "tpnpc", "warp", "spawn", "home", "myhome"
    };

    private readonly ConcurrentDictionary<int, PlayerSessionState> _playerSessions = new();
    private readonly PlayerSessionState _consoleSession = new();
    private readonly object _freezeLock = new();
    private readonly CancellationTokenSource _shutdownCts = new();

    private readonly IEventBus _events;
    private readonly BoulderConfig _rootConfig;
    private readonly string _configPath;

    private IDisposable? _freezeTimer;
    private bool _frozenDayTime;
    private double _frozenTime;
    private bool _started;

    internal EssentialsHostContext? Context { get; private set; }
    internal IBoulderEngineAccess? Engine { get; private set; }
    internal EssentialsSettings Config { get; private set; }
    internal HomeManager Homes { get; } = new();
    internal MuteManager Mutes { get; } = new();
    internal TpAllowManager TpAllows { get; } = new();

    public IEssentialsTpAllowService TpAllowService => TpAllows;

    internal bool IsTimeFrozen
    {
        get { lock (_freezeLock) return _freezeTimer is not null; }
    }

    public BoulderEssentialsService(
        IBoulderServer server,
        IBoulderEngineAccess? engine,
        ICommandRegistry commands,
        IEventBus events,
        IPluginStorage storage,
        IGameThreadDispatcher? dispatcher,
        IPacketService? packetService,
        BoulderConfig config,
        string configPath,
        ILogger<BoulderEssentialsService> logger)
    {
        _events = events;
        _rootConfig = config;
        _configPath = configPath;
        config.Essentials ??= new EssentialsSettings();
        config.Essentials.EnsureDefaults();
        Config = config.Essentials;
        Engine = engine;
        Context = new EssentialsHostContext(
            server,
            commands,
            storage,
            dispatcher,
            packetService,
            logger,
            _shutdownCts.Token);
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_started || Context is null)
        {
            return;
        }

        _started = true;
        await LoadAllStorageAsync(Context, cancellationToken).ConfigureAwait(false);
        InitializeOnlinePlayers(Context);
        SubscribeEvents();

        Context.Commands.RegisterModule(OwnerId, new FindCommands(this));
        Context.Commands.RegisterModule(OwnerId, new NavigationCommands(this));
        Context.Commands.RegisterModule(OwnerId, new ModerationCommands(this));

        Context.Logger.LogInformation(
            "[Essentials] Built-in Essentials initialized (Homes={Homes}, ActiveMutes={Mutes}, TpAllows={TpAllows}, BackHistory={BackHistory}).",
            Homes.TotalHomeCount,
            Mutes.ActiveCount,
            TpAllows.Count,
            Config.BackPositionHistory);
    }

    public ValueTask DisposeAsync()
    {
        if (!_started)
        {
            return ValueTask.CompletedTask;
        }

        _started = false;
        _shutdownCts.Cancel();
        StopFreezeTime();
        _events.UnsubscribeOwner(OwnerId);
        Context?.Commands.UnregisterOwner(OwnerId);

        foreach (PlayerSessionState session in _playerSessions.Values)
        {
            session.Dispose();
        }

        _playerSessions.Clear();
        _consoleSession.Dispose();
        Homes.ClearCache();
        Mutes.ClearCache();
        TpAllows.ClearCache();
        _shutdownCts.Dispose();
        Engine = null;
        Context = null;
        return ValueTask.CompletedTask;
    }

    internal async Task ReloadAllAsync(CancellationToken cancellationToken)
    {
        EssentialsHostContext? context = Context;
        if (context is null)
        {
            return;
        }

        BoulderConfig reloaded = BoulderConfig.LoadOrCreate(_configPath);
        _rootConfig.Essentials = reloaded.Essentials;
        Config = reloaded.Essentials;
        await LoadAllStorageAsync(context, cancellationToken).ConfigureAwait(false);

        context.Logger.LogInformation(
            "[Essentials] Reloaded (Homes={Homes}, ActiveMutes={Mutes}, TpAllows={TpAllows}).",
            Homes.TotalHomeCount,
            Mutes.ActiveCount,
            TpAllows.Count);
    }

    internal string GetWorldKey()
    {
        WorldSummary? summary = Context?.Server.GetWorldSummary();
        if (summary is { Width: > 0 } && Engine?.GameInstance is not null && Main.worldID != 0)
        {
            return Main.worldID.ToString(CultureInfo.InvariantCulture);
        }

        string worldName = summary?.Name ?? "default";
        string cleaned = EssentialsTextHelper.NormalizeKey(worldName).Replace(':', '_');
        return string.IsNullOrEmpty(cleaned) ? "default" : cleaned;
    }

    internal PlayerSessionState GetPlayerSession(int playerIndex) =>
        _playerSessions.GetOrAdd(playerIndex, static _ => new PlayerSessionState());

    internal PlayerSessionState GetSession(ICommandSender sender) =>
        sender is IBoulderPlayer player ? GetPlayerSession(player.Index) : _consoleSession;

    internal WorldPoint GetPlayerWorldPosition(IBoulderPlayer player) =>
        TryGetNativePlayer(player.Index, out Player? native)
            ? new WorldPoint(native.position.X, native.position.Y)
            : new WorldPoint(player.PositionX, player.PositionY);

    internal bool IsPlayerHostile(IBoulderPlayer player) =>
        TryGetNativePlayer(player.Index, out Player? native) ? native.hostile : player.IsPvpEnabled;

    private bool TryGetNativePlayer(int playerIndex, out Player nativePlayer)
    {
        IBoulderEngineAccess? engine = Engine;
        if (engine is not null && (uint)playerIndex < (uint)engine.Players.Length && engine.Players[playerIndex] is { } player)
        {
            nativePlayer = player;
            return true;
        }

        nativePlayer = null!;
        return false;
    }

    internal void RecordBackPosition(IBoulderPlayer player)
    {
        if (!player.HasPermission(EssentialsPermissions.TpBack))
        {
            return;
        }

        WorldPoint pos = GetPlayerWorldPosition(player);
        GetPlayerSession(player.Index).PushBackHistory(pos.X, pos.Y, Config.BackPositionHistory);
    }

    internal void TeleportPlayer(IBoulderPlayer player, float worldX, float worldY, bool suppressBackHistory = false)
    {
        if (suppressBackHistory)
        {
            GetPlayerSession(player.Index).SuppressNextTeleportBack();
        }

        IBoulderEngineAccess? engine = Engine;
        EssentialsHostContext? context = Context;
        if (engine is null || context is null)
        {
            player.Teleport((int)MathF.Floor(worldX / 16f), (int)MathF.Floor(worldY / 16f));
            return;
        }

        context.Server.RunOnMainThread(() =>
        {
            if (!player.IsConnected || (uint)player.Index >= (uint)engine.Players.Length)
            {
                return;
            }

            Player? native = engine.Players[player.Index];
            if (native is null)
            {
                return;
            }

            float maxX = Math.Max(0f, (engine.Tiles.Width - 2) * 16f);
            float maxY = Math.Max(0f, (engine.Tiles.Height - 3) * 16f);
            float clampedX = Math.Clamp(worldX, 0f, maxX);
            float clampedY = Math.Clamp(worldY, 0f, maxY);

            native.position = new Vector2(clampedX, clampedY);
            RemoteClient.CheckSection(player.Index, native.position);
            engine.SendNetMessage((int)PacketId.Teleport, -1, -1, null, 0, player.Index, clampedX, clampedY, 1);
        });
    }

    internal Task<T> InvokeOnMainThreadAsync<T>(Func<T> func, CancellationToken cancellationToken)
    {
        EssentialsHostContext? context = Context;
        if (context?.Dispatcher is { } dispatcher)
        {
            return dispatcher.InvokeOnMainThreadAsync(func, cancellationToken);
        }

        return Task.FromResult(func());
    }

    internal void ToggleFreezeTime(ICommandSender sender)
    {
        EssentialsHostContext? context = Context;
        if (context is null)
        {
            return;
        }

        bool frozenNow;
        lock (_freezeLock)
        {
            if (_freezeTimer is not null)
            {
                _freezeTimer.Dispose();
                _freezeTimer = null;
                frozenNow = false;
            }
            else
            {
                WorldSummary summary = context.Server.GetWorldSummary();
                _frozenDayTime = Engine is not null ? Main.dayTime : summary.IsDayTime;
                _frozenTime = Engine is not null ? Main.time : summary.Time;
                _freezeTimer = context.RunEvery(TimeSpan.FromSeconds(1), ApplyFrozenTimeTick);
                frozenNow = true;
            }
        }

        context.Server.Broadcast(
            frozenNow ? $"{sender.Name} froze the time." : $"{sender.Name} unfroze the time.",
            RgbaColor.Info);
    }

    internal void ScheduleMuteAutoUnmute(IBoulderPlayer player, DateTime expirationUtc)
    {
        EssentialsHostContext? context = Context;
        if (context is null)
        {
            return;
        }

        TimeSpan remaining = expirationUtc - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            return;
        }

        PlayerSessionState session = GetPlayerSession(player.Index);
        IDisposable timer = context.RunAfter(remaining, () =>
        {
            session.ReplaceMuteTimer(null);
            if (!player.IsConnected)
            {
                return;
            }

            if (!Mutes.TryGetActiveMute(player, Config.MuteCheckIp, out _))
            {
                player.SendInfo("You have been unmuted.");
            }
        });

        session.ReplaceMuteTimer(timer);
    }

    internal bool IsCommandBlockedInPvp(IBoulderPlayer player, string commandName)
    {
        if (!IsPlayerHostile(player) || Config.DisabledCommandsInPvp.Count == 0)
        {
            return false;
        }

        EssentialsHostContext? context = Context;
        HashSet<string> candidateNames = new(StringComparer.OrdinalIgnoreCase) { commandName };

        if (context is not null)
        {
            foreach (RegisteredCommandInfo info in context.Commands.GetAllCommands())
            {
                if (string.Equals(info.Name, commandName, StringComparison.OrdinalIgnoreCase) ||
                    info.Aliases.Any(a => string.Equals(a, commandName, StringComparison.OrdinalIgnoreCase)))
                {
                    candidateNames.Add(info.Name);
                    foreach (string alias in info.Aliases)
                    {
                        candidateNames.Add(alias);
                    }

                    break;
                }
            }
        }

        return Config.DisabledCommandsInPvp.Any(blocked => candidateNames.Contains(blocked));
    }

    internal void RunScheduledCommandBackground(ICommandSender sender, string commandText)
    {
        EssentialsHostContext? context = Context;
        if (context is null)
        {
            return;
        }

        CancellationToken unloadToken = context.UnloadToken;
        _ = Task.Run(async () =>
        {
            try
            {
                await context.Server.ExecuteCommandAsync(sender, commandText, unloadToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (unloadToken.IsCancellationRequested)
            {
                context.Logger.LogDebug("[Essentials] Cancelled scheduled /timecmd '/{Command}' during shutdown.", commandText);
            }
            catch (Exception ex)
            {
                context.Logger.LogWarning(ex, "[Essentials] Scheduled /timecmd '/{Command}' failed for '{Sender}'.", commandText, sender.Name);
            }
        }, CancellationToken.None);
    }

    private void SubscribeEvents()
    {
        _events.Subscribe<PlayerCommandEvent>(OwnerId, OnPlayerCommand, EventPriority.High);
        _events.Subscribe<PlayerChatEvent>(OwnerId, OnPlayerChat, EventPriority.High);
        _events.Subscribe<PlayerDeathEvent>(OwnerId, OnPlayerDeath);
        _events.Subscribe<PlayerTeleportEvent>(OwnerId, OnPlayerTeleport);
        _events.Subscribe<TileEditEvent>(OwnerId, OnTileEdit, EventPriority.High);
        _events.Subscribe<PlayerJoinedEvent>(OwnerId, OnPlayerJoined);
        _events.Subscribe<PlayerLeftEvent>(OwnerId, OnPlayerLeft);
    }

    private void InitializeOnlinePlayers(EssentialsHostContext context)
    {
        foreach (IBoulderPlayer player in context.Server.OnlinePlayers)
        {
            if (player.IsConnected)
            {
                ScheduleMuteIfActive(player);
            }
        }
    }

    private void ScheduleMuteIfActive(IBoulderPlayer player)
    {
        if (Mutes.TryGetActiveMute(player, Config.MuteCheckIp, out MuteRecord? mute) && mute is not null)
        {
            ScheduleMuteAutoUnmute(player, mute.ExpirationUtc);
        }
    }

    private void OnPlayerCommand(PlayerCommandEvent evt)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        if (IsCommandBlockedInPvp(evt.Player, evt.CommandName))
        {
            evt.Player.SendError("This command is blocked while in PvP!");
            evt.Cancel();
            return;
        }

        if (!string.Equals(evt.CommandName, "=", StringComparison.OrdinalIgnoreCase) &&
            evt.Player.HasPermission(EssentialsPermissions.LastCommand))
        {
            GetPlayerSession(evt.Player.Index).LastCommand = evt.RawCommand;
        }

        if (TeleportCommandNames.Contains(evt.CommandName))
        {
            RecordBackPosition(evt.Player);
        }
    }

    private void OnPlayerChat(PlayerChatEvent evt)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        if (!Mutes.TryGetActiveMute(evt.Player, Config.MuteCheckIp, out MuteRecord? mute) || mute is null)
        {
            return;
        }

        evt.Cancel();
        string remaining = EssentialsTextHelper.FormatRemaining(mute.ExpirationUtc - DateTime.UtcNow);
        evt.Player.SendError($"You are muted (remaining: {remaining}).");
    }

    private void OnPlayerDeath(PlayerDeathEvent evt)
    {
        if (!evt.IsCancelled)
        {
            RecordBackPosition(evt.Player);
        }
    }

    private void OnPlayerTeleport(PlayerTeleportEvent evt)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        if (GetPlayerSession(evt.Player.Index).ConsumeSuppressNextTeleportBack())
        {
            return;
        }

        RecordBackPosition(evt.Player);
    }

    private void OnTileEdit(TileEditEvent evt)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        PlayerSessionState session = GetPlayerSession(evt.Player.Index);
        int awaiting = session.AwaitingRulerPoint;
        if (awaiting is not (1 or 2))
        {
            return;
        }

        session.SetRulerPoint(awaiting, evt.TileX, evt.TileY);
        evt.Cancel();
        evt.Player.SendInfo($"Set ruler point {awaiting} at ({evt.TileX}, {evt.TileY}).");
    }

    private void OnPlayerJoined(PlayerJoinedEvent evt)
    {
        _ = GetPlayerSession(evt.Player.Index);
        ScheduleMuteIfActive(evt.Player);
    }

    private void OnPlayerLeft(PlayerLeftEvent evt)
    {
        if (_playerSessions.TryRemove(evt.PlayerIndex, out PlayerSessionState? session))
        {
            session.Dispose();
        }
    }

    private void ApplyFrozenTimeTick()
    {
        bool dayTime;
        double time;
        lock (_freezeLock)
        {
            if (_freezeTimer is null)
            {
                return;
            }

            dayTime = _frozenDayTime;
            time = _frozenTime;
        }

        IBoulderEngineAccess? engine = Engine;
        if (engine is not null)
        {
            Main.dayTime = dayTime;
            Main.time = time;
            engine.SendNetMessage((int)PacketId.TimeSet);
            return;
        }

        Context?.PacketService?.SendNetMessage(PacketId.TimeSet);
    }

    private void StopFreezeTime()
    {
        lock (_freezeLock)
        {
            _freezeTimer?.Dispose();
            _freezeTimer = null;
        }
    }

    private async Task LoadAllStorageAsync(EssentialsHostContext context, CancellationToken cancellationToken)
    {
        string worldKey = GetWorldKey();
        await Homes.LoadAllAsync(context.Storage, worldKey, cancellationToken).ConfigureAwait(false);
        await Mutes.LoadAllAsync(context.Storage, cancellationToken).ConfigureAwait(false);
        await TpAllows.LoadAllAsync(context.Storage, cancellationToken).ConfigureAwait(false);
    }
}
