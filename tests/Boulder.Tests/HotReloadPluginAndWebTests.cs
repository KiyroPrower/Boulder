using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
using Boulder.Sdk.Models;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Boulder.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Boulder.Tests;

public sealed class HotReloadPluginAndWebTests
{
    private sealed class StubServer : IBoulderServer
    {
        private readonly ICommandRegistry _commands;
        private readonly TickProfiler _profiler;
        private readonly PacketPipeline _packets;

        public StubServer(ICommandRegistry commands, TickProfiler profiler, PacketPipeline packets)
        {
            _commands = commands;
            _profiler = profiler;
            _packets = packets;
        }

        public string Version => "0.1.0";
        public string EngineName => "TestHarness";
        public bool IsRunning => true;
        public int MaxPlayers => 16;
        public IReadOnlyList<IBoulderPlayer> OnlinePlayers => Array.Empty<IBoulderPlayer>();
        public IBoulderPlayer? GetPlayer(int index) => null;
        public IBoulderPlayer? FindPlayerByName(string nameOrPartial) => null;
        public void Broadcast(string message, RgbaColor? color = null) { }
        public ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken ct = default) =>
            _commands.DispatchAsync(sender, rawCommand, ct);
        public void RunOnMainThread(Action action) => action();
        public WorldSummary GetWorldSummary() => new("TestWorld", 4200, 1200, false, true, 12000, 2100, 300);
        public ServerMetricsSnapshot GetMetricsSnapshot() => _profiler.CreateSnapshot(0, 16, _packets.GetTelemetry());
        public ValueTask SaveWorldAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
        public void RequestShutdown(string reason = "") { }
    }

    [Fact]
    public async Task CollectiblePluginHotReload_And_KestrelWebAdminApi_WorkEndToEnd()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"boulder_e2e_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string pluginsDir = Path.Combine(tempDir, "plugins");
        Directory.CreateDirectory(pluginsDir);
        string dbPath = Path.Combine(tempDir, "boulder.db");

        // Locate compiled Boulder.SamplePlugin.dll relative to repository root
        string sampleDll = FindSamplePluginDll();
        string stagedDll = Path.Combine(pluginsDir, "Boulder.SamplePlugin.dll");
        File.Copy(sampleDll, stagedDll, overwrite: true);

        try
        {
            using ILoggerFactory loggerFactory = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(dbPath);
            await db.InitializeSchemaAsync();

            var permissions = new PermissionService(new GroupRepository(db));
            await permissions.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var profiler = new TickProfiler();
            profiler.RecordTick(2.5);
            profiler.RecordTick(3.0);

            var packets = new PacketPipeline();
            packets.SetTimingSink(profiler.RecordSubsystem);
            var events = new EventBus(profiler, loggerFactory.CreateLogger<EventBus>());
            var hub = new LiveConsoleHub();

            await using ServiceProvider sp = new ServiceCollection().BuildServiceProvider();
            var commands = new CommandRegistry(sp, loggerFactory.CreateLogger<CommandRegistry>());
            var server = new StubServer(commands, profiler, packets);

            await using var pluginManager = new PluginManager(
                pluginsDir, server, events, commands, packets, permissions, regions, loggerFactory);

            // 1. Load SamplePlugin dynamically in collectible ALC
            int loadedCount = await pluginManager.LoadAllFromDirectoryAsync();
            Assert.Equal(1, loadedCount);
            Assert.Equal(1, packets.MiddlewareCount);

            // Verify command works and packet middleware intercepts packets
            packets.Execute(0, PacketDirection.Inbound, (byte)PacketId.PlayerUpdate, ReadOnlySpan<byte>.Empty, out _);
            var sender = new ConsoleCommandSender("Test", hub, captureOutput: true);
            Assert.True(await commands.DispatchAsync(sender, "/sample"));
            Assert.Contains(sender.CapturedOutput, line => line.Contains("AuditedPackets=1"));

            // 2. Prove DLL is NOT locked on disk (Windows shadow-copy guarantee!)
            byte[] raw = await File.ReadAllBytesAsync(stagedDll);
            await File.WriteAllBytesAsync(stagedDll, raw); // Would throw IOException if file were locked!

            // 3. Hot-Reload in place without restarting server!
            var reloadRes = await pluginManager.HotReloadPluginAsync("boulder.sample");
            Assert.True(reloadRes.Success, reloadRes.Message);
            Assert.Equal(1, reloadRes.Plugin!.ReloadCount);
            Assert.Equal(1, packets.MiddlewareCount); // Old middleware cleaned up, new one registered

            // 4. Start real Kestrel WebAdminHost on an ephemeral local port and verify Bearer auth + endpoints
            int port = GetFreeTcpPort();
            var webCfg = new BoulderConfig.WebAdminSettings
            {
                Enabled = true,
                BindHost = "127.0.0.1",
                Port = port,
                ApiToken = "test-secret-token-12345"
            };

            await using var webHost = new WebAdminHost(
                webCfg, server, pluginManager, regions, new BanRepository(db), hub, loggerFactory.CreateLogger<WebAdminHost>());
            await webHost.StartAsync();

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

            // Public health endpoint succeeds without token
            HttpResponseMessage health = await http.GetAsync("/api/v1/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);

            // Protected endpoint rejects unauthenticated request
            HttpResponseMessage unauth = await http.GetAsync("/api/v1/metrics");
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

            // Authenticated requests succeed
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", webCfg.ApiToken);
            HttpResponseMessage metricsResp = await http.GetAsync("/api/v1/metrics");
            Assert.Equal(HttpStatusCode.OK, metricsResp.StatusCode);

            HttpResponseMessage reloadApi = await http.PostAsync("/api/v1/plugins/boulder.sample/reload", null);
            Assert.Equal(HttpStatusCode.OK, reloadApi.StatusCode);
            Assert.Equal(2, pluginManager.GetLoadedPlugins()[0].ReloadCount);

            HttpResponseMessage cmdResp = await http.PostAsJsonAsync("/api/v1/command", new ExecuteCommandRequest("/sample"));
            Assert.Equal(HttpStatusCode.OK, cmdResp.StatusCode);
            string body = await cmdResp.Content.ReadAsStringAsync();
            Assert.Contains("Boulder SamplePlugin active!", body);

            // 5. Unload plugin and verify 100% resource cleanup
            var unloadRes = await pluginManager.UnloadPluginAsync("boulder.sample");
            Assert.True(unloadRes.Success);
            Assert.Equal(0, packets.MiddlewareCount);
            Assert.Empty(pluginManager.GetLoadedPlugins());
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static string FindSamplePluginDll()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string candidate = Path.Combine(dir, "plugins", "Boulder.SamplePlugin", "bin");
            if (Directory.Exists(candidate))
            {
                string? found = Directory
                    .EnumerateFiles(candidate, "Boulder.SamplePlugin.dll", SearchOption.AllDirectories)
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

        throw new FileNotFoundException("Could not locate compiled Boulder.SamplePlugin.dll.");
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
