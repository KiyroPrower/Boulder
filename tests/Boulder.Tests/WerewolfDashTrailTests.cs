using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using Boulder.Core.Commands;
using Boulder.Core.Events;
using Boulder.Core.Gameplay;
using Boulder.Core.Networking;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Core.Regions;
using Boulder.Core.Security;
using Boulder.Core.Services;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Gameplay;
using Boulder.Sdk.Models;
using Boulder.Sdk.Networking;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Xunit;

namespace Boulder.Tests;

public sealed class WerewolfDashTrailTests
{
    public sealed record NetCallRecord(int MsgType, int Number, float Number2, float Number3);

    public sealed record ProjectileSpawnRecord(float X, float Y, float Vx, float Vy, int Type, int Damage, float KnockBack, int Owner, float Ai1);

    public class TrailEngineProxy : DispatchProxy
    {
        public IEngineVersionAdapter Adapter { get; set; } = null!;
        public Player[] Players { get; set; } = Array.Empty<Player>();
        public NPC[] Npcs { get; set; } = Array.Empty<NPC>();
        public Projectile[] Projectiles { get; set; } = Array.Empty<Projectile>();
        public List<NetCallRecord> NetMessages { get; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod?.Name switch
            {
                $"get_{nameof(IBoulderEngineAccess.VersionAdapter)}" => Adapter,
                $"get_{nameof(IBoulderEngineAccess.Players)}" => Players,
                $"get_{nameof(IBoulderEngineAccess.Npcs)}" => Npcs,
                $"get_{nameof(IBoulderEngineAccess.Projectiles)}" => Projectiles,
                nameof(IBoulderEngineAccess.SendNetMessage) => RecordNet(args!),
                _ => throw new NotSupportedException(targetMethod?.Name)
            };
        }

        private object? RecordNet(object?[] args)
        {
            NetMessages.Add(new NetCallRecord((int)args[0]!, (int)args[4]!, (float)args[5]!, (float)args[6]!));
            return null;
        }
    }

    public class VersionAdapterProxy : DispatchProxy
    {
        public List<ProjectileSpawnRecord> Spawned { get; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IEngineVersionAdapter.SpawnProjectile))
            {
                Spawned.Add(new ProjectileSpawnRecord(
                    (float)args![1]!,
                    (float)args[2]!,
                    (float)args[3]!,
                    (float)args[4]!,
                    (int)args[5]!,
                    (int)args[6]!,
                    (float)args[7]!,
                    (int)args[8]!,
                    (float)args[10]!));
                return 0;
            }

            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    public class TransportAndPlayerProxy : DispatchProxy
    {
        public List<byte[]> RawBroadcasts { get; } = new();
        public List<string> Messages { get; } = new();
        public IGameplayRulesEngine Rules { get; set; } = null!;
        public IPacketService Packets { get; set; } = null!;
        public IBoulderPlayer SelfPlayer { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod?.Name switch
            {
                nameof(IPacketTransport.BroadcastRawPacket) => RecordRaw((byte[])args![0]!),
                nameof(ICommandSender.SendMessage) => RecordMessage((string)args![0]!),
                $"get_{nameof(ICommandSender.IsConsole)}" => true,
                $"get_{nameof(IBoulderServer.GameplayRules)}" => Rules,
                $"get_{nameof(IBoulderServer.PacketService)}" => Packets,
                $"get_{nameof(IBoulderServer.OnlinePlayers)}" => new[] { SelfPlayer },
                $"get_{nameof(IBoulderServer.MaxPlayers)}" => 8,
                $"get_{nameof(IBoulderServer.IsRunning)}" => true,
                $"get_{nameof(IBoulderServer.Version)}" => "0.6.0-test",
                $"get_{nameof(IBoulderServer.EngineName)}" => "TrailTest",
                nameof(IBoulderServer.GetPlayer) => (int)args![0]! == 0 ? SelfPlayer : null,
                nameof(IBoulderServer.RunOnMainThread) => RunInline((Action)args![0]!),
                $"get_{nameof(IBoulderPlayer.Index)}" => 0,
                $"get_{nameof(IBoulderPlayer.Name)}" => "Hunter",
                $"get_{nameof(IBoulderPlayer.IsConnected)}" => true,
                $"get_{nameof(IBoulderPlayer.IsDead)}" => false,
                $"get_{nameof(IBoulderPlayer.PositionX)}" => 500f,
                $"get_{nameof(IBoulderPlayer.PositionY)}" => 200f,
                nameof(IBoulderPlayer.HasPermission) => true,
                _ => null
            };
        }

        private object? RecordRaw(byte[] packet)
        {
            RawBroadcasts.Add(packet);
            return null;
        }

        private object? RecordMessage(string message)
        {
            Messages.Add(message);
            return null;
        }

        private static object? RunInline(Action action)
        {
            action();
            return null;
        }
    }

    private sealed class TrailCommandSender : ICommandSender
    {
        public List<string> Messages { get; } = new();
        public string Name => "Admin";
        public bool IsConsole => true;
        public string GroupName => "owner";
        public bool HasPermission(string permission) => true;
        public void SendMessage(string message, RgbaColor? color = null) => Messages.Add(message);
    }

    [Fact]
    public async Task WerewolfDash_EmitsShadowParticles_LaunchSmoke_AndZeroDamageTrailProjectiles()
    {
        await RunPluginHarnessAsync(enabledTrail: true, async (rules, commands, transport, engineProxy, adapterProxy) =>
        {
            // Enraged Werewolf (< 50% HP) reaches Windup and Frenzy Dash cleanly without touching Main.dayTime
            float x = 250f, y = 200f, vx = 2f, vy = 0f;
            for (int t = 0; t < 2; t++)
            {
                Assert.False(rules.EvaluateNpcAi(new NpcAiContext(5, 104, 0, x, y, vx, vy, 0, 100, 400)));
            }

            // Windup for 6 ticks (FrenzyWindupTicks = 6)
            for (int t = 0; t < 6; t++)
            {
                var step = new NpcAiContext(5, 104, 0, x, y, vx, vy, 0, 100, 400);
                Assert.True(rules.EvaluateNpcAi(step));
                vx = step.VelocityX;
                vy = step.VelocityY;
            }

            Assert.Empty(transport.RawBroadcasts);
            Assert.Empty(adapterProxy.Spawned);

            // Launch + 6 ticks of active Dash (interval = 2 -> launch + t=2 + t=4 + end if finished)
            for (int t = 0; t < 7; t++)
            {
                var dashStep = new NpcAiContext(5, 104, 0, x, y, vx, vy, 0, 100, 400);
                Assert.True(rules.EvaluateNpcAi(dashStep));
                vx = dashStep.VelocityX;
                vy = dashStep.VelocityY;
                x += vx;
                engineProxy.Npcs[5].position = new Microsoft.Xna.Framework.Vector2(x, y);
            }

            // ParticleOrchestrator NetParticlesModule frames (PacketId.LoadNetModule = 82)
            Assert.NotEmpty(transport.RawBroadcasts);
            List<byte> emittedTypes = transport.RawBroadcasts
                .Where(p => p.Length == 27 && p[2] == (byte)PacketId.LoadNetModule)
                .Select(p => p[5])
                .ToList();

            Assert.Contains((byte)ParticleOrchestraType.BlackLightningSmall, emittedTypes);
            Assert.Contains((byte)ParticleOrchestraType.ShadowbeamHostile, emittedTypes);
            Assert.Contains((byte)ParticleOrchestraType.StormlightningWindup, emittedTypes);

            // Tabi-style launch PoofOfSmoke (106) and zero-damage BlowupSmoke (594) projectiles
            Assert.Contains(engineProxy.NetMessages, m => m.MsgType == (int)PacketId.PoofOfSmoke);
            Assert.NotEmpty(adapterProxy.Spawned);
            Assert.All(adapterProxy.Spawned, p =>
            {
                Assert.Equal(ProjectileID.BlowupSmoke, p.Type);
                Assert.Equal(0, p.Damage);
                Assert.Equal(0f, p.KnockBack);
                Assert.Equal(255, p.Owner);
                Assert.Equal(115f, p.Ai1);
            });
            Assert.Contains(engineProxy.NetMessages, m => m.MsgType == (int)PacketId.ProjectileNew);

            // Check continuous Shadowbeam coordinates use finite positions matching Packet 82 layout
            byte[] beamPacket = transport.RawBroadcasts.First(p => p[5] == (byte)ParticleOrchestraType.ShadowbeamHostile);
            ushort frameLen = BinaryPrimitives.ReadUInt16LittleEndian(beamPacket.AsSpan(0, 2));
            Assert.Equal((ushort)27, frameLen);
            Assert.Equal(10000, BinaryPrimitives.ReadInt32LittleEndian(beamPacket.AsSpan(22, 4)));

            var sender = new TrailCommandSender();
            Assert.True(await commands.DispatchAsync(sender, "/wdash status"));
            Assert.Contains(sender.Messages, m => m.Contains("Trails=") && !m.Contains("Trails=0"));
        });
    }

    [Fact]
    public async Task WerewolfDash_EmitsNoTrail_WhenDisableConfigured()
    {
        await RunPluginHarnessAsync(enabledTrail: false, async (rules, commands, transport, engineProxy, adapterProxy) =>
        {
            float x = 250f, vx = 2f, vy = 0f;
            for (int t = 0; t < 16; t++)
            {
                var step = new NpcAiContext(5, 104, 0, x, 200f, vx, vy, 0, 100, 400);
                rules.EvaluateNpcAi(step);
                vx = step.VelocityX;
                vy = step.VelocityY;
                x += vx;
            }

            Assert.Empty(transport.RawBroadcasts);
            Assert.Empty(adapterProxy.Spawned);
            Assert.DoesNotContain(engineProxy.NetMessages, m => m.MsgType is (int)PacketId.PoofOfSmoke or (int)PacketId.ProjectileNew);
            var sender = new TrailCommandSender();
            Assert.True(await commands.DispatchAsync(sender, "/wdash status"));
            Assert.True(sender.Messages.Any(m => m.Contains("Trails=0")), string.Join(" | ", sender.Messages));
        });
    }

    private static async Task RunPluginHarnessAsync(
        bool enabledTrail,
        Func<GameplayRulesEngine, CommandRegistry, TransportAndPlayerProxy, TrailEngineProxy, VersionAdapterProxy, Task> body)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"boulder_wtrail_{Guid.NewGuid():N}");
        try
        {
            string pluginsDir = StagePluginAndConfig(temp, enabledTrail);
            using ILoggerFactory loggers = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(Path.Combine(temp, "boulder.db"));
            await db.InitializeSchemaAsync();
            var permissions = new PermissionService(new GroupRepository(db));
            await permissions.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var events = new EventBus(new TickProfiler(), loggers.CreateLogger<EventBus>());
            var rules = new GameplayRulesEngine(loggers.CreateLogger<GameplayRulesEngine>());
            var sharedServices = new PluginServiceRegistry();

            var proxy = (TransportAndPlayerProxy)(object)DispatchProxy.Create<IBoulderServer, TransportAndPlayerProxy>();
            var transport = (TransportAndPlayerProxy)(object)DispatchProxy.Create<IPacketTransport, TransportAndPlayerProxy>();
            var player = (IBoulderPlayer)(object)DispatchProxy.Create<IBoulderPlayer, TransportAndPlayerProxy>();
            var packetService = new PacketService(
                (IPacketTransport)(object)transport,
                loggers.CreateLogger<PacketService>());
            proxy.Rules = rules;
            proxy.Packets = packetService;
            proxy.SelfPlayer = player;

            var adapterAccess = DispatchProxy.Create<IEngineVersionAdapter, VersionAdapterProxy>();
            var adapterProxy = (VersionAdapterProxy)(object)adapterAccess;
            var engineAccess = DispatchProxy.Create<IBoulderEngineAccess, TrailEngineProxy>();
            var engineProxy = (TrailEngineProxy)(object)engineAccess;
            engineProxy.Adapter = adapterAccess;
            engineProxy.Npcs = CreateNpcArrayWithWerewolf(5);
            engineProxy.Players = CreatePlayerArray(0);
            engineProxy.Projectiles = new[] { (Projectile)RuntimeHelpers.GetUninitializedObject(typeof(Projectile)) };

            await using ServiceProvider sp = new ServiceCollection().BuildServiceProvider();
            var commands = new CommandRegistry(sp, loggers.CreateLogger<CommandRegistry>());

            await using var manager = new PluginManager(
                pluginsDir, (IBoulderServer)(object)proxy, events, commands, new PacketPipeline(),
                permissions, regions, loggers, sharedServices);
            manager.RegisterCleaner(rules);
            manager.AddHostService(engineAccess);

            Assert.Equal(1, await manager.LoadAllFromDirectoryAsync());
            await body(rules, commands, transport, engineProxy, adapterProxy);
        }
        finally
        {
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, recursive: true);
            }
        }
    }

    private static string StagePluginAndConfig(string tempRoot, bool enabledTrail)
    {
        string pluginsDir = Path.Combine(tempRoot, "plugins");
        string pluginFolder = Path.Combine(pluginsDir, "Boulder.Challenger.WerewolfDash");
        Directory.CreateDirectory(pluginFolder);

        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            string binDir = Path.Combine(dir, "plugins", "Boulder.Challenger.WerewolfDash", "bin");
            if (Directory.Exists(binDir))
            {
                string dll = Directory.EnumerateFiles(binDir, "Boulder.Challenger.WerewolfDash.dll", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc).First();
                string manifest = Path.Combine(dir, "plugins", "Boulder.Challenger.WerewolfDash", "plugin.json");
                File.Copy(dll, Path.Combine(pluginFolder, "Boulder.Challenger.WerewolfDash.dll"), overwrite: true);
                File.Copy(manifest, Path.Combine(pluginFolder, "plugin.json"), overwrite: true);
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }

        string dataDir = Path.Combine(pluginsDir, "data", "boulder.challenger.werewolfdash");
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(Path.Combine(dataDir, "config.json"), $$"""
            {
              "Enabled": true,
              "InitialSpawnCooldownTicks": 2,
              "WindupTicks": 8,
              "FrenzyWindupTicks": 6,
              "DashDurationTicks": 6,
              "RecoveryTicks": 4,
              "CooldownTicks": 20,
              "EnableAfterimageTrail": {{enabledTrail.ToString().ToLowerInvariant()}},
              "AfterimageTrailIntervalTicks": 2,
              "EnableAfterimageSmokeProjectiles": true,
              "RequireLineOfSight": false
            }
            """);
        return pluginsDir;
    }

    private static NPC[] CreateNpcArrayWithWerewolf(int index)
    {
        var npcs = new NPC[index + 1];
        var npc = (NPC)RuntimeHelpers.GetUninitializedObject(typeof(NPC));
        npc.active = true;
        npc.width = 18;
        npc.height = 40;
        npc.position = new Microsoft.Xna.Framework.Vector2(250f, 200f);
        npcs[index] = npc;
        return npcs;
    }

    private static Player[] CreatePlayerArray(int index)
    {
        var players = new Player[index + 1];
        var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        player.active = true;
        player.dead = false;
        player.width = 20;
        player.height = 42;
        player.position = new Microsoft.Xna.Framework.Vector2(500f, 200f);
        players[index] = player;
        return players;
    }
}
