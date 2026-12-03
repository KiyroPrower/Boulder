using Boulder.Engine.Api;
using Boulder.Hooking;
using Boulder.Plugin.SmartQoL.Commands;
using Boulder.Plugin.SmartQoL.Configuration;
using Boulder.Plugin.SmartQoL.Handlers;
using Boulder.Plugin.SmartQoL.Models;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.SmartQoL;

public sealed class SmartQoLPlugin : BoulderPluginBase
{
    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private PluginConfig _config = new();
    private readonly PlayerQoLState?[] _playerStates = new PlayerQoLState?[Main.maxPlayers];
    private long _tickCounter;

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

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.smartqol",
        "SmartQoL",
        new Version(2, 2, 0),
        "SmartQoL / Casa",
        "Comprehensive vanilla-compatible QoL suite (27 modules) inspired by top Steam Workshop tModLoader QoL mods.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();
        _config = LoadAndNormalizeConfig(context);

        if (_engine is not null)
        {
            InitializeHandlers(context, _engine);
            SeedOnlinePlayerStates(context);
            InstallManagedHooks(context, _engine);
            SubscribeEvents(context);
            _worldTweaks?.ApplySeasonalOverrides();
        }
        else
        {
            context.Logger.LogWarning("[SmartQoL] IBoulderEngineAccess is unavailable; engine-backed modules are inactive.");
        }

        _commands = CreateCommandModule(context);
        context.RegisterCommands(_commands);

        context.Logger.LogInformation("[SmartQoL] v{Version} initialized (27 QoL modules loaded).", Metadata.Version);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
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

        ResetHandlerReferences();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    private void InitializeHandlers(IPluginContext context, IBoulderEngineAccess engine)
    {
        _bossRecap = new BossRecapHandler(context, engine, () => _config);
        _lootMagnet = new LootMagnetHandler(context, engine, () => _config, GetOrCreatePlayerState);
        _stationAura = new StationAuraHandler(context, engine, () => _config, GetOrCreatePlayerState);
        _tombstone = new TombstoneHandler(() => _config, GetOrCreatePlayerState);
        _smartSleep = new SmartSleepHandler(context, engine, () => _config);
        _keepBuffs = new KeepBuffsHandler(context, engine, () => _config, GetOrCreatePlayerState);
        _infiniteBuffs = new InfiniteBuffsHandler(context, engine, () => _config, GetOrCreatePlayerState);
        _chestFinder = new ChestFinderHandler(engine, () => _config);
        _biomeSpread = new BiomeSpreadHandler(engine, () => _config, context.Logger);
        _checklist = new ChecklistHandler(engine, () => _config);
        _npcProtection = new NpcProtectionHandler(engine, () => _config, context.Logger);
        _teamBuffShare = new TeamBuffShareHandler(context, engine, () => _config, GetOrCreatePlayerState);
        _autoDoors = new AutoDoorHandler(context, engine, () => _config, GetOrCreatePlayerState);
        _bossEvents = new BossEventHandler(context, engine, () => _config);
        _worldTweaks = new WorldTweaksHandler(() => _config, context.Logger);
        _autoReplant = new AutoReplantHandler(context, engine, () => _config, GetOrCreatePlayerState);
        _arenaBuffs = new ArenaBuffsHandler(context, engine, () => _config, GetOrCreatePlayerState);
        _spawnRate = new SpawnRateHandler(context, engine, () => _config);
        _fastNpcArrival = new FastNpcArrivalHandler(engine, () => _config);
        _radarWorld = new RadarWorldHandler(engine, () => _config, () => _spawnRate);
        _explosionShield = new ExplosionShieldHandler(context, engine, () => _config);
        _critterProtection = new CritterProtectionHandler(engine, () => _config, GetOrCreatePlayerState);
        _fastGrowth = new FastGrowthHandler(context, engine, () => _config);
        _bonusLoot = new BonusLootHandler(engine, () => _config);
        _portableNurse = new PortableNurseHandler(engine, () => _config, GetOrCreatePlayerState);
        _structureLocator = new StructureLocatorHandler(engine, () => _config, GetOrCreatePlayerState);
        _hellevator = new HellevatorHandler(context, engine, () => _config);
    }

    private QoLCommands CreateCommandModule(IPluginContext context) => new(
        context,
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

    private void InstallManagedHooks(IPluginContext context, IBoulderEngineAccess engine)
    {
        IHookManager? hooks = context.Services.GetService<IHookManager>() ?? engine.Hooks;
        if (hooks is null)
        {
            context.Logger.LogWarning("[SmartQoL] IHookManager is unavailable; Layer 3 detours are disabled.");
            return;
        }

        _npcProtection?.Register(hooks, Metadata.Id);
        _explosionShield?.Register(hooks, Metadata.Id);
        _biomeSpread?.Register(hooks, Metadata.Id);
        _worldTweaks?.Register(hooks, Metadata.Id);
    }

    private void SubscribeEvents(IPluginContext context)
    {
        context.Subscribe<ServerTickEvent>(OnServerTick);
        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.Subscribe<NpcHurtEvent>(OnNpcHurt);
        context.Subscribe<NpcDeathEvent>(OnNpcDeath);
        context.Subscribe<NpcSpawnEvent>(OnNpcSpawn);
        context.Subscribe<ProjectileSpawnEvent>(OnProjectileSpawn);
        context.Subscribe<PlayerItemDropEvent>(OnPlayerItemDrop);
        context.Subscribe<PlayerBuffApplyEvent>(OnPlayerBuffApply);
        context.Subscribe<PlayerBuffRemoveEvent>(OnPlayerBuffRemove);
        context.Subscribe<PlayerDeathEvent>(OnPlayerDeath);
        context.Subscribe<PlayerRespawnEvent>(OnPlayerRespawn);
        context.Subscribe<WorldTileBreakEvent>(OnWorldTileBreak);
    }

    private void SeedOnlinePlayerStates(IPluginContext context)
    {
        foreach (IBoulderPlayer player in context.Server.OnlinePlayers)
        {
            if (player.Index >= 0 && player.Index < _playerStates.Length)
            {
                _playerStates[player.Index] = CreateDefaultPlayerState();
            }
        }
    }

    private PlayerQoLState CreateDefaultPlayerState() => new(
        _config.DefaultMagnetMode,
        _config.DefaultBlockTombstones,
        _config.DefaultStationAuraEnabled,
        _config.DefaultKeepBuffsOnDeath,
        _config.DefaultInfiniteBuffsEnabled,
        _config.DefaultTeamBuffShareEnabled,
        _config.DefaultAutoDoorsEnabled,
        _config.DefaultAutoReplantEnabled,
        _config.DefaultArenaBuffsEnabled,
        _config.DefaultCritterProtectionEnabled);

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
        IPluginContext? context = _context;
        if (context is null)
        {
            return false;
        }

        try
        {
            _config = LoadAndNormalizeConfig(context);
            if (!_config.EnableSpawnRateControl)
            {
                _spawnRate?.RestoreVanillaDefaults();
            }

            _worldTweaks?.ApplySeasonalOverrides();
            return true;
        }
        catch (Exception ex)
        {
            context.Logger.LogError(ex, "[SmartQoL] Error reloading configuration.");
            return false;
        }
    }

    private static PluginConfig LoadAndNormalizeConfig(IPluginContext context)
    {
        PluginConfig loaded = context.LoadConfig<PluginConfig>(PluginConfig.FileName);
        loaded.Normalize();
        context.SaveConfig(loaded, PluginConfig.FileName);
        return loaded;
    }

    private void ResetHandlerReferences()
    {
        _bossRecap = null;
        _lootMagnet = null;
        _stationAura = null;
        _tombstone = null;
        _smartSleep = null;
        _keepBuffs = null;
        _infiniteBuffs = null;
        _chestFinder = null;
        _biomeSpread = null;
        _checklist = null;
        _npcProtection = null;
        _teamBuffShare = null;
        _autoDoors = null;
        _bossEvents = null;
        _worldTweaks = null;
        _autoReplant = null;
        _arenaBuffs = null;
        _spawnRate = null;
        _fastNpcArrival = null;
        _radarWorld = null;
        _explosionShield = null;
        _critterProtection = null;
        _fastGrowth = null;
        _bonusLoot = null;
        _portableNurse = null;
        _structureLocator = null;
        _hellevator = null;
        _commands = null;
    }
}
