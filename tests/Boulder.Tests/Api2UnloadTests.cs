using Boulder.Core.Commands;
using Boulder.Core.Events;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Core.Regions;
using Boulder.Core.Security;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Boulder.Tests;

/// <summary>Unloading a plugin must actually release its collectible AssemblyLoadContext.</summary>
public sealed class Api2UnloadTests
{
    [Theory]
    [InlineData("Boulder.SamplePlugin", "boulder.sample")]
    [InlineData("Boulder.HappinessRemoval", "boulder.happiness-removal")]
    public async Task UnloadAndHotReload_ReleaseTheLoadContext(string project, string id)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"boulder_alc_{Guid.NewGuid():N}");
        string plugins = Path.Combine(temp, "plugins");
        Directory.CreateDirectory(plugins);
        string dll = Path.Combine(plugins, project + ".dll");
        File.Copy(FindPluginDll(project), dll);

        try
        {
            using ILoggerFactory loggers = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(Path.Combine(temp, "boulder.db"));
            await db.InitializeSchemaAsync();
            var permissions = new PermissionService(new GroupRepository(db));
            await permissions.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var events = new EventBus(new TickProfiler(), loggers.CreateLogger<EventBus>());
            await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
            var commands = new CommandRegistry(services, loggers.CreateLogger<CommandRegistry>());
            await using var manager = new PluginManager(plugins, new IdleServer(), events, commands, new PacketPipeline(),
                permissions, regions, loggers);

            Assert.NotNull(await manager.LoadPluginAsync(dll));
            var reload = await manager.HotReloadPluginAsync(id);
            Assert.True(reload.Success, reload.Message);
            Assert.Contains("collected cleanly", reload.Message);

            var unload = await manager.UnloadPluginAsync(id);
            Assert.True(unload.Success, unload.Message);
            Assert.True(unload.ContextCollected, unload.Message);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }

    private static string FindPluginDll(string project)
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            string bin = Path.Combine(directory, "plugins", project, "bin");
            if (Directory.Exists(bin))
            {
                return Directory.EnumerateFiles(bin, project + ".dll", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc).First();
            }

            directory = Directory.GetParent(directory)?.FullName;
        }

        throw new FileNotFoundException(project);
    }

    private sealed class IdleServer : IBoulderServer
    {
        public string Version => "test";
        public string EngineName => "test";
        public bool IsRunning => true;
        public int MaxPlayers => 1;
        public IReadOnlyList<IBoulderPlayer> OnlinePlayers => Array.Empty<IBoulderPlayer>();
        public IBoulderPlayer? GetPlayer(int index) => null;
        public IBoulderPlayer? FindPlayerByName(string nameOrPartial) => null;
        public void Broadcast(string message, Boulder.Sdk.Models.RgbaColor? color = null) { }
        public ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken ct = default) => ValueTask.FromResult(false);
        public void RunOnMainThread(Action action) => action();
        public WorldSummary GetWorldSummary() => new("test", 1, 1, false, true, 0, 0, 0);
        public Boulder.Sdk.Models.ServerMetricsSnapshot GetMetricsSnapshot() => throw new NotSupportedException();
        public ValueTask SaveWorldAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
        public void RequestShutdown(string reason = "") { }
    }
}
