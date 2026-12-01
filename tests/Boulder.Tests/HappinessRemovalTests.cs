using Boulder.Core.Commands;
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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Boulder.Tests;

public sealed class HappinessRemovalTests
{
    private sealed class MockPlayer : IBoulderPlayer
    {
        public int Index => 0;
        public string Name => "PlayerOne";
        public bool IsConsole => false;
        public bool IsConnected => true;
        public bool IsAuthenticated => true;
        public long? AccountId => 1;
        public string? AccountName => "PlayerOne";
        public string GroupName => "owner";
        public string IpAddress => "127.0.0.1";
        public string ClientUuid => "u1";
        public int TileX => 100;
        public int TileY => 100;
        public int Health => 400;
        public int MaxHealth => 400;
        public int Mana => 200;
        public int MaxMana => 200;
        public bool IsDead => false;

        public int WorldInfoOverrideCalls { get; private set; }
        public bool? LastRemixFlag { get; private set; }
        public bool? LastAnnivFlag { get; private set; }
        public int SyncWorldInfoCalls { get; private set; }
        public (int Npc, int Buff, int Ticks)? LastNpcBuff { get; private set; }
        public System.Collections.Concurrent.ConcurrentQueue<(int Npc, int Buff, int Ticks)> NpcBuffs { get; } = new();

        public bool HasPermission(string permission) => true;
        public void SendMessage(string message, RgbaColor? color = null) { }
        public void SetAuthentication(long accountId, string accountName, string groupName) { }
        public void SetGroup(string groupName) { }
        public void Kick(string reason) { }
        public void Heal(int amount) { }
        public void Teleport(int tileX, int tileY) { }
        public void SendRawPacket(byte[] framedPacket) { }
        public void SendNpcBuff(int npcIndex, int buffId, int durationTicks)
        {
            LastNpcBuff = (npcIndex, buffId, durationTicks);
            NpcBuffs.Enqueue((npcIndex, buffId, durationTicks));
        }
        public void SendWorldInfoOverride(bool? remixWorld = null, bool? tenthAnniversaryWorld = null)
        {
            WorldInfoOverrideCalls++;
            LastRemixFlag = remixWorld;
            LastAnnivFlag = tenthAnniversaryWorld;
        }
        public void SyncWorldInfo() => SyncWorldInfoCalls++;
        public SscCharacterSnapshot CaptureSscSnapshot() => throw new NotImplementedException();
        public void ApplySscSnapshot(SscCharacterSnapshot snapshot) { }
    }

    private sealed class MockServer : IBoulderServer
    {
        private readonly MockPlayer _player;
        private readonly ICommandRegistry _cmds;
        public MockServer(MockPlayer player, ICommandRegistry cmds) { _player = player; _cmds = cmds; }

        public string Version => "0.3.0";
        public string EngineName => "Test";
        public bool IsRunning => true;
        public int MaxPlayers => 8;
        public IReadOnlyList<IBoulderPlayer> OnlinePlayers => new[] { _player };
        public IBoulderPlayer? GetPlayer(int index) => index == 0 ? _player : null;
        public IBoulderPlayer? FindPlayerByName(string nameOrPartial) => _player;
        public void Broadcast(string message, RgbaColor? color = null) { }
        public ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken ct = default) => _cmds.DispatchAsync(sender, rawCommand, ct);
        public void RunOnMainThread(Action action) => action();
        public WorldSummary GetWorldSummary() => new("Test", 4200, 1200, false, true, 0, 2100, 300);
        public ServerMetricsSnapshot GetMetricsSnapshot() => throw new NotImplementedException();
        public ValueTask SaveWorldAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
        public void RequestShutdown(string reason = "") { }
        public Boulder.Sdk.Engine.IWorld? World { get; set; }
    }

    private sealed class FakeNpc(int index, bool isTownNpc) : Boulder.Sdk.Engine.INpc
    {
        public int Index => index;
        public int Type => 17;
        public string FullName => "Npc";
        public bool IsActive => true;
        public bool IsBoss => false;
        public bool IsTownNpc => isTownNpc;
        public bool IsFriendly => isTownNpc;
        public int Life { get; set; } = 250;
        public int LifeMax => 250;
        public float X => 0;
        public float Y => 0;
        public void Teleport(float x, float y) { }
        public void Strike(int damage, float knockBack = 0f, int hitDirection = 0, bool crit = false) { }
        public void Kill() { }
    }

    private sealed class FakeWorld : Boulder.Sdk.Engine.IWorld
    {
        public string Name => "Test";
        public int Width => 4200;
        public int Height => 1200;
        public bool IsHardmode => false;
        public bool IsDayTime => true;
        public double Time => 0;
        public int SpawnX => 2100;
        public int SpawnY => 300;
        public Boulder.Sdk.Engine.TileSnapshot? GetTile(int x, int y) => null;
        public bool SetTile(int x, int y, ushort tileType, bool sync = true) => false;
        public bool ClearTile(int x, int y, bool sync = true) => false;
        public void SyncTileSquare(int x, int y, int width = 1, int height = 1) { }
        public IReadOnlyList<Boulder.Sdk.Engine.INpc> GetActiveNpcs() => new Boulder.Sdk.Engine.INpc[] { new FakeNpc(7, true), new FakeNpc(8, false) };
        public Boulder.Sdk.Engine.INpc? GetNpc(int index) => null;
        public int SpawnNpc(int npcType, int tileX, int tileY) => -1;
        public IReadOnlyList<Boulder.Sdk.Engine.IProjectile> GetActiveProjectiles() => Array.Empty<Boulder.Sdk.Engine.IProjectile>();
        public Boulder.Sdk.Engine.IProjectile? GetProjectile(int index) => null;
    }

    [Fact]
    public async Task HappinessRemoval_OverridesWorldInfoOnNpcTalk_AndRestoresOnCloseAndUnload()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"boulder_happy_{Guid.NewGuid():N}");
        string pluginsDir = Path.Combine(tempDir, "plugins");
        Directory.CreateDirectory(pluginsDir);
        string dll = FindPluginDll("Boulder.HappinessRemoval");
        File.Copy(dll, Path.Combine(pluginsDir, "Boulder.HappinessRemoval.dll"), overwrite: true);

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
            var player = new MockPlayer();
            var server = new MockServer(player, cmds);

            await using var pm = new PluginManager(pluginsDir, server, events, cmds, packets, perms, regions, lf);
            Assert.Equal(1, await pm.LoadAllFromDirectoryAsync());

            // 1. Simulate inbound Packet 40 (NpcTalk) opening Merchant (npc index 5)
            using (var w = new SpanPacketWriter(PacketId.NpcTalk))
            {
                w.WriteByte(0);   // player 0
                w.WriteInt16(5);  // npcIndex 5
                byte[] framed = w.ToFramedArray();
                Assert.True(packets.Execute(0, PacketDirection.Inbound, (byte)PacketId.NpcTalk, framed.AsSpan(3), out _));
            }

            Assert.Equal(1, player.WorldInfoOverrideCalls);
            Assert.True(player.LastRemixFlag);
            Assert.True(player.LastAnnivFlag);
            Assert.Equal((5, 119, 600), player.LastNpcBuff); // BuffID.Lovestruck

            // 2. Simulate inbound Packet 40 closing NPC dialogue (npcIndex = -1)
            using (var w = new SpanPacketWriter(PacketId.NpcTalk))
            {
                w.WriteByte(0);
                w.WriteInt16(-1);
                byte[] framed = w.ToFramedArray();
                Assert.True(packets.Execute(0, PacketDirection.Inbound, (byte)PacketId.NpcTalk, framed.AsSpan(3), out _));
            }

            Assert.Equal(1, player.SyncWorldInfoCalls); // Normal WorldInfo restored immediately!

            // The client computes the price at the moment of the click, so the discount buff must already be on
            // every Town NPC before any conversation: no talk packet is sent here.
            player.NpcBuffs.Clear();
            server.World = new FakeWorld();
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (player.NpcBuffs.IsEmpty && DateTime.UtcNow < deadline)
            {
                await Task.Delay(100);
            }

            Assert.Contains((7, 119, 600), player.NpcBuffs);
            Assert.DoesNotContain(player.NpcBuffs, b => b.Npc == 8);
            server.World = null;

            // 3. Test /happiness command + hot-reload
            var sender = new ConsoleCommandSender("Test", captureOutput: true);
            Assert.True(await cmds.DispatchAsync(sender, "/happiness status"));
            Assert.Contains(sender.CapturedOutput, l => l.Contains("Mode=dialogue"));

            var reload = await pm.HotReloadPluginAsync("boulder.happiness-removal");
            Assert.True(reload.Success, reload.Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static string FindPluginDll(string projectName)
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string candidate = Path.Combine(dir, "plugins", projectName, "bin");
            if (Directory.Exists(candidate))
            {
                string? found = Directory.EnumerateFiles(candidate, $"{projectName}.dll", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                if (found is not null) return found;
            }

            DirectoryInfo? parent = Directory.GetParent(dir);
            if (parent is null) break;
            dir = parent.FullName;
        }

        throw new FileNotFoundException($"Could not locate {projectName}.dll");
    }
}
