using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Boulder.Core.Configuration;
using Boulder.Core.Console;
using Boulder.Core.Firewall;
using Boulder.Core.Profiler;
using Boulder.Core.Ssc;
using Boulder.Engine.Otapi.TileStorage;
using Boulder.Protocol;
using Boulder.Protocol.Packets;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Engine;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Boulder.Sdk.Services;
using Boulder.Storage.Models;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using ModFramework;
using OTAPI;
using Terraria;
using Terraria.Chat;
using Terraria.GameContent.NetModules;
using Terraria.IO;
using Terraria.Localization;
using Terraria.Net;

namespace Boulder.Engine.Otapi;

/// <summary>
/// Direct OTAPI 3.3.14 (Terraria 1.4.5.x) Server Engine.
/// Replaces BOTH TerrariaServerAPI (TSAPI) and TShock by wiring Boulder's zero-allocation
/// packet pipeline, firewall, O(1) spatial regions, async SQLite WAL storage, 60 TPS profiler,
/// and hot-reloadable plugin bus directly onto OTAPI.
/// </summary>
public sealed partial class OtapiServerEngine : IBoulderServer, IDisposable
{
    private readonly BoulderConfig _config;
    private readonly string _configPath;
    private readonly PacketPipeline _packets;
    private readonly PacketFirewallMiddleware _firewall;
    private readonly TickProfiler _profiler;
    private readonly IEventBus _events;
    private readonly ICommandRegistry _commands;
    private readonly IPermissionService _permissions;
    private readonly IRegionService _regions;
    private readonly BanRepository _bans;
    private readonly SscService _ssc;
    private readonly LiveConsoleHub _consoleHub;
    private readonly TShockCompatBridge _compatBridge;
    private readonly OtapiWorldAdapter _worldAdapter;
    private readonly ILogger<OtapiServerEngine> _logger;

    private static readonly HashSet<string> BridgeSafeBoulderCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "boulder", "bstatus", "tps", "profiler", "prof", "bplugins", "bregion", "bapi"
    };

    private readonly ConcurrentQueue<Action> _mainThreadQueue = new();
    private readonly OtapiPlayerAdapter?[] _players = new OtapiPlayerAdapter?[256];
    private readonly string[] _pendingUuids = new string[256];

    private long _tickNumber;
    private long _lastTickTimestamp;
    private bool _inDoUpdate;
    private bool _hooksInstalled;
    private bool _earlyCommandHooksInstalled;
    private bool _tileHookInstalled;
    private bool _isRunning;
    private bool _headlessMode;
    private IWorldTileStorage? _tileStorage;
    private string _activeTileProvider = "default";
    private static int _embeddedResolverInstalled;

    public OtapiServerEngine(
        BoulderConfig config,
        string configPath,
        PacketPipeline packets,
        PacketFirewallMiddleware firewall,
        TickProfiler profiler,
        IEventBus events,
        ICommandRegistry commands,
        IPermissionService permissions,
        IRegionService regions,
        BanRepository bans,
        SscService ssc,
        LiveConsoleHub consoleHub,
        TShockCompatBridge compatBridge,
        ILogger<OtapiServerEngine> logger)
    {
        _config = config;
        _configPath = configPath;
        _packets = packets;
        _firewall = firewall;
        _profiler = profiler;
        _events = events;
        _commands = commands;
        _permissions = permissions;
        _regions = regions;
        _bans = bans;
        _ssc = ssc;
        _consoleHub = consoleHub;
        _compatBridge = compatBridge;
        _logger = logger;
        _worldAdapter = new OtapiWorldAdapter(RunNowOrQueue);
        // Created eagerly: plugins reach these from background threads.
        _items = new OtapiItemManager(RunNowOrQueue, () => Extensibility);
        _projectiles = new OtapiProjectileManager(_worldAdapter, RunNowOrQueue);
        _snapshots = new OtapiSnapshotProvider(() => OnlinePlayers, () => Dispatcher);
    }

    public string Version => "0.6.0-alpha.1";

    // --- Boulder API 2.0 services (assigned by the host before plugins load) ---
    public Boulder.Sdk.Threading.IGameThreadDispatcher? Dispatcher { get; set; }
    public Boulder.Sdk.Versioning.IEngineCapabilityRegistry? Capabilities { get; set; }
    public Boulder.Sdk.Gameplay.IGameplayRulesEngine? GameplayRules { get; set; }
    public Boulder.Sdk.Extensibility.IExtensibilityRegistry? Extensibility { get; set; }
    public Boulder.Sdk.Diagnostics.IHookDiagnosticsProvider? HookDiagnostics { get; set; }
    public IWorld World => _worldAdapter;
    public ILowLevelAccess LowLevel => _worldAdapter;
    public string ActiveTileStorageProvider => _activeTileProvider;
    public long ActiveTileStorageBytes => _tileStorage?.EstimatedManagedBytes ?? 0L;
    public string EngineName => _headlessMode
        ? "Boulder Control Plane (Headless)"
        : _compatBridge.IsActive
            ? $"OTAPI {typeof(Terraria.Program).Assembly.GetName().Version} + TShock Compat Bridge (.NET {Environment.Version.Major}.{Environment.Version.Minor})"
            : $"OTAPI {typeof(Terraria.Program).Assembly.GetName().Version} (tile={_activeTileProvider}, .NET {Environment.Version.Major}.{Environment.Version.Minor})";
    public bool IsRunning => _isRunning;
    public int MaxPlayers => _config.Server.MaxPlayers;
    public bool HasLegacyBridge => _compatBridge.IsActive;
    public IReadOnlyList<LegacyPluginInfo> GetLegacyPlugins() => _compatBridge.GetLoadedLegacyPlugins();

    public IReadOnlyList<IBoulderPlayer> OnlinePlayers
    {
        get
        {
            var list = new List<IBoulderPlayer>();
            for (int i = 0; i < _players.Length; i++)
            {
                OtapiPlayerAdapter? p = _players[i];
                if (p is { IsConnected: true })
                {
                    list.Add(p);
                }
            }

            return list;
        }
    }

    public IBoulderPlayer? GetPlayer(int index) =>
        (uint)index < (uint)_players.Length && _players[index] is { IsConnected: true } p ? p : null;

    public IBoulderPlayer? FindPlayerByName(string nameOrPartial)
    {
        if (string.IsNullOrWhiteSpace(nameOrPartial))
        {
            return null;
        }

        IReadOnlyList<IBoulderPlayer> online = OnlinePlayers;
        IBoulderPlayer? exact = online.FirstOrDefault(p =>
            string.Equals(p.Name, nameOrPartial, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        return online.FirstOrDefault(p =>
            p.Name.Contains(nameOrPartial, StringComparison.OrdinalIgnoreCase));
    }

    public void Broadcast(string message, RgbaColor? color = null)
    {
        _consoleHub.Publish("INFO", "Broadcast", message);
        if (_headlessMode)
        {
            return;
        }

        Color xna = OtapiPlayerAdapter.ToXnaColor(color ?? RgbaColor.White);
        RunOnMainThread(() => ChatHelper.BroadcastChatMessage(NetworkText.FromLiteral(message), xna));
    }

    public void BroadcastRawPacket(byte[] framedPacket, int excludePlayerIndex = -1)
    {
        if (framedPacket is null || framedPacket.Length < 3 || _headlessMode)
        {
            return;
        }

        foreach (IBoulderPlayer p in OnlinePlayers)
        {
            if (p.Index != excludePlayerIndex)
            {
                p.SendRawPacket(framedPacket);
            }
        }
    }

    public ValueTask<bool> ReloadConfigAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            BoulderConfig fresh = BoulderConfig.LoadOrCreate(_configPath);
            _config.Server = fresh.Server;
            _config.Security = fresh.Security;
            _config.Firewall = fresh.Firewall;
            _config.Gameplay = fresh.Gameplay;
            _config.Ssc = fresh.Ssc;
            ApplyGameplayTweaks();
            _logger.LogInformation("Reloaded boulder.json cleanly at runtime.");
            return ValueTask.FromResult(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reload boulder.json.");
            return ValueTask.FromResult(false);
        }
    }

    public async ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken cancellationToken = default)
    {
        if (ShouldHandleInBoulder(rawCommand))
        {
            return await _commands.DispatchAsync(sender, rawCommand, cancellationToken).ConfigureAwait(false);
        }

        if (_compatBridge.IsActive)
        {
            long beforeSeq = _consoleHub.GetRecent(1).FirstOrDefault()?.Sequence ?? 0;
            bool ok = _compatBridge.TryExecuteLegacyCommand(rawCommand);
            foreach (ConsoleLogEntry entry in _consoleHub.GetRecent(50))
            {
                if (entry.Sequence > beforeSeq &&
                    !string.Equals(entry.Category, sender.Name, StringComparison.OrdinalIgnoreCase))
                {
                    sender.SendMessage(entry.Message);
                }
            }

            return ok;
        }

        return await _commands.DispatchAsync(sender, rawCommand, cancellationToken).ConfigureAwait(false);
    }

    public void RunOnMainThread(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_headlessMode)
        {
            action();
            return;
        }

        _mainThreadQueue.Enqueue(action);
    }

    public WorldSummary GetWorldSummary()
    {
        if (_headlessMode || !_isRunning)
        {
            return new WorldSummary(_headlessMode ? "HeadlessControlPlane" : "Initializing", 0, 0, false, true, 0, 0, 0);
        }

        return new WorldSummary(
            string.IsNullOrWhiteSpace(Main.worldName) ? "Unloaded" : Main.worldName,
            Main.maxTilesX,
            Main.maxTilesY,
            Main.hardMode,
            Main.dayTime,
            Main.time,
            Main.spawnTileX,
            Main.spawnTileY);
    }

    public ServerMetricsSnapshot GetMetricsSnapshot() =>
        _profiler.CreateSnapshot(OnlinePlayers.Count, MaxPlayers, _packets.GetTelemetry());

    public async ValueTask SaveWorldAsync(CancellationToken cancellationToken = default)
    {
        if (_headlessMode)
        {
            _logger.LogInformation("Headless mode active — no .wld file to save.");
            return;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RunOnMainThread(() =>
        {
            try
            {
                long startTs = Stopwatch.GetTimestamp();
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                int g0Before = GC.CollectionCount(0);
                int g1Before = GC.CollectionCount(1);
                int g2Before = GC.CollectionCount(2);

                WorldFile.SaveWorld();

                double elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
                double allocMb = (GC.GetAllocatedBytesForCurrentThread() - allocBefore) / (1024.0 * 1024.0);
                int dg0 = GC.CollectionCount(0) - g0Before;
                int dg1 = GC.CollectionCount(1) - g1Before;
                int dg2 = GC.CollectionCount(2) - g2Before;
                _logger.LogInformation(
                    "World saved in {ElapsedMs:F1} ms (alloc={AllocMb:F2} MB, GC gen0=+{G0}/gen1=+{G1}/gen2=+{G2}, tileStorage={Provider}).",
                    elapsedMs, allocMb, dg0, dg1, dg2, _activeTileProvider);

                tcs.TrySetResult();
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        await tcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public void RequestShutdown(string reason = "Server shutting down.")
    {
        _isRunning = false;
        _logger.LogWarning("Shutdown requested: {Reason}", reason);
        PublishStopping(reason);

        if (_headlessMode)
        {
            return;
        }

        RunOnMainThread(() =>
        {
            foreach (IBoulderPlayer p in OnlinePlayers)
            {
                p.Kick(reason);
            }

            // DedServ() performs the single authoritative exit save when Netplay.SaveOnServerExit is true.
            Netplay.SaveOnServerExit = true;
            Netplay.Disconnect = true;
        });
    }

    public void MarkHeadlessRunning()
    {
        _headlessMode = true;
        _isRunning = true;
    }

    /// <summary>
    /// Installs direct OTAPI hooks and launches the Terraria 1.4.5.x dedicated server.
    /// Blocks until the Terraria dedicated server exits.
    /// </summary>
    public void LaunchTerrariaDedicatedServer(string[] cliArgs)
    {
        _headlessMode = false;
        string[] mergedArgs = BuildLaunchArgs(cliArgs);

        // Ensure OTAPI embedded resources (Ionic.Zip.CF.dll, etc.) and Terraria.Program.SavePath are
        // initialized BEFORE touching Terraria.Main or installing any hooks — required in pure Boulder mode.
        EnsureOtapiEnvironment(mergedArgs);

        // Install Boulder's early command interceptors BEFORE TSAPI attaches so native Boulder commands
        // (/happiness, /bplugins, /boulder, /tps, /profiler, etc.) run before TShock rejects them as unknown.
        InstallEarlyCommandHooks();

        // Attach TShock 6.x Legacy Plugin Compatibility Bridge (if enabled) so TSAPI loads ServerPlugins/
        bool bridged = _compatBridge.TryAttachBeforeLaunch(mergedArgs);

        InstallOtapiHooks();
        _isRunning = true;
        _events.Publish(new ServerStartingEvent(_config.Server.Port, _config.Server.MaxPlayers));

        _logger.LogInformation("Launching Terraria {Version} (protocol {Protocol}) dedicated server via Boulder OTAPI engine (port={Port}, maxPlayers={Max}, tileStorage={TileStorage}, legacyBridge={Bridge})...",
            Main.versionNumber, Main.curRelease, _config.Server.Port, _config.Server.MaxPlayers, _activeTileProvider, bridged);

        try
        {
            Terraria.Program.LaunchGame(mergedArgs);
        }
        finally
        {
            _isRunning = false;
            PublishStopping("Server exited.");
            UninstallOtapiHooks();
            _compatBridge.DeInitialize();
            _tileStorage?.Dispose();
            _events.Publish(new ServerStoppedEvent(_shutdownReason));
        }
    }

    public void PrepareEnvironment(string[] launchArgs) => EnsureOtapiEnvironment(launchArgs);

    private void EnsureOtapiEnvironment(string[] launchArgs)
    {
        InstallOtapiEmbeddedResourceResolver();

        if (string.IsNullOrWhiteSpace(Terraria.Program.SavePath))
        {
            string? explicitSaveDir = null;
            for (int i = 0; i < launchArgs.Length - 1; i++)
            {
                if (launchArgs[i].Equals("-savedirectory", StringComparison.OrdinalIgnoreCase))
                {
                    explicitSaveDir = launchArgs[i + 1];
                    break;
                }
            }

            string resolvedSavePath;
            if (!string.IsNullOrWhiteSpace(explicitSaveDir))
            {
                resolvedSavePath = explicitSaveDir;
            }
            else
            {
                try
                {
                    resolvedSavePath = ReLogic.OS.Platform.Get<ReLogic.OS.IPathService>().GetStoragePath("Terraria");
                }
                catch
                {
                    resolvedSavePath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                        "My Games",
                        "Terraria");
                }
            }

            Directory.CreateDirectory(resolvedSavePath);
            Terraria.Program.SavePath = resolvedSavePath;
            _logger.LogDebug("Initialized Terraria.Program.SavePath = '{SavePath}'.", resolvedSavePath);
        }

        InstallTileStorageProviderBeforeMainCctor();
    }

    private static void InstallOtapiEmbeddedResourceResolver()
    {
        if (Interlocked.Exchange(ref _embeddedResolverInstalled, 1) != 0)
        {
            return;
        }

        Assembly otapiAsm = typeof(Terraria.Program).Assembly;
        Assembly? ResolveEmbedded(string? simpleName)
        {
            if (string.IsNullOrWhiteSpace(simpleName))
            {
                return null;
            }

            Assembly? alreadyLoaded = AppDomain.CurrentDomain
                .GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase));
            if (alreadyLoaded is not null)
            {
                return alreadyLoaded;
            }

            string dll = simpleName + ".dll";
            string? resourceName = Array.Find(
                otapiAsm.GetManifestResourceNames(),
                n => n.EndsWith(dll, StringComparison.OrdinalIgnoreCase));
            if (resourceName is null)
            {
                return null;
            }

            using Stream? stream = otapiAsm.GetManifestResourceStream(resourceName);
            return stream is null ? null : AssemblyLoadContext.Default.LoadFromStream(stream);
        }

        AssemblyLoadContext.Default.Resolving += (_, name) => ResolveEmbedded(name.Name);
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) => ResolveEmbedded(new AssemblyName(args.Name).Name);
    }

    private void InstallTileStorageProviderBeforeMainCctor()
    {
        if (_tileHookInstalled || _config.Compat.EnableTShockPluginBridge)
        {
            return;
        }

        string requested = (_config.Engine?.TileStorage?.Provider ?? "compact").Trim().ToLowerInvariant();
        bool validate = _config.Engine?.TileStorage?.ValidateOnStartup ?? true;

        if (requested == "compact")
        {
            // Subscribe BEFORE any code (including ValidateSelf) can touch Terraria.Main..cctor()!
            _activeTileProvider = "compact";
            DefaultCollection<ITile>.OnCreateCollection += CreateConfiguredTileCollection;
            _tileHookInstalled = true;

            if (validate)
            {
                using var probe = new CompactTileStorage(8, 8);
                TileStorageValidationResult res = probe.ValidateSelf();
                if (!res.Passed)
                {
                    DefaultCollection<ITile>.OnCreateCollection -= CreateConfiguredTileCollection;
                    _activeTileProvider = "default";
                    _logger.LogError("CompactTileStorage startup self-validation FAILED ({Details}). Falling back safely to 'default' tile storage.", res.Details);
                    return;
                }

                _logger.LogInformation("Tile storage provider active: compact ({Details})", res.Details);
            }
            else
            {
                _logger.LogInformation("Tile storage provider active: compact (startup self-validation disabled by config).");
            }

            return;
        }

        if (requested != "default")
        {
            _logger.LogWarning("Unknown Engine.TileStorage.Provider '{Provider}'. Supported values: 'compact', 'default'. Falling back to 'default'.", requested);
        }

        _activeTileProvider = "default";
        _logger.LogInformation("Tile storage provider active: default (vanilla OTAPI DefaultCollection<ITile>).");
        _tileHookInstalled = true;
    }

    private ModFramework.ICollection<ITile> CreateConfiguredTileCollection(int width, int height, string source)
    {
        if (_activeTileProvider == "compact")
        {
            var storage = new CompactTileStorage(width, height, () => (Main.maxTilesX + 1, Main.maxTilesY + 1));
            _tileStorage = storage;
            return storage;
        }

        var fallback = new DefaultTileStorage(width, height);
        _tileStorage = fallback;
        return fallback;
    }

    private void InstallEarlyCommandHooks()
    {
        if (_earlyCommandHooksInstalled)
        {
            return;
        }

        Hooks.MessageBuffer.GetData += OnOtapiEarlyChatCommand;
        Hooks.Main.CommandProcess += OnOtapiConsoleCommand;
        _earlyCommandHooksInstalled = true;
    }

    private void InstallOtapiHooks()
    {
        if (_hooksInstalled)
        {
            return;
        }

        // 1. Direct OTAPI packet (inbound + outbound), UUID, WorldGen, and NPC hooks
        Hooks.MessageBuffer.GetData += OnOtapiGetData;
        Hooks.NetMessage.SendData += OnOtapiSendData;
        Hooks.NetMessage.SendBytes += OnOtapiSendBytes;
        Hooks.MessageBuffer.ClientUUIDReceived += OnOtapiClientUuid;
        Hooks.NPC.Spawn += OnOtapiNpcSpawn;
        Hooks.NPC.Killed += OnOtapiNpcKilled;
        Hooks.WorldGen.HardmodeTileUpdate += OnOtapiHardmodeTileUpdate;
        Hooks.WorldGen.Meteor += OnOtapiMeteor;

        ApplyGameplayTweaks();
        ConfigureGnsTransportCompatibility();

        // On the first player join vanilla starts a thread that JITs every type in OTAPI.dll. Some reference
        // assemblies a dedicated server does not ship, so Assembly.GetTypes() throws on that thread and kills
        // the process. A server does not need the preload (TSAPI disables it the same way).
        Main.SkipAssemblyLoad = true;

        // Guarantee Main.tile uses CompactTileStorage even if Terraria.Main..cctor() was triggered early
        if (!_compatBridge.IsActive && _activeTileProvider == "compact" && Main.tile is not CompactTileStorage)
        {
            var compact = new CompactTileStorage(
                Math.Max(1, Main.maxTilesX + 1),
                Math.Max(1, Main.maxTilesY + 1),
                () => (Main.maxTilesX + 1, Main.maxTilesY + 1));
            _tileStorage = compact;
            Main.tile = compact;
        }

        // 2. Direct OTAPI.Runtime detour hooks for 60 TPS tick, player greet/disconnect, chat, large-stack WorldGen & tile sizing/serialization
        On.Terraria.Main.DoUpdate += OnTerrariaDoUpdate;
        Main.OnTickForThirdPartySoftwareOnly += OnThirdPartyTick;
        On.Terraria.NetMessage.greetPlayer += OnTerrariaGreetPlayer;
        On.Terraria.RemoteClient.Reset += OnTerrariaRemoteClientReset;
        On.Terraria.Chat.ChatCommandProcessor.ProcessIncomingMessage += OnTerrariaIncomingChat;
        On.Terraria.WorldGen.serverLoadWorld += OnTerrariaServerLoadWorld;
        On.Terraria.WorldGen.clearWorld += OnTerrariaClearWorld;
        On.Terraria.IO.WorldFile.SaveWorldTiles += OnTerrariaSaveWorldTiles;
        On.Terraria.IO.WorldFile.LoadWorldTiles += OnTerrariaLoadWorldTiles;

        _hooksInstalled = true;
        ActivateApi2();
        _logger.LogInformation("Direct OTAPI {Version} hooks installed (tileStorage={TileStorage}, zero TSAPI/TShock layer).",
            typeof(Terraria.Program).Assembly.GetName().Version, _activeTileProvider);
    }

    private void UninstallOtapiHooks()
    {
        if (!_hooksInstalled)
        {
            return;
        }

        DeactivateApi2();
        Hooks.MessageBuffer.GetData -= OnOtapiGetData;
        Hooks.NetMessage.SendData -= OnOtapiSendData;
        Hooks.NetMessage.SendBytes -= OnOtapiSendBytes;
        Hooks.MessageBuffer.ClientUUIDReceived -= OnOtapiClientUuid;
        Hooks.NPC.Spawn -= OnOtapiNpcSpawn;
        Hooks.NPC.Killed -= OnOtapiNpcKilled;
        Hooks.WorldGen.HardmodeTileUpdate -= OnOtapiHardmodeTileUpdate;
        Hooks.WorldGen.Meteor -= OnOtapiMeteor;

        if (_earlyCommandHooksInstalled)
        {
            Hooks.MessageBuffer.GetData -= OnOtapiEarlyChatCommand;
            Hooks.Main.CommandProcess -= OnOtapiConsoleCommand;
            _earlyCommandHooksInstalled = false;
        }

        On.Terraria.Main.DoUpdate -= OnTerrariaDoUpdate;
        Main.OnTickForThirdPartySoftwareOnly -= OnThirdPartyTick;
        On.Terraria.NetMessage.greetPlayer -= OnTerrariaGreetPlayer;
        On.Terraria.RemoteClient.Reset -= OnTerrariaRemoteClientReset;
        On.Terraria.Chat.ChatCommandProcessor.ProcessIncomingMessage -= OnTerrariaIncomingChat;
        On.Terraria.WorldGen.serverLoadWorld -= OnTerrariaServerLoadWorld;
        On.Terraria.WorldGen.clearWorld -= OnTerrariaClearWorld;
        On.Terraria.IO.WorldFile.SaveWorldTiles -= OnTerrariaSaveWorldTiles;
        On.Terraria.IO.WorldFile.LoadWorldTiles -= OnTerrariaLoadWorldTiles;

        if (_tileHookInstalled)
        {
            DefaultCollection<ITile>.OnCreateCollection -= CreateConfiguredTileCollection;
            _tileHookInstalled = false;
        }

        _hooksInstalled = false;
    }

    /// <summary>
    /// Terraria 1.4.6.1 (OTAPI 3.3.15) enabled Valve GameNetworkingSockets (Netplay.UseGNS = true)
    /// via native P/Invoke to GNS_Wrapper.dll, which OTAPI 3.3.15 does not bundle and Steam only
    /// ships as 32-bit x86. Probe for a loadable native GNS_Wrapper matching process architecture
    /// and cleanly fall back to standard TCP (Netplay.UseGNS = false) when unavailable.
    /// </summary>
    private void ConfigureGnsTransportCompatibility()
    {
        FieldInfo? useGnsField = typeof(Netplay).GetField("UseGNS", BindingFlags.Static | BindingFlags.Public);
        if (useGnsField is null || useGnsField.FieldType != typeof(bool))
        {
            return; // Terraria 1.4.5.x (no GNS field)
        }

        if (NativeLibrary.TryLoad("GNS_Wrapper", typeof(OtapiServerEngine).Assembly, null, out nint handle))
        {
            NativeLibrary.Free(handle);
            _logger.LogInformation("Terraria 1.4.6+ native GNS_Wrapper detected for {Arch}; UDP/GNS + TCP listeners enabled.",
                RuntimeInformation.ProcessArchitecture);
            return;
        }

        useGnsField.SetValue(null, false);
        _logger.LogWarning(
            "Terraria 1.4.6+ native 'GNS_Wrapper' is unavailable for {Arch} (OTAPI 3.3.15 omits x64 binary). Disabled Netplay.UseGNS; standard Terraria TCP transport active.",
            RuntimeInformation.ProcessArchitecture);
    }

    private void OnTerrariaClearWorld(On.Terraria.WorldGen.orig_clearWorld orig)
    {
        if (!_compatBridge.IsActive && _tileStorage is CompactTileStorage compact && Main.maxTilesX > 0 && Main.maxTilesY > 0)
        {
            int targetW = Main.maxTilesX + 1;
            int targetH = Main.maxTilesY + 1;
            compact.ResizeOrClear(targetW, targetH);
            double mb = compact.EstimatedManagedBytes / (1024.0 * 1024.0);
            _logger.LogInformation("CompactTileStorage right-sized for world: {W}x{H} ({Mb:0.00} MB contiguous struct buffer, 0 GC refs).",
                targetW, targetH, mb);
        }

        orig();
    }

    private int OnTerrariaSaveWorldTiles(On.Terraria.IO.WorldFile.orig_SaveWorldTiles orig, BinaryWriter writer)
    {
        if (!_compatBridge.IsActive && Main.tile is CompactTileStorage compact &&
            CompactTileWorldSerializer.TrySaveWorldTiles(compact, writer, out int endPosition))
        {
            return endPosition;
        }

        return orig(writer);
    }

    private void OnTerrariaLoadWorldTiles(On.Terraria.IO.WorldFile.orig_LoadWorldTiles orig, BinaryReader reader, bool[] importance)
    {
        long startTs = Stopwatch.GetTimestamp();
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        int g0Before = GC.CollectionCount(0);

        bool usedFastPath = false;
        if (!_compatBridge.IsActive && Main.tile is CompactTileStorage compact)
        {
            usedFastPath = CompactTileWorldSerializer.TryLoadWorldTiles(compact, reader, importance);
        }

        if (!usedFastPath)
        {
            orig(reader, importance);
        }

        double elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
        double allocMb = (GC.GetAllocatedBytesForCurrentThread() - allocBefore) / (1024.0 * 1024.0);
        int dg0 = GC.CollectionCount(0) - g0Before;
        _logger.LogInformation(
            "World tiles loaded in {ElapsedMs:F1} ms (alloc={AllocMb:F2} MB, GC gen0=+{G0}, fastPath={FastPath}, tileStorage={Provider}).",
            elapsedMs, allocMb, dg0, usedFastPath, _activeTileProvider);
    }

    /// <summary>
    /// Runs Terraria's WorldGen/WorldLoad callback on a dedicated 16 MB stack thread instead of the
    /// default 1 MB .NET ThreadPool stack, preventing StackOverflowException during deep recursive
    /// OTAPI-wrapped WorldGen.nextCount flood fills.
    /// </summary>
    private Task OnTerrariaServerLoadWorld(On.Terraria.WorldGen.orig_serverLoadWorld orig)
    {
        _events.Publish(new WorldLoadingEvent(Main.worldPathName ?? string.Empty));

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                WorldGen.serverLoadWorldCallBack();
                OnWorldLoaded();
                tcs.TrySetResult();
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }, maxStackSize: 16 * 1024 * 1024)
        {
            Name = "Boulder.WorldGenLoad",
            IsBackground = true
        };
        thread.Start();
        return tcs.Task;
    }

    private void OnThirdPartyTick()
    {
        // When active players are connected, Main.DoUpdate invokes OnTickForThirdPartySoftwareOnly
        // internally — skip duplicating work when already inside OnTerrariaDoUpdate.
        if (_inDoUpdate)
        {
            return;
        }

        (Dispatcher as Boulder.Core.Threading.GameThreadDispatcher)?.BindMainThread();
        long tickStart = Stopwatch.GetTimestamp();
        double deltaMs = _lastTickTimestamp == 0
            ? 16.667
            : Stopwatch.GetElapsedTime(_lastTickTimestamp, tickStart).TotalMilliseconds;
        _lastTickTimestamp = tickStart;

        DrainMainThreadQueue();
        SanitizeWeatherState();

        _tickNumber++;
        _events.Publish(new ServerTickEvent(_tickNumber, deltaMs));
        OnApi2Tick();

        double tickDurationMs = Stopwatch.GetElapsedTime(tickStart).TotalMilliseconds;
        _profiler.RecordTick(tickDurationMs);
    }

    private void DrainMainThreadQueue()
    {
        while (_mainThreadQueue.TryDequeue(out Action? work))
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Main-thread dispatched action threw an exception.");
                PublishError("main-thread-queue", ex.Message, ex);
            }
        }
    }

    private void OnTerrariaDoUpdate(On.Terraria.Main.orig_DoUpdate orig, Main self, ref GameTime gameTime)
    {
        _inDoUpdate = true;
        (Dispatcher as Boulder.Core.Threading.GameThreadDispatcher)?.BindMainThread();
        long tickStart = Stopwatch.GetTimestamp();
        try
        {
            double deltaMs = _lastTickTimestamp == 0
                ? 16.667
                : Stopwatch.GetElapsedTime(_lastTickTimestamp, tickStart).TotalMilliseconds;
            _lastTickTimestamp = tickStart;

            DrainMainThreadQueue();
            SanitizeWeatherState();

            orig(self, ref gameTime);

            _tickNumber++;
            _events.Publish(new ServerTickEvent(_tickNumber, deltaMs));
            OnApi2Tick();

            // Periodic async SSC auto-save off the main thread
            int autoSaveTicks = Math.Max(1800, _config.Ssc.AutoSaveIntervalSeconds * 60);
            if (_ssc.IsEnabled && _tickNumber % autoSaveTicks == 0)
            {
                string worldName = Main.worldName ?? string.Empty;
                foreach (IBoulderPlayer player in OnlinePlayers)
                {
                    if (player.IsAuthenticated)
                    {
                        _ = SavePlayerSscBackgroundAsync(player, worldName);
                    }
                }
            }

            double tickDurationMs = Stopwatch.GetElapsedTime(tickStart).TotalMilliseconds;
            _profiler.RecordTick(tickDurationMs);
        }
        finally
        {
            _inDoUpdate = false;
        }
    }

    private void OnOtapiGetData(object? sender, Hooks.MessageBuffer.GetDataEventArgs args)
    {
        if (args.Result == HookResult.Cancel || args.Instance is null)
        {
            return;
        }

        int clientId = args.Instance.whoAmI;
        int payloadStart = args.ReadOffset;
        int payloadLen = Math.Max(0, args.Length - (payloadStart - args.Start));
        byte[] buf = args.Instance.readBuffer;

        if (payloadStart < 0 || payloadStart + payloadLen > buf.Length)
        {
            args.Result = HookResult.Cancel;
            return;
        }

        Span<byte> payload = buf.AsSpan(payloadStart, payloadLen);

        // Run zero-allocation middleware pipeline (Firewall + Plugins)
        if (!_packets.Execute(clientId, PacketDirection.Inbound, args.PacketId, payload, out string? reason))
        {
            args.Result = HookResult.Cancel;
            if (!string.IsNullOrEmpty(reason))
            {
                _logger.LogDebug("Dropped inbound packet {PacketId} from slot {Client}: {Reason}", args.PacketId, clientId, reason);
            }

            PublishRejected(clientId, PacketDirection.Inbound, args.PacketId, reason ?? "Cancelled by middleware.", "middleware");
            return;
        }

        if (!RunInboundRawStages(clientId, args.PacketId, payload))
        {
            args.Result = HookResult.Cancel;
            return;
        }

        // Built-in O(1) spatial region & TileEditEvent enforcement
        if (args.PacketId == (byte)PacketId.TileEdit &&
            CommonPacketParsers.TryParseTileEdit(payload, out TileEditPacket tileEdit))
        {
            OtapiPlayerAdapter? player = (uint)clientId < (uint)_players.Length ? _players[clientId] : null;
            if (player is not null)
            {
                if (!_compatBridge.IsActive && _config.Security.RequireLoginToBuild)
                {
                    if (!player.IsAuthenticated)
                    {
                        args.Result = HookResult.Cancel;
                        NetMessage.SendTileSquare(clientId, tileEdit.TileX, tileEdit.TileY, 1);
                        return;
                    }

                    if (!player.HasPermission("boulder.build"))
                    {
                        args.Result = HookResult.Cancel;
                        NetMessage.SendTileSquare(clientId, tileEdit.TileX, tileEdit.TileY, 1);
                        return;
                    }
                }

                if (!_regions.CanBuild(player, tileEdit.TileX, tileEdit.TileY, out RegionModel? blocking))
                {
                    args.Result = HookResult.Cancel;
                    NetMessage.SendTileSquare(clientId, tileEdit.TileX, tileEdit.TileY, 1);
                    player.SendMessage($"Region '{blocking?.Name}' is protected.", RgbaColor.Warning);
                    return;
                }

                var evt = new TileEditEvent(player, tileEdit.Action, tileEdit.TileX, tileEdit.TileY, tileEdit.Data, tileEdit.Flags);
                _events.Publish(evt);
                if (evt.IsCancelled)
                {
                    args.Result = HookResult.Cancel;
                    NetMessage.SendTileSquare(clientId, tileEdit.TileX, tileEdit.TileY, 1);
                }
            }
        }
        else if (args.PacketId == (byte)PacketId.PlayerSlot &&
            CommonPacketParsers.TryParsePlayerSlot(payload, out PlayerSlotPacket slotPkt))
        {
            OtapiPlayerAdapter? player = (uint)clientId < (uint)_players.Length ? _players[clientId] : null;
            if (player is not null)
            {
                _events.Publish(new PlayerInventoryChangeEvent(
                    player,
                    slotPkt.Slot,
                    slotPkt.ItemType,
                    slotPkt.Stack,
                    slotPkt.Prefix,
                    slotPkt.Favorited));
            }
        }

        if (args.Result != HookResult.Cancel && !RunInboundSemanticStage(clientId, args.PacketId, payload))
        {
            args.Result = HookResult.Cancel;
        }
    }

    private void OnOtapiClientUuid(object? sender, Hooks.MessageBuffer.ClientUUIDReceivedEventArgs args)
    {
        if (args.Instance is null)
        {
            return;
        }

        int slot = args.Instance.whoAmI;
        if ((uint)slot < (uint)_pendingUuids.Length)
        {
            string uuid = args.ClientUUID ?? string.Empty;
            _pendingUuids[slot] = uuid;
            if (_players[slot] is { } existing)
            {
                existing.ClientUuid = uuid;
            }
        }
    }

    private void OnTerrariaGreetPlayer(On.Terraria.NetMessage.orig_greetPlayer orig, int plr)
    {
        orig(plr);
        if ((uint)plr >= (uint)_players.Length)
        {
            return;
        }

        OtapiPlayerAdapter adapter = CreateAdapter(plr);
        string ip = adapter.IpAddress;
        string uuid = adapter.ClientUuid;
        _players[plr] = adapter;

        var joining = new PlayerJoiningEvent(plr, adapter.Name, ip, uuid);
        _events.Publish(joining);
        if (joining.IsCancelled)
        {
            adapter.Kick(joining.CancelReason ?? "Connection rejected by Boulder.");
            return;
        }

        // Non-blocking async ban verification
        _ = VerifyBansAsync(adapter);

        _events.Publish(new PlayerJoinedEvent(adapter));
        _events.Publish(new PlayerConnectedEvent(adapter));
        // Vanilla sends packet 129 (finished connecting) right before greetPlayer; clients never send it back.
        _events.Publish(new PlayerInitializedEvent(adapter));

        bool tshockHandlesMotd = _compatBridge.IsActive &&
            File.Exists(Path.Combine(AppContext.BaseDirectory, "tshock", "motd.txt"));
        if (!tshockHandlesMotd && !string.IsNullOrWhiteSpace(_config.Server.Motd))
        {
            string formattedMotd = FormatMotd(
                _config.Server.Motd,
                Main.worldName,
                _config.Server.Name,
                OnlinePlayers.Count,
                MaxPlayers,
                OnlinePlayers.Select(p => p.Name),
                _config.Server.CommandPrefix);
            adapter.SendMessage(formattedMotd, RgbaColor.Accent);
        }

        _logger.LogInformation("Player '{Name}' joined (slot={Slot}, ip={Ip}).", adapter.Name, plr, ip);
    }

    private OtapiPlayerAdapter CreateAdapter(int slot) => new(
        slot,
        _config.Security.DefaultGuestGroup,
        ExtractIpAddress(slot),
        _pendingUuids[slot] ?? string.Empty,
        _permissions,
        RunOnMainThread,
        _compatBridge.HasLegacyPermission);

    private void OnTerrariaRemoteClientReset(On.Terraria.RemoteClient.orig_Reset orig, RemoteClient self)
    {
        int slot = self.Id;
        if ((uint)slot < (uint)_players.Length)
        {
            OtapiPlayerAdapter? leaving = _players[slot];
            if (leaving is not null)
            {
                string name = leaving.Name;
                if (_ssc.IsEnabled && leaving.IsAuthenticated)
                {
                    _ = SavePlayerSscBackgroundAsync(leaving, Main.worldName ?? string.Empty);
                }

                _events.Publish(new PlayerDisconnectingEvent(slot, name, "Disconnected"));
                string address = leaving.IpAddress;
                _players[slot] = null;
                _pendingUuids[slot] = string.Empty;
                _firewall.ResetClient(slot);
                _events.Publish(new PlayerLeftEvent(slot, name, "Disconnected"));
                _events.Publish(new PlayerDisconnectedEvent(slot, name, "Disconnected"));
                _events.Publish(new ConnectionClosedEvent(slot, address, "Disconnected"));
                _logger.LogInformation("Player '{Name}' left (slot={Slot}).", name, slot);
            }
        }

        orig(self);
    }

    private void OnTerrariaIncomingChat(
        On.Terraria.Chat.ChatCommandProcessor.orig_ProcessIncomingMessage orig,
        ChatCommandProcessor self,
        ChatMessage message,
        int clientId)
    {
        OtapiPlayerAdapter? player = (uint)clientId < (uint)_players.Length ? _players[clientId] : null;
        string text = message?.Text ?? string.Empty;

        if (player is not null && !string.IsNullOrWhiteSpace(text))
        {
            string prefix = string.IsNullOrEmpty(_config.Server.CommandPrefix) ? "/" : _config.Server.CommandPrefix;
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                string cmdText = text[prefix.Length..];
                if (ShouldHandleInBoulder(cmdText))
                {
                    message?.Consume();
                    _ = DispatchPlayerCommandAsync(player, cmdText);
                    return;
                }

                // When legacy bridge is active, let TShock / ServerPlugins handle non-Boulder commands natively
                orig(self, message, clientId);
                return;
            }

            var chatEvt = new PlayerChatEvent(player, text);
            _events.Publish(chatEvt);
            if (chatEvt.IsCancelled)
            {
                message?.Consume();
                return;
            }

            if (message is not null && !string.Equals(chatEvt.Message, text, StringComparison.Ordinal))
            {
                message.Text = chatEvt.Message;
            }
        }

        orig(self, message, clientId);
    }

    /// <summary>
    /// Runs BEFORE TSAPI's MessageBuffer.GetData handler so in-game chat commands owned by Boulder
    /// (native plugins like /happiness or bridge-safe commands like /bplugins, /tps, /boulder)
    /// execute cleanly instead of being rejected by TShock as unknown commands.
    /// </summary>
    private void OnOtapiEarlyChatCommand(object? sender, Hooks.MessageBuffer.GetDataEventArgs args)
    {
        if (!_compatBridge.IsActive || args.Result == HookResult.Cancel || args.Instance is null ||
            args.PacketId != (byte)PacketId.LoadNetModule)
        {
            return;
        }

        int clientId = args.Instance.whoAmI;
        OtapiPlayerAdapter? player = (uint)clientId < (uint)_players.Length ? _players[clientId] : null;
        if (player is null)
        {
            return;
        }

        int payloadStart = args.ReadOffset;
        int payloadLen = Math.Max(0, args.Length - (payloadStart - args.Start));
        byte[] buf = args.Instance.readBuffer;
        if (payloadStart < 0 || payloadLen < 4 || payloadStart + payloadLen > buf.Length)
        {
            return;
        }

        ushort moduleId = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(payloadStart, 2));
        if (moduleId != NetManager.Instance.GetId<NetTextModule>())
        {
            return;
        }

        try
        {
            using var ms = new MemoryStream(buf, payloadStart + 2, payloadLen - 2, writable: false);
            using var br = new BinaryReader(ms);
            ChatMessage message = ChatMessage.Deserialize(br);
            string text = message?.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            string prefix = string.IsNullOrEmpty(_config.Server.CommandPrefix) ? "/" : _config.Server.CommandPrefix;
            string? cmdText = null;
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                cmdText = text[prefix.Length..];
            }
            else if (text.StartsWith('.') && prefix != ".")
            {
                cmdText = text[1..];
            }

            if (string.IsNullOrWhiteSpace(cmdText) || !ShouldHandleInBoulder(cmdText))
            {
                return;
            }

            args.Result = HookResult.Cancel;
            _ = DispatchPlayerCommandAsync(player, cmdText);
        }
        catch
        {
            // Fall through cleanly to normal NetTextModule handling on malformed payloads
        }
    }

    internal static string FormatMotd(
        string template,
        string? worldName,
        string serverName,
        int onlinePlayers,
        int maxPlayers,
        IEnumerable<string> playerNames,
        string? commandPrefix)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        string effectiveMap = !string.IsNullOrWhiteSpace(worldName)
            ? worldName
            : (!string.IsNullOrWhiteSpace(serverName) ? serverName : "Terraria");
        string effectiveServer = !string.IsNullOrWhiteSpace(serverName) ? serverName : effectiveMap;
        string effectivePrefix = string.IsNullOrEmpty(commandPrefix) ? "/" : commandPrefix;
        string playersList = string.Join(", ", playerNames);

        return template
            .Replace("%map%", effectiveMap, StringComparison.OrdinalIgnoreCase)
            .Replace("%world%", effectiveMap, StringComparison.OrdinalIgnoreCase)
            .Replace("%server%", effectiveServer, StringComparison.OrdinalIgnoreCase)
            .Replace("%onlineplayers%", onlinePlayers.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("%serverslots%", maxPlayers.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("%players%", playersList, StringComparison.OrdinalIgnoreCase)
            .Replace("%specifier%", effectivePrefix, StringComparison.OrdinalIgnoreCase);
    }

    private void OnOtapiConsoleCommand(object? sender, Hooks.Main.CommandProcessEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.Command))
        {
            return;
        }

        if (!ShouldHandleInBoulder(args.Command))
        {
            return;
        }

        var consoleSender = new ConsoleCommandSender("Console", _consoleHub);
        bool handled = _commands.DispatchAsync(consoleSender, args.Command).AsTask().GetAwaiter().GetResult();
        if (handled)
        {
            args.Result = HookResult.Cancel;
        }
    }

    private bool ShouldHandleInBoulder(string rawCommand)
    {
        if (!_compatBridge.IsActive)
        {
            return _commands.HasCommand(rawCommand);
        }

        string trimmed = rawCommand.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('.'))
        {
            trimmed = trimmed[1..].Trim();
        }

        int sp = trimmed.IndexOf(' ');
        string cmdName = (sp > 0 ? trimmed[..sp] : trimmed).ToLowerInvariant();
        if (cmdName.Length == 0 || !_commands.HasCommand(cmdName))
        {
            return false;
        }

        if (BridgeSafeBoulderCommands.Contains(cmdName))
        {
            return true;
        }

        if (_commands is Boulder.Core.Commands.CommandRegistry registry && registry.IsProviderCommand(cmdName))
        {
            return true;
        }

        // Always route native Boulder plugin commands (non-boulder.core) straight to Boulder!
        foreach (RegisteredCommandInfo info in _commands.GetAllCommands())
        {
            if (string.Equals(info.OwnerId, "boulder.core", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(info.Name, cmdName, StringComparison.OrdinalIgnoreCase) ||
                info.Aliases.Any(a => string.Equals(a, cmdName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private void OnOtapiSendData(object? sender, Hooks.NetMessage.SendDataEventArgs args)
    {
        if (args.Event == HookEvent.Before && args.MsgType == (int)PacketId.WorldInfo)
        {
            SanitizeWeatherState();
        }
    }

    /// <summary>
    /// Guards vanilla Terraria 1.4.5 clients against ArgumentOutOfRangeException in Main.UpdateWeather:
    /// vanilla computes rand.Next((int)(num5 * (2f - windSpeedTarget) / 2f)), which crashes any client
    /// if a plugin (e.g., Sandstorm/Challenger) or saved world sets windSpeedTarget >= 2f or maxRaining >= 2f.
    /// </summary>
    private void SanitizeWeatherState()
    {
        if (float.IsNaN(Main.windSpeedTarget) || float.IsInfinity(Main.windSpeedTarget) || Math.Abs(Main.windSpeedTarget) > 0.8f)
        {
            float bad = Main.windSpeedTarget;
            Main.windSpeedTarget = float.IsFinite(bad) ? Math.Clamp(bad, -0.8f, 0.8f) : 0f;
            _logger.LogWarning("Sanitized out-of-range windSpeedTarget ({Bad}) -> {Fixed} to prevent vanilla 1.4.5 client UpdateWeather crash.", bad, Main.windSpeedTarget);
        }

        if (float.IsNaN(Main.windSpeedCurrent) || float.IsInfinity(Main.windSpeedCurrent) || Math.Abs(Main.windSpeedCurrent) > 0.8f)
        {
            Main.windSpeedCurrent = float.IsFinite(Main.windSpeedCurrent) ? Math.Clamp(Main.windSpeedCurrent, -0.8f, 0.8f) : 0f;
        }

        if (float.IsNaN(Main.maxRaining) || float.IsInfinity(Main.maxRaining) || Main.maxRaining < 0f || Main.maxRaining > 1.0f)
        {
            float badRain = Main.maxRaining;
            Main.maxRaining = float.IsFinite(badRain) ? Math.Clamp(badRain, 0f, 1.0f) : 0f;
            _logger.LogWarning("Sanitized out-of-range maxRaining ({Bad}) -> {Fixed} to prevent vanilla 1.4.5 client UpdateWeather crash.", badRain, Main.maxRaining);
        }
    }

    private void OnOtapiSendBytes(object? sender, Hooks.NetMessage.SendBytesEventArgs args)
    {
        if (args.Result == HookResult.Cancel || args.Data is null || args.Size < 3)
        {
            return;
        }

        if (args.Offset < 0 || args.Offset + args.Size > args.Data.Length)
        {
            return;
        }

        byte packetId = args.Data[args.Offset + 2];
        ReadOnlySpan<byte> payload = args.Data.AsSpan(args.Offset + 3, args.Size - 3);
        if (!_packets.Execute(args.RemoteClient, PacketDirection.Outbound, packetId, payload, out string? reason))
        {
            args.Result = HookResult.Cancel;
            PublishRejected(args.RemoteClient, PacketDirection.Outbound, packetId, reason ?? "Cancelled by middleware.", "middleware");
            return;
        }

        RunOutboundStages(args, packetId);
    }

    private void OnOtapiHardmodeTileUpdate(object? sender, Hooks.WorldGen.HardmodeTileUpdateEventArgs args)
    {
        if (_config.Gameplay.DisableEvilBiomeSpread)
        {
            args.Result = HookResult.Cancel;
        }
    }

    private void OnOtapiMeteor(object? sender, Hooks.WorldGen.MeteorEventArgs args)
    {
        if (_config.Gameplay.DisableMeteorDrops)
        {
            args.Result = HookResult.Cancel;
            return;
        }

        if (_events.HasSubscribers<WorldEventStartEvent>())
        {
            var evt = new WorldEventStartEvent("meteor", args.X, args.Y);
            _events.Publish(evt);
            if (evt.IsCancelled)
            {
                args.Result = HookResult.Cancel;
            }
        }
    }

    private void ApplyGameplayTweaks()
    {
        if (_headlessMode)
        {
            return;
        }

        if (Math.Abs(_config.Gameplay.SpawnRateMultiplier - 1.0f) > 0.01f)
        {
            NPC.defaultSpawnRate = Math.Max(20, (int)(600 / _config.Gameplay.SpawnRateMultiplier));
        }

        if (Math.Abs(_config.Gameplay.MaxSpawnsMultiplier - 1.0f) > 0.01f)
        {
            NPC.defaultMaxSpawns = Math.Max(1, (int)(5 * _config.Gameplay.MaxSpawnsMultiplier));
        }
    }

    private void OnOtapiNpcSpawn(object? sender, Hooks.NPC.SpawnEventArgs args)
    {
        if (Main.npc is null || (uint)args.Index >= (uint)Main.npc.Length)
        {
            return;
        }

        NPC? npc = Main.npc[args.Index];
        if (npc is null)
        {
            return;
        }

        var evt = new NpcSpawnEvent(args.Index, npc.type, npc.position.X, npc.position.Y);
        _events.Publish(evt);
        if (evt.IsCancelled)
        {
            // NewNPC has already marked the slot active when this hook runs, and cancelling only skips the sync.
            npc.active = false;
            args.Result = HookResult.Cancel;
        }
    }

    private void OnOtapiNpcKilled(object? sender, Hooks.NPC.KilledEventArgs args)
    {
        if (args.Npc is null)
        {
            return;
        }

        if (_events.HasSubscribers<NpcDeathEvent>())
        {
            _events.Publish(new NpcDeathEvent(
                args.Npc.whoAmI,
                args.Npc.type,
                args.Npc.FullName,
                args.Npc.boss,
                args.Npc.Center.X,
                args.Npc.Center.Y,
                args.Npc.lastInteraction < 255 ? args.Npc.lastInteraction : -1));
        }

        _events.Publish(new NpcKilledEvent(
            args.Npc.whoAmI,
            args.Npc.type,
            args.Npc.FullName,
            args.Npc.boss,
            args.Npc.Center.X,
            args.Npc.Center.Y));
    }

    private async Task VerifyBansAsync(OtapiPlayerAdapter player)
    {
        try
        {
            BanRecord? ban = await _bans.FindActiveBanAsync(player.Name, player.IpAddress, player.ClientUuid).ConfigureAwait(false);
            if (ban is not null)
            {
                string exp = ban.ExpiresAtUtc.HasValue ? $" (expires {ban.ExpiresAtUtc:u})" : " (permanent)";
                player.Kick($"You are banned: {ban.Reason}{exp}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Async ban check failed for '{Player}'.", player.Name);
        }
    }

    private async Task DispatchPlayerCommandAsync(OtapiPlayerAdapter player, string cmdText)
    {
        try
        {
            if (_events.HasSubscribers<PlayerCommandEvent>())
            {
                int space = cmdText.IndexOf(' ');
                var evt = new PlayerCommandEvent(player, space > 0 ? cmdText[..space] : cmdText, cmdText);
                _events.Publish(evt);
                if (evt.IsCancelled)
                {
                    return;
                }

                cmdText = evt.RawCommand;
            }

            await _commands.DispatchAsync(player, cmdText).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error executing player command '{Command}' for '{Player}'.", cmdText, player.Name);
        }
    }

    private async Task SavePlayerSscBackgroundAsync(IBoulderPlayer player, string worldName)
    {
        try
        {
            await _ssc.SavePlayerAsync(player, worldName).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to auto-save SSC snapshot for '{Player}'.", player.Name);
        }
    }

    private string[] BuildLaunchArgs(string[] cliArgs)
    {
        var list = new List<string>(cliArgs);
        bool HasFlag(string f) => list.Any(a => string.Equals(a, f, StringComparison.OrdinalIgnoreCase));

        if (!HasFlag("-port"))
        {
            list.Add("-port");
            list.Add(_config.Server.Port.ToString());
        }

        if (!HasFlag("-maxplayers"))
        {
            list.Add("-maxplayers");
            list.Add(_config.Server.MaxPlayers.ToString());
        }

        if (!string.IsNullOrWhiteSpace(_config.Server.Password) && !HasFlag("-pass"))
        {
            list.Add("-pass");
            list.Add(_config.Server.Password);
        }

        if (!string.IsNullOrWhiteSpace(_config.Server.WorldPath) && !HasFlag("-world"))
        {
            list.Add("-world");
            list.Add(_config.Server.WorldPath);
        }

        return list.ToArray();
    }

    private static string ExtractIpAddress(int plr)
    {
        try
        {
            string? raw = Netplay.Clients?[plr]?.Socket?.GetRemoteAddress()?.ToString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "127.0.0.1";
            }

            int colon = raw.LastIndexOf(':');
            return colon > 0 ? raw[..colon] : raw;
        }
        catch
        {
            return "127.0.0.1";
        }
    }

    public void Dispose()
    {
        UninstallOtapiHooks();
        _compatBridge.Dispose();
    }
}
