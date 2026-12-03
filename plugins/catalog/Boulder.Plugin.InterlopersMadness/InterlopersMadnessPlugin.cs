using Boulder.Engine.Api;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.InterlopersMadness;

public sealed class InterlopersMadnessPlugin : BoulderPluginBase
{
    private readonly BuffTracker _buffs = new();
    private readonly List<IFeature> _features = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private BossTracker? _bossTracker;
    private MadnessConfig _config = new();
    private long _tick;
    private int _ticksSinceCheck;
    private bool _faulted;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.interlopersmadness",
        "InterlopersMadness",
        new Version(1, 2, 1),
        "Casa",
        "Biomes, cactus, ice and chlorophyte punish the players, some enemies get auras and new abilities, and a boss fight tracker reports who did what.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        BiomeCurses biomeCurses = new(_buffs);
        CactusThorns cactusThorns = new(_engine);
        IceTouch iceTouch = new(_engine, context.Server, _buffs);
        ChlorophyteSpores chlorophyteSpores = new(_engine);
        BossTracker bossTracker = new(_engine, context);
        EnemyAuras enemyAuras = new(_engine, context.Server, _buffs);
        WraithDodge wraithDodge = new(_engine);
        WanderingEyeSplit wanderingEyeSplit = new(_engine);
        WerewolfDash werewolfDash = new(_engine, context.Server);

        _bossTracker = bossTracker;
        _features.Clear();
        _features.AddRange(
        [
            biomeCurses,
            cactusThorns,
            iceTouch,
            chlorophyteSpores,
            bossTracker,
            enemyAuras,
            wraithDodge,
            wanderingEyeSplit,
            werewolfDash
        ]);

        LoadConfig(context);
        SubscribeEvents(context, iceTouch, chlorophyteSpores, bossTracker, wraithDodge, wanderingEyeSplit);
        context.RegisterCommands(this);

        if (_engine is null)
        {
            context.Logger.LogWarning("[InterlopersMadness] IBoulderEngineAccess is unavailable (headless mode); gameplay features are inactive.");
        }

        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _buffs.ClearAll();
        for (int i = 0; i < _features.Count; i++)
        {
            _features[i].Clear();
        }

        _features.Clear();
        _bossTracker = null;
        _engine = null;
        _context = null;
        _tick = 0L;
        _ticksSinceCheck = 0;
        _faulted = false;
        return ValueTask.CompletedTask;
    }

    [Command(
        "madness",
        Permission = Perms.Reload,
        Description = "Reload the config, or list the features and whether each is on.",
        Usage = "/madness reload | status")]
    public void MadnessCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        string subcommand = ctx.ArgOrDefault(0).ToLowerInvariant();
        if (subcommand == "reload")
        {
            LoadConfig(context);
            ctx.ReplySuccess("InterlopersMadness config reloaded (problems, if any, are in the server console).");
            return;
        }

        if (subcommand == "status")
        {
            ctx.ReplyInfo(
                $"InterlopersMadness is {(_config.Enabled ? "on" : "off")}, check every {_config.CheckIntervalTicks} ticks, buff leeway {_config.RefreshLeewayTicks} ticks.");
            for (int i = 0; i < _features.Count; i++)
            {
                IFeature feature = _features[i];
                ctx.ReplyInfo($"{feature.Name}: {(feature.Enabled ? "on" : "off")}");
            }

            return;
        }

        ctx.ReplyError("Usage: /madness reload | status");
    }

    [Command(
        "bossstats",
        Permission = Perms.BossStats,
        Description = "Boss fight summary, the fight list, or one player's detailed stats.",
        Usage = "/bossstats [live | list | <fight#>] [player]")]
    public void BossStatsCommand(CommandContext ctx) =>
        _bossTracker?.HandleCommand(ctx);

    private void SubscribeEvents(
        IPluginContext context,
        IceTouch iceTouch,
        ChlorophyteSpores chlorophyteSpores,
        BossTracker bossTracker,
        WraithDodge wraithDodge,
        WanderingEyeSplit wanderingEyeSplit)
    {
        context.Subscribe<ServerTickEvent>(OnServerTick);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);

        context.Subscribe<TileEditEvent>(iceTouch.OnTileEdit, EventPriority.Monitor);
        context.Subscribe<TileEditEvent>(chlorophyteSpores.OnTileEdit, EventPriority.Monitor);

        context.Subscribe<NpcHurtEvent>(wraithDodge.OnNpcHurt, EventPriority.Normal);
        context.Subscribe<NpcHurtEvent>(bossTracker.OnNpcHurt, EventPriority.Monitor);

        context.Subscribe<NpcLootEvent>(wanderingEyeSplit.OnNpcLoot, EventPriority.High);
        context.Subscribe<NpcSpawnEvent>(wanderingEyeSplit.OnNpcSpawn, EventPriority.Monitor);

        context.Subscribe<NpcKilledEvent>(bossTracker.OnNpcKilled, EventPriority.Monitor);
        context.Subscribe<PlayerHurtEvent>(bossTracker.OnPlayerHurt, EventPriority.Monitor);
        context.Subscribe<PlayerDeathEvent>(bossTracker.OnPlayerDeath, EventPriority.Monitor);

        if (context.PacketService is not null)
        {
            context.PacketService.RegisterFilter(Metadata.Id, bossTracker.OnPacketFilter, priority: int.MaxValue);
        }
        else
        {
            context.Logger.LogWarning("[InterlopersMadness] IPacketService is unavailable; BossTracker cross-player heal tracking is inactive.");
        }
    }

    private void LoadConfig(IPluginContext context)
    {
        MadnessConfig loaded;
        try
        {
            loaded = context.LoadConfig<MadnessConfig>();
        }
        catch (Exception ex)
        {
            context.Logger.LogError(ex, "[InterlopersMadness] Could not read config, using defaults.");
            loaded = new MadnessConfig();
        }

        foreach (string warning in loaded.Sanitize(BuffID.Count, TileID.Count, NPCID.Count))
        {
            context.Logger.LogWarning("[InterlopersMadness] Config: {Warning}", warning);
        }

        for (int i = 0; i < _features.Count; i++)
        {
            _features[i].Reload(loaded);
        }

        _config = loaded;
        _buffs.LeewayTicks = loaded.RefreshLeewayTicks;
        _ticksSinceCheck = 0;
        _faulted = false;

        int enabledCount = _features.Count(f => f.Enabled);
        context.Logger.LogInformation(
            "[InterlopersMadness] Config loaded: {EnabledCount} of {TotalCount} features on, check every {Interval} ticks.",
            enabledCount,
            _features.Count,
            loaded.CheckIntervalTicks);
    }

    private void OnPlayerLeft(PlayerLeftEvent evt)
    {
        if (evt.PlayerIndex < 0 || evt.PlayerIndex >= 256)
        {
            return;
        }

        _buffs.Clear(evt.PlayerIndex);
        for (int i = 0; i < _features.Count; i++)
        {
            _features[i].PlayerLeft(evt.PlayerIndex);
        }
    }

    private void OnServerTick(ServerTickEvent _)
    {
        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        if (_faulted || !_config.Enabled || context is null || engine is null)
        {
            return;
        }

        _tick++;
        _buffs.Now = _tick;

        try
        {
            for (int i = 0; i < _features.Count; i++)
            {
                _features[i].Update(_tick);
            }

            if (++_ticksSinceCheck < _config.CheckIntervalTicks)
            {
                return;
            }

            _ticksSinceCheck = 0;
            TickOnlinePlayers(context.Server, engine.Players);
        }
        catch (Exception ex)
        {
            _faulted = true;
            context.Logger.LogError(ex, "[InterlopersMadness] Stopped after an error, use /madness reload to restart.");
        }
    }

    private void TickOnlinePlayers(IBoulderServer server, Player[] nativePlayers)
    {
        IReadOnlyList<IBoulderPlayer> online = server.OnlinePlayers;
        for (int i = 0; i < online.Count; i++)
        {
            IBoulderPlayer player = online[i];
            int idx = player.Index;
            if (!player.IsConnected || (uint)idx >= (uint)nativePlayers.Length)
            {
                continue;
            }

            Player nativePlayer = nativePlayers[idx];
            if (nativePlayer is null || !nativePlayer.active)
            {
                continue;
            }

            if (nativePlayer.dead)
            {
                _buffs.Clear(idx);
                continue;
            }

            for (int j = 0; j < _features.Count; j++)
            {
                IFeature feature = _features[j];
                if (feature.Enabled)
                {
                    feature.Tick(player, nativePlayer);
                }
            }
        }
    }
}
