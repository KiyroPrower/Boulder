using System.Collections.Concurrent;
using Boulder.Core.Commands;
using Boulder.Core.Configuration;
using Boulder.Core.Console;
using Boulder.Core.Events;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Core.Regions;
using Boulder.Core.Security;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Boulder.Sdk.Services;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Boulder.Tests;

/// <summary>
/// Section 4 &amp; Section 5 automated resilience, isolation, watchdog, error-handling,
/// and multi-cycle Boulder.IntegrationProbe hot-reload verification tests.
/// Note: These unit/component tests validate host isolation and plugin lifecycle mechanics;
/// they do NOT claim to substitute for real OTAPI dedicated-server or graphical client gameplay.
/// </summary>
public sealed class ResilienceAndIntegrationProbeTests
{
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Category, string Message)> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);
        public void Dispose() { }

        private sealed class CapturingLogger : ILogger
        {
            private readonly string _cat;
            private readonly ConcurrentQueue<(LogLevel, string, string)> _q;
            public CapturingLogger(string cat, ConcurrentQueue<(LogLevel, string, string)> q) { _cat = cat; _q = q; }
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => _q.Enqueue((logLevel, _cat, formatter(state, exception)));
        }
    }

    private sealed class HarnessServer : IBoulderServer
    {
        private readonly TickProfiler _profiler;
        private readonly PacketPipeline _packets;
        public List<string> Broadcasts { get; } = new();

        public HarnessServer(TickProfiler profiler, PacketPipeline packets)
        {
            _profiler = profiler;
            _packets = packets;
        }

        public string Version => "0.5.0";
        public string EngineName => "ResilienceTestHarness";
        public bool IsRunning => true;
        public int MaxPlayers => 16;
        public IReadOnlyList<IBoulderPlayer> OnlinePlayers => Array.Empty<IBoulderPlayer>();
        public IBoulderPlayer? GetPlayer(int index) => null;
        public IBoulderPlayer? FindPlayerByName(string nameOrPartial) => null;
        public void Broadcast(string message, RgbaColor? color = null) => Broadcasts.Add(message);
        public ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken ct = default) => ValueTask.FromResult(false);
        public void RunOnMainThread(Action action) => action();
        public WorldSummary GetWorldSummary() => new("DisposableTestWorld", 4200, 1200, false, true, 12000, 2100, 300);
        public ServerMetricsSnapshot GetMetricsSnapshot() => _profiler.CreateSnapshot(0, 16, _packets.GetTelemetry());
        public ValueTask SaveWorldAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
        public void RequestShutdown(string reason = "") { }
    }

    private sealed class ThrowingMiddleware : IPacketMiddleware
    {
        public string OwnerId => "faulty.middleware.plugin";
        public int Priority => 0;
        public void Handle(ref PacketContext context) => throw new InvalidOperationException("Simulated middleware crash");
    }

    private sealed class SlowMiddleware : IPacketMiddleware
    {
        public string OwnerId => "slow.middleware.plugin";
        public int Priority => 1;
        public void Handle(ref PacketContext context) => Thread.Sleep(18);
    }

    private sealed class HealthyObserverMiddleware : IPacketMiddleware
    {
        public int Calls;
        public string OwnerId => "healthy.observer.plugin";
        public int Priority => 10;
        public void Handle(ref PacketContext context) => Interlocked.Increment(ref Calls);
    }

    [Fact]
    public void EventBus_IsolatesPluginExceptions_And_TriggersSlowPluginWatchdog()
    {
        var capture = new CapturingLoggerProvider();
        using ILoggerFactory lf = LoggerFactory.Create(b => b.AddProvider(capture));
        var profiler = new TickProfiler();
        var bus = new EventBus(profiler, lf.CreateLogger<EventBus>(), slowHandlerThresholdMs: 5.0);

        int healthyCalls = 0;
        bus.Subscribe<ServerTickEvent>("faulty.plugin", _ => throw new InvalidOperationException("Boom in event"), EventPriority.High);
        bus.Subscribe<ServerTickEvent>("slow.plugin", _ => Thread.Sleep(15), EventPriority.Normal);
        bus.Subscribe<ServerTickEvent>("healthy.plugin", _ => healthyCalls++, EventPriority.Low);

        // Must NOT throw despite faulty.plugin crashing
        bus.Publish(new ServerTickEvent(1, 16.6));

        Assert.Equal(1, healthyCalls);
        Assert.Equal(1, bus.IsolatedExceptions);
        Assert.Equal(1, bus.SlowHandlerWarnings);
        Assert.Contains(capture.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("faulty.plugin"));
        Assert.Contains(capture.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("slow.plugin"));
    }

    [Fact]
    public void PacketPipeline_IsolatesThrowingMiddleware_And_DetectsSlowMiddleware()
    {
        var pipeline = new PacketPipeline();
        var errors = new List<(string Owner, Exception Ex)>();
        var slowWarnings = new List<(string Owner, double Ms)>();
        pipeline.SetErrorSink((owner, ex) => errors.Add((owner, ex)));
        pipeline.SetSlowHandlerSink((owner, ms) => slowWarnings.Add((owner, ms)), thresholdMs: 5.0);

        var healthy = new HealthyObserverMiddleware();
        pipeline.Register(new ThrowingMiddleware());
        pipeline.Register(new SlowMiddleware());
        pipeline.Register(healthy);

        bool allowed = pipeline.Execute(0, PacketDirection.Inbound, (byte)PacketId.PlayerUpdate, ReadOnlySpan<byte>.Empty, out _);

        Assert.True(allowed);
        Assert.Equal(1, healthy.Calls);
        Assert.Single(errors);
        Assert.Equal("faulty.middleware.plugin", errors[0].Owner);
        Assert.Single(slowWarnings);
        Assert.Equal("slow.middleware.plugin", slowWarnings[0].Owner);
        Assert.True(slowWarnings[0].Ms >= 5.0);
    }

    [Fact]
    public void BoulderConfig_InvalidJson_ProducesActionableDiagnostic_WithoutCrashing()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"boulder_badcfg_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempFile, "{ \"Server\": { \"Port\": 7777, BROKEN_JSON }");
            bool ok = BoulderConfig.TryLoad(tempFile, out BoulderConfig? cfg, out string? error);

            Assert.False(ok);
            Assert.Null(cfg);
            Assert.NotNull(error);
            Assert.Contains("Invalid JSON", error);
            Assert.Contains("line", error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public async Task BoulderDatabase_InvalidPath_SurfacesCleanFailure()
    {
        // Point SQLite at an existing directory path (cannot open a directory as a SQLite file)
        string dirPath = Path.Combine(Path.GetTempPath(), $"boulder_baddb_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dirPath);
        try
        {
            await using var db = new BoulderDatabase(dirPath);
            await Assert.ThrowsAnyAsync<Exception>(() => db.InitializeSchemaAsync());
        }
        finally
        {
            try { Directory.Delete(dirPath, recursive: true); } catch { }
        }
    }

    [Fact]
    public void TickProfiler_ComputesAccurateP50_P95_P99_AndMax()
    {
        var profiler = new TickProfiler();
        for (int i = 1; i <= 100; i++)
        {
            profiler.RecordTick(i * 0.1); // 0.1ms .. 10.0ms
        }

        ServerMetricsSnapshot snap = profiler.CreateSnapshot(0, 16, new PacketPipeline().GetTelemetry());
        Assert.Equal(100, snap.TotalTicks);
        Assert.Equal(5.0, snap.P50TickMs, precision: 2);
        Assert.Equal(9.5, snap.P95TickMs, precision: 2);
        Assert.Equal(9.9, snap.P99TickMs, precision: 2);
        Assert.Equal(10.0, snap.MaxTickMs, precision: 2);
    }

    [Fact]
    public void PluginDependencyResolver_RejectsMissingDependency_WhileKeepingHealthyPlugins()
    {
        string existingDll = typeof(ResilienceAndIntegrationProbeTests).Assembly.Location;
        var missingDep = new DiscoveredPlugin(
            new PluginManifest { Id = "plugin.broken", Name = "Broken", Dependencies = new List<string> { "nonexistent.dep" } },
            existingDll,
            null);
        var healthy = new DiscoveredPlugin(
            new PluginManifest { Id = "plugin.healthy", Name = "Healthy" },
            existingDll,
            null);

        DependencyResolutionResult res = PluginDependencyResolver.Resolve(new[] { missingDep, healthy });

        Assert.Single(res.OrderedPlugins);
        Assert.Equal("plugin.healthy", res.OrderedPlugins[0].Manifest.Id);
        Assert.Single(res.Failures);
        Assert.Equal("plugin.broken", res.Failures[0].Id);
        Assert.Equal(PluginLifecycleState.Failed, res.Failures[0].State);
        Assert.Contains("nonexistent.dep", res.Failures[0].ErrorMessage);
    }

    [Fact]
    public async Task IntegrationProbe_MultiCycleHotReload_ZeroDuplicateHandlers_PreservesSqliteStorage_AndCleanShutdown()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"boulder_probe_{Guid.NewGuid():N}");
        string pluginsDir = Path.Combine(tempDir, "plugins");
        string probeDir = Path.Combine(pluginsDir, "Boulder.IntegrationProbe");
        Directory.CreateDirectory(probeDir);
        string dbPath = Path.Combine(tempDir, "boulder.db");

        string probeDll = FindPluginDll("Boulder.IntegrationProbe", "Boulder.IntegrationProbe.dll");
        string probeManifest = Path.Combine(Path.GetDirectoryName(probeDll)!, "plugin.json");
        File.Copy(probeDll, Path.Combine(probeDir, "Boulder.IntegrationProbe.dll"), overwrite: true);
        File.Copy(probeManifest, Path.Combine(probeDir, "plugin.json"), overwrite: true);

        try
        {
            using ILoggerFactory lf = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(dbPath);
            await db.InitializeSchemaAsync();

            var permissions = new PermissionService(new GroupRepository(db));
            await permissions.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var storageRepo = new PluginStorageRepository(db);
            var profiler = new TickProfiler();
            var packets = new PacketPipeline();
            var events = new EventBus(profiler, lf.CreateLogger<EventBus>());
            var hub = new LiveConsoleHub();
            await using ServiceProvider sp = new ServiceCollection().BuildServiceProvider();
            var commands = new CommandRegistry(sp, lf.CreateLogger<CommandRegistry>());
            var server = new HarnessServer(profiler, packets);

            await using var manager = new PluginManager(
                pluginsDir, server, events, commands, packets, permissions, regions, lf, storageRepo: storageRepo);

            // Cycle 1: Initial load
            int loaded = await manager.LoadAllFromDirectoryAsync();
            Assert.Equal(1, loaded);
            Assert.Equal(1, events.GetSubscriptionCount<ServerTickEvent>("boulder.integration.probe"));
            Assert.Equal(1, packets.MiddlewareCount);

            for (int t = 1; t <= 10; t++)
            {
                events.Publish(new ServerTickEvent(t, 16.6));
            }
            packets.Execute(0, PacketDirection.Inbound, (byte)PacketId.ConnectRequest, ReadOnlySpan<byte>.Empty, out _);

            var sender = new ConsoleCommandSender("ProbeTest", hub, captureOutput: true);
            Assert.True(await commands.DispatchAsync(sender, "/probe mutate broadcast"));
            Assert.Single(server.Broadcasts);

            // Cycle 2: Hot-reload #1 — verify zero duplicate handlers and persistent loadCount == 2
            var reload1 = await manager.HotReloadPluginAsync("boulder.integration.probe");
            Assert.True(reload1.Success, reload1.Message);
            Assert.Equal(1, events.GetSubscriptionCount<ServerTickEvent>("boulder.integration.probe"));
            Assert.Equal(1, packets.MiddlewareCount);

            for (int t = 11; t <= 20; t++)
            {
                events.Publish(new ServerTickEvent(t, 16.6));
            }

            // Cycle 3: Hot-reload #2 — verify zero duplicate handlers and persistent loadCount == 3
            var reload2 = await manager.HotReloadPluginAsync("boulder.integration.probe");
            Assert.True(reload2.Success, reload2.Message);
            Assert.Equal(1, events.GetSubscriptionCount<ServerTickEvent>("boulder.integration.probe"));
            Assert.Equal(1, packets.MiddlewareCount);

            events.Publish(new ServerTickEvent(21, 16.6));

            var sender2 = new ConsoleCommandSender("ProbeTest2", hub, captureOutput: true);
            Assert.True(await commands.DispatchAsync(sender2, "/probe status"));
            Assert.Contains(sender2.CapturedOutput, line => line.Contains("load #3"));
            Assert.Contains(sender2.CapturedOutput, line => line.Contains("duplicates=0"));

            // Verify runtime disable/unload removes every handler, middleware, and command cleanly
            var unload = await manager.UnloadPluginAsync("boulder.integration.probe");
            Assert.True(unload.Success, unload.Message);
            Assert.Equal(0, events.GetSubscriptionCount<ServerTickEvent>("boulder.integration.probe"));
            Assert.Equal(0, packets.MiddlewareCount);
            Assert.False(commands.HasCommand("probe"));

            // Verify persistent SQLite storage survived all reloads & unload
            IPluginStorage scoped = storageRepo.CreateScoped("boulder.integration.probe");
            Assert.Equal(3, await scoped.GetAsync<int>("probe.load_count"));
            Assert.Equal(21L, await scoped.GetAsync<long>("probe.total_ticks_all_sessions"));
            Assert.NotNull(await scoped.GetAsync<string>("probe.last_mutation"));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    public sealed class FaultyInitPlugin : BoulderPluginBase
    {
        public override PluginMetadata Metadata { get; } = new(
            Id: "faulty.init.plugin",
            Name: "Faulty Init Plugin",
            Version: new Version(1, 0, 0),
            Author: "Test",
            Description: "Throws during OnEnableAsync after subscribing.");

        public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
        {
            context.Subscribe<ServerTickEvent>(_ => { });
            throw new InvalidOperationException("Simulated plugin initialization failure");
        }
    }

    public sealed class PendingTimerPlugin : BoulderPluginBase
    {
        public static int TimerTicks;
        public override PluginMetadata Metadata { get; } = new(
            Id: "pending.timer.plugin",
            Name: "Pending Timer Plugin",
            Version: new Version(1, 0, 0),
            Author: "Test",
            Description: "Runs periodic timer to test clean shutdown with pending operations.");

        public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
        {
            context.RunEvery(TimeSpan.FromMilliseconds(20), () => Interlocked.Increment(ref TimerTicks));
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task PluginManager_IsolatesInitException_CleansUpPartialSubscriptions_AndContinues()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"boulder_initfail_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string pluginsDir = Path.Combine(tempDir, "plugins");
        Directory.CreateDirectory(pluginsDir);

        try
        {
            using ILoggerFactory lf = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(Path.Combine(tempDir, "boulder.db"));
            await db.InitializeSchemaAsync();
            var perms = new PermissionService(new GroupRepository(db));
            await perms.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var profiler = new TickProfiler();
            var packets = new PacketPipeline();
            var events = new EventBus(profiler, lf.CreateLogger<EventBus>());
            await using ServiceProvider sp = new ServiceCollection().BuildServiceProvider();
            var cmds = new CommandRegistry(sp, lf.CreateLogger<CommandRegistry>());
            var server = new HarnessServer(profiler, packets);

            await using var manager = new PluginManager(pluginsDir, server, events, cmds, packets, perms, regions, lf);

            var manifest = new PluginManifest
            {
                Id = "faulty.init.plugin",
                Name = "Faulty Init Plugin",
                EntryType = typeof(FaultyInitPlugin).FullName!
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                manager.LoadPluginAsync(typeof(FaultyInitPlugin).Assembly.Location, manifest));

            // Partial subscriptions registered before throw MUST be rolled back cleanly
            Assert.Equal(0, events.GetSubscriptionCount<ServerTickEvent>("faulty.init.plugin"));
            Assert.Empty(manager.GetLoadedPlugins());
            Assert.Contains(manager.GetDiagnostics(),
                d => d.Id == "faulty.init.plugin" &&
                     d.State == PluginLifecycleState.Failed &&
                     d.ErrorMessage!.Contains("Simulated plugin initialization failure"));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task PluginManager_ShutdownWithPendingOperations_CancelsTimersCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"boulder_shutdown_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string pluginsDir = Path.Combine(tempDir, "plugins");
        Directory.CreateDirectory(pluginsDir);
        PendingTimerPlugin.TimerTicks = 0;

        try
        {
            using ILoggerFactory lf = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(Path.Combine(tempDir, "boulder.db"));
            await db.InitializeSchemaAsync();
            var perms = new PermissionService(new GroupRepository(db));
            await perms.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var profiler = new TickProfiler();
            var packets = new PacketPipeline();
            var events = new EventBus(profiler, lf.CreateLogger<EventBus>());
            await using ServiceProvider sp = new ServiceCollection().BuildServiceProvider();
            var cmds = new CommandRegistry(sp, lf.CreateLogger<CommandRegistry>());
            var server = new HarnessServer(profiler, packets);

            var manager = new PluginManager(pluginsDir, server, events, cmds, packets, perms, regions, lf);
            var manifest = new PluginManifest
            {
                Id = "pending.timer.plugin",
                Name = "Pending Timer Plugin",
                EntryType = typeof(PendingTimerPlugin).FullName!
            };

            LoadedPluginInfo? loaded = await manager.LoadPluginAsync(typeof(PendingTimerPlugin).Assembly.Location, manifest);
            Assert.NotNull(loaded);

            await Task.Delay(80);
            await manager.DisposeAsync();
            int ticksAfterDispose = Volatile.Read(ref PendingTimerPlugin.TimerTicks);
            await Task.Delay(100);
            int ticksLater = Volatile.Read(ref PendingTimerPlugin.TimerTicks);

            // Zero stray timer ticks after shutdown disposal
            Assert.Equal(ticksAfterDispose, ticksLater);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static string FindPluginDll(string projectFolder, string dllName)
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string candidate = Path.Combine(dir, "plugins", projectFolder, "bin");
            if (Directory.Exists(candidate))
            {
                string? found = Directory
                    .EnumerateFiles(candidate, dllName, SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (found is not null)
                {
                    return found;
                }
            }

            DirectoryInfo? parent = Directory.GetParent(dir);
            if (parent is null) break;
            dir = parent.FullName;
        }

        throw new FileNotFoundException($"Could not locate compiled {dllName}.");
    }
}
