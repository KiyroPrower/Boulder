using Boulder.Core.Configuration;
using Boulder.Engine.Api;
using Boulder.Engine.Otapi.QoL.Commands;
using Boulder.Engine.Otapi.QoL.Handlers;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Hooking;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Services;
using Boulder.Sdk.Threading;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Engine.Otapi.QoL;

/// <summary>
/// Built-in core Quality-of-Life service (27 vanilla-compatible modules) backed by <see cref="BoulderConfig.QoL"/>.
/// </summary>
public sealed class BoulderQoLService : IDisposable
{
    public const string OwnerId = "boulder.qol";

    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly IHookManager? _hooks;
    private readonly IEventBus _events;
    private readonly ICommandRegistry _commandsRegistry;
    private readonly BoulderConfig _rootConfig;
    private readonly string _configPath;
    private readonly PlayerQoLState?[] _playerStates = new PlayerQoLState?[Main.maxPlayers];

    private QoLSettings _config;
    private long _tickCounter;
    private bool _started;

    private BossRecapHandler? _bossRecap;
    private LootMagnetHandler? _lootMagnet;
    private StationAuraHandler? _stationAura;
    private TombstoneHandler? _tombstone;
    private SmartSleepHandler? _smartSleep;
    private KeepBuffsHandler? _keepBuffs;
    private InfiniteBuffsHandler? _infiniteBuffs;
    private ChestFinderHandler? _chestFinder;
    private BiomeSpreadHandler? _biomeSpread;
    private ChecklistHandler? _checklist;
    private NpcProtectionHandler? _npcProtection;
    private TeamBuffShareHandler? _teamBuffShare;
    private AutoDoorHandler? _autoDoors;
    private BossEventHandler? _bossEvents;
    private WorldTweaksHandler? _worldTweaks;
    private AutoReplantHandler? _autoReplant;
    private ArenaBuffsHandler? _arenaBuffs;
    private SpawnRateHandler? _spawnRate;
    private FastNpcArrivalHandler? _fastNpcArrival;
    private RadarWorldHandler? _radarWorld;
    private ExplosionShieldHandler? _explosionShield;
    private CritterProtectionHandler? _critterProtection;
    private FastGrowthHandler? _fastGrowth;
    private BonusLootHandler? _bonusLoot;
    private PortableNurseHandler? _portableNurse;
    private StructureLocatorHandler? _structureLocator;
    private HellevatorHandler? _hellevator;
    private QoLCommands? _commands;

    public BoulderQoLService(
        IBoulderServer server,
        IBoulderEngineAccess engine,
        IHookManager? hooks,
        IEventBus events,
        IRegionService regions,
        ICommandRegistry commandsRegistry,
        IGameThreadDispatcher? dispatcher,
        BoulderConfig config,
        string configPath,
        ILogger<BoulderQoLService> logger)
    {
        _context = new QoLHostContext(server, regions, logger, dispatcher);
        _engine = engine;
        _hooks = hooks;
        _events = events;
        _commandsRegistry = commandsRegistry;
        _rootConfig = config;
        _configPath = configPath;
        config.QoL ??= new QoLSettings();
        config.QoL.Normalize();
        _config = config.QoL;
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        InitializeHandlers();
        SeedOnlinePlayerStates();
        InstallManagedHooks();
        SubscribeEvents();
        _worldTweaks?.ApplySeasonalOverrides();

        _commands = CreateCommandModule();
        _commandsRegistry.RegisterModule(OwnerId, _commands);
        _context.Logger.LogInformation("[QoL] Built-in Quality-of-Life suite initialized (27 modules, /qol).");
    }

    public void Dispose()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        _events.UnsubscribeOwner(OwnerId);

        _npcProtection?.Unregister();
        _explosionShield?.Unregister();
        _biomeSpread?.Unregister();
        _worldTweaks?.Unregister();
        _spawnRate?.RestoreVanillaDefaults();

        _bossRecap?.Clear();
        _lootMagnet?.Clear();
        _autoDoors?.Clear();
        _bossEvents?.Clear();
        _autoReplant?.Clear();
        _hellevator?.Clear();
        Array.Clear(_playerStates);
        _commandsRegistry.UnregisterOwner(OwnerId);
    }

    private void InitializeHandlers()
    {
        _bossRecap = new BossRecapHandler(_context, _engine, () => _config);
        _lootMagnet = new LootMagnetHandler(_context, _engine, () => _config, GetOrCreatePlayerState);
        _stationAura = new StationAuraHandler(_context, _engine, () => _config, GetOrCreatePlayerState);
        _tombstone = new TombstoneHandler(() => _config, GetOrCreatePlayerState);
        _smartSleep = new SmartSleepHandler(_context, _engine, () => _config);
        _keepBuffs = new KeepBuffsHandler(_context, _engine, () => _config, GetOrCreatePlayerState);
        _infiniteBuffs = new InfiniteBuffsHandler(_context, _engine, () => _config, GetOrCreatePlayerState);
        _chestFinder = new ChestFinderHandler(_engine, () => _config);
        _biomeSpread = new BiomeSpreadHandler(_engine, () => _rootConfig, _context.Logger);
        _checklist = new ChecklistHandler(_engine, () => _config);
        _npcProtection = new NpcProtectionHandler(_engine, () => _config, _context.Logger);
        _teamBuffShare = new TeamBuffShareHandler(_context, _engine, () => _config, GetOrCreatePlayerState);
        _autoDoors = new AutoDoorHandler(_context, _engine, () => _config, GetOrCreatePlayerState);
        _bossEvents = new BossEventHandler(_context, _engine, () => _config);
        _worldTweaks = new WorldTweaksHandler(() => _config, () => _rootConfig.Gameplay, _context.Logger);
        _autoReplant = new AutoReplantHandler(_context, _engine, () => _config, GetOrCreatePlayerState);
        _arenaBuffs = new ArenaBuffsHandler(_context, _engine, () => _config, GetOrCreatePlayerState);
        _spawnRate = new SpawnRateHandler(_context, _engine, () => _config);
        _fastNpcArrival = new FastNpcArrivalHandler(_engine, () => _config);
        _radarWorld = new RadarWorldHandler(_engine, () => _config, () => _spawnRate);
        _explosionShield = new ExplosionShieldHandler(_context, _engine, () => _config);
        _critterProtection = new CritterProtectionHandler(_engine, () => _config, GetOrCreatePlayerState);
        _fastGrowth = new FastGrowthHandler(_context, _engine, () => _config);
        _bonusLoot = new BonusLootHandler(_engine, () => _config);
        _portableNurse = new PortableNurseHandler(_engine, () => _config, GetOrCreatePlayerState);
        _structureLocator = new StructureLocatorHandler(_engine, () => _config, GetOrCreatePlayerState);
        _hellevator = new HellevatorHandler(_context, _engine, () => _config);
    }

    private QoLCommands CreateCommandModule() => new(
        _context,
        () => _config,
        GetOrCreatePlayerState,
        () => _tickCounter,
        () => _smartSleep,
        () => _chestFinder,
        () => _checklist,
        () => _bossEvents,
        () => _spawnRate,
        () => _radarWorld,
        () => _portableNurse,
        () => _structureLocator,
        () => _hellevator,
        ReloadConfig);

    private void InstallManagedHooks()
    {
        if (_hooks is null)
        {
            _context.Logger.LogWarning("[QoL] IHookManager is unavailable; Layer 3 detours are disabled.");
            return;
        }

        _npcProtection?.Register(_hooks, OwnerId);
        _explosionShield?.Register(_hooks, OwnerId);
        _biomeSpread?.Register(_hooks, OwnerId);
        _worldTweaks?.Register(_hooks, OwnerId);
    }

    private void SubscribeEvents()
    {
        Subscribe<ServerTickEvent>(OnServerTick);
        Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        Subscribe<NpcHurtEvent>(OnNpcHurt);
        Subscribe<NpcDeathEvent>(OnNpcDeath);
        Subscribe<NpcSpawnEvent>(OnNpcSpawn);
        Subscribe<ProjectileSpawnEvent>(OnProjectileSpawn);
        Subscribe<PlayerItemDropEvent>(OnPlayerItemDrop);
        Subscribe<PlayerBuffApplyEvent>(OnPlayerBuffApply);
        Subscribe<PlayerBuffRemoveEvent>(OnPlayerBuffRemove);
        Subscribe<PlayerDeathEvent>(OnPlayerDeath);
        Subscribe<PlayerRespawnEvent>(OnPlayerRespawn);
        Subscribe<WorldTileBreakEvent>(OnWorldTileBreak);
    }

    private void Subscribe<TEvent>(Action<TEvent> handler) where TEvent : BoulderEvent
        => _events.Subscribe(OwnerId, handler);

    private void SeedOnlinePlayerStates()
    {
        foreach (IBoulderPlayer player in _context.Server.OnlinePlayers)
        {
            if (player.Index >= 0 && player.Index < _playerStates.Length)
            {
                _playerStates[player.Index] = CreateDefaultPlayerState();
            }
        }
    }

    private PlayerQoLState CreateDefaultPlayerState() => new(
        _config.LootAndBuffs.DefaultMagnetMode,
        _config.World.DefaultBlockTombstones,
        _config.LootAndBuffs.DefaultStationAuraEnabled,
        _config.LootAndBuffs.DefaultKeepBuffsOnDeath,
        _config.LootAndBuffs.DefaultInfiniteBuffsEnabled,
        _config.LootAndBuffs.DefaultTeamBuffShareEnabled,
        _config.World.DefaultAutoDoorsEnabled,
        _config.World.DefaultAutoReplantEnabled,
        _config.LootAndBuffs.DefaultArenaBuffsEnabled,
        _config.NpcsAndSpawns.DefaultCritterProtectionEnabled);

    private PlayerQoLState? GetOrCreatePlayerState(int playerIndex)
    {
        if (playerIndex < 0 || playerIndex >= _playerStates.Length)
        {
            return null;
        }

        return _playerStates[playerIndex] ??= CreateDefaultPlayerState();
    }

    private void OnPlayerJoined(PlayerJoinedEvent evt)
    {
        if (evt.Player.Index >= 0 && evt.Player.Index < _playerStates.Length)
        {
            _playerStates[evt.Player.Index] = CreateDefaultPlayerState();
        }
    }

    private void OnPlayerLeft(PlayerLeftEvent evt)
    {
        if (evt.PlayerIndex >= 0 && evt.PlayerIndex < _playerStates.Length)
        {
            _playerStates[evt.PlayerIndex] = null;
        }
    }

    private void OnServerTick(ServerTickEvent _)
    {
        _tickCounter++;

        _lootMagnet?.Tick(_tickCounter);
        _stationAura?.Tick(_tickCounter);
        _smartSleep?.Tick(_tickCounter);
        _keepBuffs?.Tick(_tickCounter);
        _infiniteBuffs?.Tick(_tickCounter);
        _teamBuffShare?.Tick(_tickCounter);
        _autoDoors?.Tick(_tickCounter);
        _bossEvents?.Tick(_tickCounter);
        _worldTweaks?.Tick(_tickCounter);
        _autoReplant?.Tick(_tickCounter);
        _arenaBuffs?.Tick(_tickCounter);
        _spawnRate?.Tick(_tickCounter);
        _fastNpcArrival?.Tick(_tickCounter);
        _fastGrowth?.Tick(_tickCounter);
        _hellevator?.Tick();

        if (_tickCounter % 300 == 0)
        {
            _bossRecap?.CleanupStaleFights();
        }
    }

    private void OnNpcHurt(NpcHurtEvent evt)
    {
        _critterProtection?.OnNpcHurt(evt);
        if (!evt.IsCancelled)
        {
            _bossRecap?.OnNpcHurt(evt);
        }
    }

    private void OnNpcDeath(NpcDeathEvent evt)
    {
        _bossRecap?.OnNpcDeath(evt);
        _bossEvents?.OnNpcDeath(evt);
        _bonusLoot?.OnNpcDeath(evt);
    }

    private void OnNpcSpawn(NpcSpawnEvent evt) => _bossEvents?.OnNpcSpawn(evt);

    private void OnProjectileSpawn(ProjectileSpawnEvent evt) => _tombstone?.OnProjectileSpawn(evt);

    private void OnPlayerItemDrop(PlayerItemDropEvent evt) => _lootMagnet?.OnPlayerItemDrop(evt, _tickCounter);

    private void OnPlayerBuffApply(PlayerBuffApplyEvent evt) => _keepBuffs?.OnPlayerBuffApply(evt, _tickCounter);

    private void OnPlayerBuffRemove(PlayerBuffRemoveEvent evt) => _keepBuffs?.OnPlayerBuffRemove(evt);

    private void OnPlayerDeath(PlayerDeathEvent evt) => _keepBuffs?.OnPlayerDeath(evt, _tickCounter);

    private void OnPlayerRespawn(PlayerRespawnEvent evt) => _keepBuffs?.OnPlayerRespawn(evt, _tickCounter);

    private void OnWorldTileBreak(WorldTileBreakEvent evt) => _autoReplant?.OnWorldTileBreak(evt, _tickCounter);

    private bool ReloadConfig()
    {
        try
        {
            BoulderConfig reloaded = BoulderConfig.LoadOrCreate(_configPath);
            _rootConfig.QoL = reloaded.QoL;
            _config = reloaded.QoL;

            if (!_config.NpcsAndSpawns.EnableSpawnRateControl)
            {
                _spawnRate?.RestoreVanillaDefaults();
            }

            _worldTweaks?.ApplySeasonalOverrides();
            return true;
        }
        catch (Exception ex)
        {
            _context.Logger.LogError(ex, "[QoL] Error reloading boulder.json configuration.");
            return false;
        }
    }
}
