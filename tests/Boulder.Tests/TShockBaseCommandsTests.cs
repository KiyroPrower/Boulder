using System.Reflection;
using Boulder.Core.Commands;
using Boulder.Core.Configuration;
using Boulder.Core.Events;
using Boulder.Core.Profiler;
using Boulder.Core.Regions;
using Boulder.Core.Security;
using Boulder.Engine.Otapi.Commands;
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

public sealed class TShockBaseCommandsTests
{
    public class FakePlayerProxy : DispatchProxy
    {
        public int PlayerIndex { get; set; }
        public string PlayerName { get; set; } = "Tester";
        public string Group { get; set; } = "owner";
        public bool IsAuth { get; set; } = true;
        public int TileX { get; set; } = 100;
        public int TileY { get; set; } = 200;
        public int HealedAmount { get; private set; }
        public List<(int BuffType, int Ticks)> Buffs { get; } = new();
        public List<(int X, int Y)> Teleports { get; } = new();
        public List<string> Messages { get; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name switch
            {
                $"get_{nameof(IBoulderPlayer.Index)}" => PlayerIndex,
                $"get_{nameof(ICommandSender.Name)}" => PlayerName,
                $"get_{nameof(ICommandSender.IsConsole)}" => false,
                $"get_{nameof(IBoulderPlayer.IsConnected)}" => true,
                $"get_{nameof(IBoulderPlayer.IsAuthenticated)}" => IsAuth,
                $"get_{nameof(IBoulderPlayer.AccountName)}" => PlayerName,
                $"get_{nameof(IBoulderPlayer.GroupName)}" => Group,
                $"get_{nameof(IBoulderPlayer.TileX)}" => TileX,
                $"get_{nameof(IBoulderPlayer.TileY)}" => TileY,
                $"get_{nameof(IBoulderPlayer.PositionX)}" => TileX * 16f,
                $"get_{nameof(IBoulderPlayer.PositionY)}" => TileY * 16f,
                $"get_{nameof(IBoulderPlayer.Health)}" => 100,
                $"get_{nameof(IBoulderPlayer.MaxHealth)}" => 400,
                $"get_{nameof(IBoulderPlayer.Mana)}" => 20,
                $"get_{nameof(IBoulderPlayer.MaxMana)}" => 200,
                nameof(ICommandSender.HasPermission) => true,
                nameof(ICommandSender.SendMessage) => RecordMessage((string)args![0]!),
                nameof(IBoulderPlayer.SetGroup) => SetPlayerGroup((string)args![0]!),
                nameof(IBoulderPlayer.Teleport) => RecordTeleport((int)args![0]!, (int)args[1]!),
                nameof(IBoulderPlayer.Heal) => RecordHeal((int)args![0]!),
                nameof(IBoulderPlayer.AddBuff) => RecordBuff((int)args![0]!, (int)args[1]!),
                _ => null
            };

        private object? RecordMessage(string msg) { Messages.Add(msg); return null; }
        private object? SetPlayerGroup(string g) { Group = g; return null; }
        private object? RecordTeleport(int x, int y) { TileX = x; TileY = y; Teleports.Add((x, y)); return null; }
        private object? RecordHeal(int amt) { HealedAmount += amt; return null; }
        private object? RecordBuff(int id, int ticks) { Buffs.Add((id, ticks)); return null; }
    }

    public class FakeServerProxy : DispatchProxy
    {
        public List<IBoulderPlayer> Players { get; } = new();
        public List<string> Broadcasts { get; } = new();
        public bool ShutdownRequested { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name switch
            {
                $"get_{nameof(IBoulderServer.Version)}" => "0.6.0-test",
                $"get_{nameof(IBoulderServer.EngineName)}" => "TestEngine",
                $"get_{nameof(IBoulderServer.MaxPlayers)}" => 8,
                $"get_{nameof(IBoulderServer.OnlinePlayers)}" => Players,
                nameof(IBoulderServer.GetPlayer) => Players.FirstOrDefault(p => p.Index == (int)args![0]!),
                nameof(IBoulderServer.FindPlayerByName) => Players.FirstOrDefault(p =>
                    p.Name.Contains((string)args![0]!, StringComparison.OrdinalIgnoreCase)),
                nameof(IBoulderServer.Broadcast) => RecordBroadcast((string)args![0]!),
                nameof(IBoulderServer.RunOnMainThread) => RunInline((Action)args![0]!),
                nameof(IBoulderServer.GetWorldSummary) => new WorldSummary("TestWorld", 4200, 1200, false, true, 0, 2100, 300),
                nameof(IBoulderServer.RequestShutdown) => MarkShutdown(),
                _ => null
            };

        private object? RecordBroadcast(string msg) { Broadcasts.Add(msg); return null; }
        private static object? RunInline(Action action) { action(); return null; }
        private object? MarkShutdown() { ShutdownRequested = true; return null; }
    }

    [Fact]
    public async Task TShockCoreAndOtapiCommands_RegisterAndExecuteCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"boulder_tshock_cmds_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            using ILoggerFactory loggers = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(Path.Combine(tempDir, "boulder.db"));
            await db.InitializeSchemaAsync();
            var accounts = new AccountRepository(db);
            var groups = new GroupRepository(db);
            var permissions = new PermissionService(groups);
            await permissions.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var warps = new PluginStorageRepository(db).CreateScoped("boulder.warps");
            var events = new EventBus(new TickProfiler(), loggers.CreateLogger<EventBus>());
            await using ServiceProvider sp = new ServiceCollection().BuildServiceProvider();
            var commands = new CommandRegistry(sp, loggers.CreateLogger<CommandRegistry>());

            var serverObj = DispatchProxy.Create<IBoulderServer, FakeServerProxy>();
            var serverProxy = (FakeServerProxy)(object)serverObj;

            var p1Obj = DispatchProxy.Create<IBoulderPlayer, FakePlayerProxy>();
            var p1 = (FakePlayerProxy)(object)p1Obj;
            p1.PlayerIndex = 0;
            p1.PlayerName = "Alice";

            var p2Obj = DispatchProxy.Create<IBoulderPlayer, FakePlayerProxy>();
            var p2 = (FakePlayerProxy)(object)p2Obj;
            p2.PlayerIndex = 1;
            p2.PlayerName = "Bob";

            serverProxy.Players.Add(p1Obj);
            serverProxy.Players.Add(p2Obj);

            var config = new BoulderConfig();
            commands.RegisterModule("boulder.core", new TShockCoreCommands(serverObj, config, accounts, permissions, regions, events, warps));
            commands.RegisterModule("boulder.otapi", new OtapiAdminCommands(serverObj));

            // Verify key TShock commands are registered
            string[] expected =
            [
                "logout", "password", "accountinfo", "userinfo", "tempgroup", "whisper", "w", "reply", "r",
                "me", "motd", "serverinfo", "version", "playing", "pos", "off", "off-nosave", "reload",
                "godmode", "god", "warp", "heal", "kill", "slap", "buff", "gbuff", "respawn", "tphere",
                "tppos", "tpnpc", "time", "worldinfo", "worldmode", "hardmode", "setspawn", "wind",
                "settle", "forcehalloween", "forcexmas", "worldevent", "item", "i", "give", "clear",
                "butcher", "spawnmob", "sm", "spawnboss", "sb", "renamenpc", "clearangler", "serverpassword"
            ];
            foreach (string cmd in expected)
            {
                Assert.True(commands.HasCommand(cmd), $"Missing TShock command '/{cmd}'");
            }

            // Whisper + Reply
            Assert.True(await commands.DispatchAsync(p1Obj, "/whisper Bob hello"));
            Assert.Contains(p2.Messages, m => m.Contains("[PM from Alice]: hello"));
            Assert.True(await commands.DispatchAsync(p2Obj, "/reply hi"));
            Assert.Contains(p1.Messages, m => m.Contains("[PM from Bob]: hi"));

            // Warps
            Assert.True(await commands.DispatchAsync(p1Obj, "/warp add arena"));
            Assert.True(await commands.DispatchAsync(p2Obj, "/warp arena"));
            Assert.Contains((100, 200), p2.Teleports);
            Assert.True(await commands.DispatchAsync(p1Obj, "/warp del arena"));

            // Godmode cancels PlayerHurtEvent
            Assert.True(await commands.DispatchAsync(p1Obj, "/godmode"));
            var hurt = new PlayerHurtEvent(p1Obj, 50, 1, false, false);
            events.Publish(hurt);
            Assert.True(hurt.IsCancelled);

            // /tppos, /heal, /pos, /tempgroup, /reload, /off-nosave
            Assert.True(await commands.DispatchAsync(p2Obj, "/tppos 333 444"));
            Assert.Contains((333, 444), p2.Teleports);
            Assert.True(await commands.DispatchAsync(p1Obj, "/heal Bob 75"));
            Assert.Equal(75, p2.HealedAmount);
            Assert.True(await commands.DispatchAsync(p1Obj, "/tempgroup Bob member"));
            Assert.Equal("member", p2.Group);
            Assert.True(await commands.DispatchAsync(p1Obj, "/reload"));
            Assert.True(await commands.DispatchAsync(p1Obj, "/off-nosave"));
            Assert.True(serverProxy.ShutdownRequested);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
