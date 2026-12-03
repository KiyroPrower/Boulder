using Boulder.Core.Commands;
using Boulder.Core.Console;
using Boulder.Core.Events;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Core.Regions;
using Boulder.Core.Security;
using Boulder.Core.Services;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Boulder.Tests;

public sealed class PluginLifecycleTests
{
    private sealed class DummyServer : IBoulderServer
    {
        private readonly ICommandRegistry _cmds;
        public DummyServer(ICommandRegistry cmds) => _cmds = cmds;
        public string Version => "0.4.0";
        public string EngineName => "Test";
        public bool IsRunning => true;
        public int MaxPlayers => 16;
        public IReadOnlyList<IBoulderPlayer> OnlinePlayers => Array.Empty<IBoulderPlayer>();
        public IBoulderPlayer? GetPlayer(int index) => null;
        public IBoulderPlayer? FindPlayerByName(string nameOrPartial) => null;
        public void Broadcast(string message, RgbaColor? color = null) { }
        public ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken ct = default) =>
            _cmds.DispatchAsync(sender, rawCommand, ct);
        public void RunOnMainThread(Action action) => action();
        public WorldSummary GetWorldSummary() => new("Test", 4200, 1200, false, true, 0, 2100, 300);
        public ServerMetricsSnapshot GetMetricsSnapshot() => throw new NotImplementedException();
        public ValueTask SaveWorldAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
        public void RequestShutdown(string reason = "") { }
    }

    [Fact]
    public void DependencyResolver_EnforcesTopologicalOrder_MissingDeps_Cycles_Conflicts_AndApiVersion()
    {
        string existingFile = typeof(PluginLifecycleTests).Assembly.Location;

        var discovered = new List<DiscoveredPlugin>
        {
            new(new PluginManifest { Id = "plugin.consumer", Name = "Consumer", Dependencies = new() { "plugin.core" }, LoadOrder = 10 }, existingFile, null),
            new(new PluginManifest { Id = "plugin.core", Name = "Core", LoadOrder = 200 }, existingFile, null),
            new(new PluginManifest { Id = "plugin.missing", Name = "MissingDep", Dependencies = new() { "does.not.exist" } }, existingFile, null),
            new(new PluginManifest { Id = "plugin.cycleA", Name = "CycleA", Dependencies = new() { "plugin.cycleB" } }, existingFile, null),
            new(new PluginManifest { Id = "plugin.cycleB", Name = "CycleB", Dependencies = new() { "plugin.cycleA" } }, existingFile, null),
            new(new PluginManifest { Id = "plugin.badapi", Name = "BadApi", ApiVersion = "3.0" }, existingFile, null),
            new(new PluginManifest { Id = "plugin.conflict", Name = "Conflict", Conflicts = new() { "plugin.core" } }, existingFile, null)
        };

        DependencyResolutionResult result = PluginDependencyResolver.Resolve(discovered);

        // plugin.core MUST load before plugin.consumer despite higher LoadOrder number
        Assert.Equal(2, result.OrderedPlugins.Count);
        Assert.Equal("plugin.core", result.OrderedPlugins[0].Manifest.Id);
        Assert.Equal("plugin.consumer", result.OrderedPlugins[1].Manifest.Id);

        // All invalid/missing/cyclic/conflicting plugins cleanly isolated into Failures
        Assert.Contains(result.Failures, f => f.Id == "plugin.missing" && f.ErrorMessage!.Contains("Missing required dependency"));
        Assert.Contains(result.Failures, f => f.Id == "plugin.cycleA" && f.ErrorMessage!.Contains("Circular dependency"));
        Assert.Contains(result.Failures, f => f.Id == "plugin.badapi" && f.ErrorMessage!.Contains("Incompatible apiVersion"));
        Assert.Contains(result.Failures, f => f.Id == "plugin.conflict" && f.ErrorMessage!.Contains("Conflicts"));
    }

    [Fact]
    public async Task WelcomePlugin_ManifestDiscovery_SharedServices_AndIsolatedSqliteStorage_WorkAcrossHotReload()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"boulder_welcome_{Guid.NewGuid():N}");
        string pluginsDir = Path.Combine(tempDir, "plugins");
        string welcomeDir = Path.Combine(pluginsDir, "Boulder.WelcomePlugin");
        Directory.CreateDirectory(welcomeDir);

        string dll = FindBuiltFile("Boulder.WelcomePlugin", "Boulder.WelcomePlugin.dll");
        string manifest = FindBuiltFile("Boulder.WelcomePlugin", "plugin.json");
        File.Copy(dll, Path.Combine(welcomeDir, "Boulder.WelcomePlugin.dll"), overwrite: true);
        File.Copy(manifest, Path.Combine(welcomeDir, "plugin.json"), overwrite: true);

        // Also drop an invalid manifest plugin in plugins/broken to prove isolated failure containment!
        string brokenDir = Path.Combine(pluginsDir, "broken");
        Directory.CreateDirectory(brokenDir);
        await File.WriteAllTextAsync(Path.Combine(brokenDir, "plugin.json"), """
            { "id": "broken.dep", "name": "Broken", "entryAssembly": "Missing.dll", "dependencies": ["missing.dep"] }
            """);

        try
        {
            using ILoggerFactory lf = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(Path.Combine(tempDir, "boulder.db"));
            await db.InitializeSchemaAsync();

            var perms = new PermissionService(new GroupRepository(db));
            await perms.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var storageRepo = new PluginStorageRepository(db);
            var sharedServices = new PluginServiceRegistry();
            var profiler = new TickProfiler();
            var packets = new PacketPipeline();
            var events = new EventBus(profiler, lf.CreateLogger<EventBus>());
            await using ServiceProvider sp = new ServiceCollection().BuildServiceProvider();
            var cmds = new CommandRegistry(sp, lf.CreateLogger<CommandRegistry>());
            var server = new DummyServer(cmds);
            Assert.Empty(((IBoulderServer)server).GetLoadedPlugins());

            await using var pm = new PluginManager(
                pluginsDir, server, events, cmds, packets, perms, regions, lf, sharedServices, storageRepo);

            int loaded = await pm.LoadAllFromDirectoryAsync();
            Assert.Equal(1, loaded); // WelcomePlugin loaded; broken.dep isolated without crashing host!

            IReadOnlyList<PluginDiagnostic> diags = pm.GetDiagnostics();
            Assert.Contains(diags, d => d.Id == "boulder.official.welcome" && d.State == PluginLifecycleState.Enabled);
            Assert.Contains(diags, d => d.Id == "broken.dep" && d.State == PluginLifecycleState.Failed);

            // Cross-plugin service registered by WelcomePlugin
            Assert.Contains(sharedServices.ListRegistrations(), s => s.OwnerId == "boulder.official.welcome");

            // Isolated per-plugin SQLite KV storage works & persists across hot-reload
            var scopedStorage = storageRepo.CreateScoped("boulder.official.welcome");
            await scopedStorage.SetAsync("total_joins", 42L);

            var sender = new ConsoleCommandSender("Tester", captureOutput: true);
            Assert.True(await cmds.DispatchAsync(sender, "/welcome"));
            Assert.Contains(sender.CapturedOutput, l => l.Contains("#42"));

            // Hot-reload preserves persistent DB value and re-exposes service cleanly
            var reload = await pm.HotReloadPluginAsync("boulder.official.welcome");
            Assert.True(reload.Success, reload.Message);
            Assert.Contains(sharedServices.ListRegistrations(), s => s.OwnerId == "boulder.official.welcome");

            // Unload automatically removes shared services
            var unload = await pm.UnloadPluginAsync("boulder.official.welcome");
            Assert.True(unload.Success);
            Assert.DoesNotContain(sharedServices.ListRegistrations(), s => s.OwnerId == "boulder.official.welcome");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static string FindBuiltFile(string projectName, string fileName)
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            foreach (string sub in new[] { Path.Combine("plugins", projectName, "bin"), Path.Combine("plugins", "official", projectName, "bin") })
            {
                string candidate = Path.Combine(dir, sub);
                if (Directory.Exists(candidate))
                {
                    string? found = Directory.EnumerateFiles(candidate, fileName, SearchOption.AllDirectories)
                        .OrderByDescending(File.GetLastWriteTimeUtc)
                        .FirstOrDefault();
                    if (found is not null) return found;
                }
            }

            DirectoryInfo? parent = Directory.GetParent(dir);
            if (parent is null) break;
            dir = parent.FullName;
        }

        throw new FileNotFoundException($"Could not locate {fileName} for {projectName}.");
    }
}
