using System.Collections.Concurrent;
using System.Diagnostics;
using Boulder.Engine.Api;
using Boulder.Hooking;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Extensibility;
using Boulder.Sdk.Gameplay;
using Boulder.Sdk.Models;
using Boulder.Sdk.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Api2Probe;

/// <summary>
/// Drives real engine methods and checks the observable engine state. Phase 1 runs with no players;
/// phase 2 observes the packets sent by scripts/api2_protocol_client.py and then stops the server.
/// </summary>
public sealed class Api2ProbePlugin : BoulderPluginBase, ICombatRuleProvider, INpcAiProvider, IItemProcessor
{
    private const int Zombie = 3;
    private const int BlueSlime = 1;
    private const int WoodenArrow = 1;
    private const int PlaceX = 700;
    private const int PlaceY = 100;

    private readonly ConcurrentDictionary<string, int> _seen = new();
    private IPluginContext _context = null!;
    private IBoulderEngineAccess _engine = null!;
    private int _passed;
    private int _failed;
    private int _ticks;
    private int _combatMultiplier = 1;
    private bool _driveAi;
    private int _lastHealSeen = -1;
    private Task<ServerStateSnapshot>? _snapshot;
    private Task<bool>? _dispatched;
    private Task? _reload;

    public override PluginMetadata Metadata { get; } =
        new("boulder.api2.probe", "Boulder API 2.0 Probe", new Version(1, 0, 0), "Boulder Team");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetRequiredService<IBoulderEngineAccess>();

        Count<ServerStartedEvent>();
        Count<WorldLoadedEvent>();
        Count<NpcSpawnAttemptEvent>(e => { if (e.NpcType == BlueSlime && e.X == 16) e.Cancel("probe"); });
        Count<NpcAiUpdateEvent>();
        Count<NpcHurtEvent>();
        Count<NpcDropEvent>();
        Count<NpcDeathEvent>();
        Count<ProjectileSpawnEvent>(e => e.Damage = 77);
        Count<ProjectileUpdateEvent>();
        Count<ProjectileKillEvent>();
        Count<ItemCreateEvent>();
        Count<WorldSavingEvent>();
        Count<WorldSavedEvent>();
        Count<WorldWeatherUpdateEvent>();
        Count<ConnectionEstablishedEvent>();
        Count<ProtocolValidationEvent>();
        Count<PlayerConnectingEvent>();
        Count<PacketReceivedEvent>();
        Count<PacketSendingEvent>();
        Count<PacketSentEvent>();
        Count<PlayerSpawnEvent>();
        Count<PlayerConnectedEvent>();
        Count<WorldTileBreakEvent>(e => context.Logger.LogInformation("[PROBE] saw break at {X},{Y}", e.TileX, e.TileY));
        Count<WorldTilePlaceEvent>(e => { if (e.TileX == PlaceX) e.TileType = 1; });
        Count<PlayerHealEvent>(e => _lastHealSeen = e.Amount);
        Count<PlayerTeamChangeEvent>(e => e.Cancel("probe"));
        Count<PlayerDisconnectedEvent>();

        context.GameplayRules!.RegisterCombatRule(Metadata.Id, this);
        context.GameplayRules.RegisterNpcAiProvider(Metadata.Id, this);
        context.Extensibility!.RegisterProvider<IItemProcessor>(Metadata.Id, this);

        context.Subscribe<ServerTickEvent>(_ => OnTick());
        context.Subscribe<PlayerDisconnectedEvent>(_ => Finish(), EventPriority.Monitor);
        return ValueTask.CompletedTask;
    }

    private void Count<T>(Action<T>? handler = null) where T : BoulderEvent =>
        _context.Subscribe<T>(e =>
        {
            _seen.AddOrUpdate(typeof(T).Name, 1, (_, n) => n + 1);
            handler?.Invoke(e);
        });

    private int Seen<T>() => _seen.GetValueOrDefault(typeof(T).Name);

    public void EvaluateDamage(CombatDamageContext context)
    {
        if (context.CombatKind == "npc")
        {
            context.DamageMultiplier *= _combatMultiplier;
        }
    }

    public bool AppliesTo(int npcType, int aiStyle) => _driveAi && npcType == Zombie;

    public void UpdateAi(NpcAiContext context)
    {
        context.VelocityX = 7.25f;
        context.ApplyMutations = true;
    }

    public string ProcessorName => "probe-double-stack";

    public bool TryProcessItem(ref int itemType, ref int stack, ref byte prefix)
    {
        stack *= 2;
        return true;
    }

    private void Check(string name, Func<bool> test)
    {
        try
        {
            if (test())
            {
                _passed++;
                _context.Logger.LogInformation("[PROBE] PASS {Check}", name);
                return;
            }

            _failed++;
            _context.Logger.LogError("[PROBE] FAIL {Check}", name);
        }
        catch (Exception ex)
        {
            _failed++;
            _context.Logger.LogError("[PROBE] FAIL {Check}: {Type}: {Message}", name, ex.GetType().Name, ex.Message);
        }
    }

    private void OnTick()
    {
        _ticks++;
        if (_ticks == 30)
        {
            RunEngineChecks();
        }
        else if (_ticks == 120)
        {
            RunDeferredChecks();
        }
    }

    private void RunEngineChecks()
    {
        IWorldAccess();
        NpcChecks();
        EntityChecks();
        HookChecks();

        Check("save raises WorldSaving and WorldSaved", () =>
        {
            Terraria.IO.WorldFile.SaveWorld();
            return Seen<WorldSavingEvent>() >= 1 && Seen<WorldSavedEvent>() >= 1;
        });

        IGameThreadDispatcher dispatcher = _context.Dispatcher!;
        Check("dispatcher knows the game thread", () => dispatcher.IsMainThread);
        _dispatched = Task.Run(async () =>
        {
            bool offThreadRefused = false;
            try
            {
                _engine.Tiles.MutateTile(PlaceX, PlaceY, _ => { });
            }
            catch (InvalidOperationException)
            {
                offThreadRefused = true;
            }

            return offThreadRefused && await dispatcher.InvokeOnMainThreadAsync(() => dispatcher.IsMainThread);
        });
        _snapshot = Task.Run(() => _context.Snapshots!.CaptureFullSnapshotAsync());
        _context.Snapshots!.GetWorldSnapshot();
        _context.Server.World!.SetRain(!Main.raining);
        _reload = _context.Server.ExecuteCommandAsync(new ProbeSender(_context.Logger), "bplugins reload boulder.example.hook").AsTask();
    }

    private void IWorldAccess()
    {
        var world = _context.Server.World!;
        Check("capabilities describe this runtime", () => _context.Capabilities!.Version.TerrariaReleaseNumber == Main.curRelease
            && _context.Capabilities.HasCapability("hooking.monomod-detour"));
        Check("tile storage integrity holds", () => _engine.Tiles.VerifyStorageIntegrity(out _) && _engine.Tiles.IsCompactStorageActive);
        Check("FillRegion writes tiles", () => world.FillRegion(600, 80, 10, 3, 1, sync: true) == 30
            && world.GetTile(609, 82) is { IsActive: true, TileType: 1 });
        Check("SetWall and SetLiquid write the engine tile", () => world.SetWall(600, 79, 1) && world.SetLiquid(601, 79, 200, 0)
            && world.GetTile(600, 79)!.Value.WallType == 1 && world.GetTile(601, 79)!.Value.LiquidAmount == 200);
        Check("guarded MutateRegion clips to the world", () => _engine.Tiles.MutateRegion(-5, -5, 7, 7, (_, _, _) => { }, sync: false) == 4);
        Check("chests, progression and biome queries answer", () => world.GetChests().Count > 0
            && !world.GetProgression().IsHardmode && world.GetBiomeSummaryAt(Main.spawnTileX, Main.spawnTileY).Contains('('));
    }

    private void NpcChecks()
    {
        var world = _context.Server.World!;
        Check("cancelled NpcSpawnAttempt blocks the spawn", () => world.SpawnNpc(BlueSlime, 1, 10) == Main.maxNPCs);

        int zombie = world.SpawnNpc(Zombie, Main.spawnTileX, Main.spawnTileY - 10);
        Check("NPC spawns on the real engine", () => zombie < Main.maxNPCs && Main.npc[zombie].active);

        Check("combat rule changes real StrikeNPC damage", () =>
        {
            NPC npc = Main.npc[zombie];
            npc.defense = 0;
            npc.lifeMax = npc.life = 100000;
            npc.StrikeNPC(100, 0f, 0);
            int plain = 100000 - npc.life;
            npc.life = 100000;
            _combatMultiplier = 3;
            npc.StrikeNPC(100, 0f, 0);
            _combatMultiplier = 1;
            int boosted = 100000 - npc.life;
            _context.Logger.LogInformation("[PROBE] strike damage plain={Plain} boosted={Boosted}", plain, boosted);
            return plain > 0 && boosted > plain * 2 && Seen<NpcHurtEvent>() >= 2;
        });

        Check("NPC AI provider overrides velocity after vanilla AI", () =>
        {
            _driveAi = true;
            Main.npc[zombie].AI();
            _driveAi = false;
            return Math.Abs(Main.npc[zombie].velocity.X - 7.25f) < 0.001f && Seen<NpcAiUpdateEvent>() >= 1;
        });

        Check("INpc API 2.0 members reach the engine", () =>
        {
            var npc = world.GetNpc(zombie)!;
            npc.SetVelocity(2f, -1f);
            npc.SetAi(0, 5f);
            return npc.VelocityX == 2f && Main.npc[zombie].ai[0] == 5f && npc.AiStyle == Main.npc[zombie].aiStyle;
        });

        Check("killing an NPC raises death and loot-drop events", () =>
        {
            for (int attempt = 0; attempt < 5 && Seen<NpcDropEvent>() == 0; attempt++)
            {
                int slime = world.SpawnNpc(BlueSlime, Main.spawnTileX, Main.spawnTileY - 10);
                Main.npc[slime].StrikeNPC(100000, 0f, 0);
            }

            return Seen<NpcDeathEvent>() >= 1 && Seen<NpcDropEvent>() >= 1;
        });

        world.GetNpc(zombie)?.Despawn();
    }

    private void EntityChecks()
    {
        float x = Main.spawnTileX * 16f;
        float y = (Main.spawnTileY - 20) * 16f;

        Check("ProjectileSpawn event changes damage, AI and Kill are observed", () =>
        {
            int index = _context.Server.Projectiles!.SpawnProjectile(x, y, 1f, 0f, WoodenArrow, 10);
            if (index < 0 || Main.projectile[index].damage != 77)
            {
                return false;
            }

            Main.projectile[index].AI();
            return _context.Server.Projectiles.KillProjectile(index)
                && Seen<ProjectileUpdateEvent>() >= 1 && Seen<ProjectileKillEvent>() >= 1;
        });

        Check("item processor and ItemCreate event apply to spawned items", () =>
        {
            int index = _context.Server.Items!.SpawnItem(x, y, 9, 5);
            bool ok = index >= 0 && _context.Server.Items.GetItem(index)!.Stack == 10 && Seen<ItemCreateEvent>() >= 1;
            if (index >= 0)
            {
                _context.Server.Items.RemoveItem(index);
            }

            return ok;
        });
    }

    private void HookChecks()
    {
        Check("example postfix rewrites a real Terraria return value", () => Lang.GetNPCNameValue(Zombie).EndsWith("[hooked]", StringComparison.Ordinal));
        Check("example prefix intercepts NPC.SpawnNPC", () =>
        {
            NPC.SpawnNPC();
            return _engine.Hooks.GetHooksForOwner("boulder.example.hook").Any(h => h.InvocationCount > 0 && h.TargetMethodSignature.Contains("SpawnNPC"));
        });
        Check("probe can add, then dispose, its own hook", () =>
        {
            var method = typeof(Lang).GetMethod("GetNPCNameValue", new[] { typeof(int) })!;
            using (_engine.Hooks.AddPostfix(Metadata.Id, method, c => c.ReturnValue = "probe"))
            {
                if (Lang.GetNPCNameValue(Zombie) != "probe")
                {
                    return false;
                }
            }

            return Lang.GetNPCNameValue(Zombie) != "probe";
        });
    }

    private void RunDeferredChecks()
    {
        Check("ServerStarted and WorldLoaded fired", () => Seen<ServerStartedEvent>() == 1 && Seen<WorldLoadedEvent>() >= 1);
        Check("off-thread tile mutation is refused and dispatcher marshals back", () => _dispatched is { IsCompletedSuccessfully: true, Result: true });
        Check("full snapshot captured from a background task", () => _snapshot is { IsCompletedSuccessfully: true }
            && _snapshot.Result.World.Width == Main.maxTilesX);
        Check("cached world snapshot refreshed", () => _context.Snapshots!.GetWorldSnapshot().Width == Main.maxTilesX);
        Check("weather change raises WorldWeatherUpdate", () => Seen<WorldWeatherUpdateEvent>() >= 1);
        Check("hot reload leaves exactly the plugin's two hooks, still working", () => _reload is { IsCompletedSuccessfully: true }
            && _engine.Hooks.GetHooksForOwner("boulder.example.hook").Count == 2
            && Lang.GetNPCNameValue(Zombie).EndsWith("[hooked]", StringComparison.Ordinal));
        Check("/bapi runs", () => _context.Server.ExecuteCommandAsync(new ProbeSender(_context.Logger), "bapi status").AsTask().Result
            && _context.Server.ExecuteCommandAsync(new ProbeSender(_context.Logger), "bapi hooks").AsTask().Result
            && _context.Server.ExecuteCommandAsync(new ProbeSender(_context.Logger), "bapi capabilities").AsTask().Result);

        _context.Logger.LogInformation("[PROBE] ENGINE_PHASE_DONE passed={Passed} failed={Failed} spawn={X},{Y}",
            _passed, _failed, Main.spawnTileX, Main.spawnTileY);
    }

    private bool _finished;

    private void Finish()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        Check("packet: connection, protocol validation and connect events", () => Seen<ConnectionEstablishedEvent>() >= 1
            && Seen<ProtocolValidationEvent>() >= 1 && Seen<PlayerConnectingEvent>() >= 1);
        Check("packet: raw received, sending and sent events", () => Seen<PacketReceivedEvent>() >= 4
            && Seen<PacketSendingEvent>() >= 1 && Seen<PacketSentEvent>() >= 1);
        Check("packet: spawn and connected events for a real TCP session", () => Seen<PlayerSpawnEvent>() >= 1 && Seen<PlayerConnectedEvent>() >= 1);
        Check("packet: spawn protection rule blocked the break at spawn, far break observed", () => Seen<WorldTileBreakEvent>() == 1);
        Check("packet: modified TilePlace reached the engine tile", () => Seen<WorldTilePlaceEvent>() >= 1
            && Main.tile[PlaceX, PlaceY].active() && Main.tile[PlaceX, PlaceY].type == 1);
        Check("packet: typed handler clamped the heal before the semantic event", () => _lastHealSeen == 500);
        Check("packet: cancelled team change left the engine unchanged", () => Seen<PlayerTeamChangeEvent>() >= 1 && Main.player[0].team == 0);
        Check("packet: pre-hardmode PvP rule held", () => !Main.player[0].hostile);

        _context.Logger.LogInformation("[PROBE] EVENTS {Events}", string.Join(" ", _seen.OrderBy(s => s.Key).Select(s => $"{s.Key}={s.Value}")));
        _context.Logger.LogInformation("[PROBE] BENCH {Result}", Benchmark());
        _context.Logger.LogInformation("[PROBE] SUMMARY passed={Passed} failed={Failed}", _passed, _failed);
        _context.RunAfter(TimeSpan.FromSeconds(1), () => _context.Server.RequestShutdown("API 2.0 probe finished."));
    }

    /// <summary>Cost of a prefix hook on a cheap real method, measured on this engine.</summary>
    private string Benchmark()
    {
        const int Calls = 200_000;
        var method = typeof(NPC).GetMethod("CountNPCS")!;
        double Measure()
        {
            NPC.CountNPCS(Zombie);
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < Calls; i++)
            {
                NPC.CountNPCS(Zombie);
            }

            return Stopwatch.GetElapsedTime(start).TotalMilliseconds * 1_000_000 / Calls;
        }

        double plain = Measure();
        double hooked;
        using (_engine.Hooks.AddPrefix(Metadata.Id, method, _ => { }))
        {
            hooked = Measure();
        }

        return $"NPC.CountNPCS ns/call plain={plain:0} prefixHook={hooked:0} calls={Calls}";
    }

    private sealed class ProbeSender(ILogger logger) : ICommandSender
    {
        public string Name => "Api2Probe";
        public bool IsConsole => true;
        public string GroupName => "superadmin";
        public bool HasPermission(string permission) => true;
        public void SendMessage(string message, RgbaColor? color = null) => logger.LogInformation("[PROBE] cmd: {Message}", message);
    }
}
