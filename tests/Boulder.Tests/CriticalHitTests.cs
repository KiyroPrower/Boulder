using System.Reflection;
using System.Runtime.CompilerServices;
using Boulder.Core.Commands;
using Boulder.Core.Events;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Core.Regions;
using Boulder.Core.Security;
using Boulder.Core.Services;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.ID;
using Xunit;

namespace Boulder.Tests;

public sealed class CriticalHitTests
{
    public sealed record DispatchedCombatText(int MsgType, string? Text);

    public class EngineAccessProxy : DispatchProxy
    {
        public Player[] Players { get; set; } = Array.Empty<Player>();
        public NPC[] Npcs { get; set; } = Array.Empty<NPC>();
        public List<DispatchedCombatText> Messages { get; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod?.Name switch
            {
                $"get_{nameof(IBoulderEngineAccess.Players)}" => Players,
                $"get_{nameof(IBoulderEngineAccess.Npcs)}" => Npcs,
                nameof(IBoulderEngineAccess.SendNetMessage) => RecordMessage(args!),
                _ => throw new NotSupportedException(targetMethod?.Name)
            };
        }

        private object? RecordMessage(object?[] args)
        {
            Messages.Add(new DispatchedCombatText((int)args[0]!, args[3]?.ToString()));
            return null;
        }
    }

    [Fact]
    public async Task CriticalHit_OnNpcHurt_HandlesNullExplosivesSetAndInventorySafely()
    {
        bool[]? previousExplosives = ItemID.Sets.Explosives;
        ItemID.Sets.Explosives = null;

        try
        {
            await RunWithHarnessAsync(async (events, plugins, player, bomb, engine) =>
            {
                Assert.Equal(1, await plugins.LoadAllFromDirectoryAsync());

                VerifyCombatClassification(events, player, engine);

                (bool reloaded, _, string reloadMessage) =
                    await plugins.HotReloadPluginAsync("boulder.catalog.criticalhit");
                Assert.True(reloaded, reloadMessage);

                player.inventory = new[] { bomb };
                events.Publish(new NpcHurtEvent(0, 1, 40, 4f, 1, isCritical: true, new StubPlayer(0, "Interloper")));
                Assert.Equal(0, events.IsolatedExceptions);
                Assert.Equal(4, engine.Messages.Count);
                Assert.Equal("Boom!", engine.Messages[3].Text);
            });
        }
        finally
        {
            ItemID.Sets.Explosives = previousExplosives;
        }
    }

    private static void VerifyCombatClassification(EventBus events, Player player, EngineAccessProxy proxy)
    {
        var attacker = new StubPlayer(0, "Interloper");

        events.Publish(new NpcHurtEvent(0, 1, 25, 4f, 1, isCritical: true, attacker));
        Assert.Equal(0, events.IsolatedExceptions);
        Assert.Single(proxy.Messages);
        Assert.Equal((int)PacketId.CreateCombatTextExtended, proxy.Messages[0].MsgType);
        Assert.Equal("Boom!", proxy.Messages[0].Text);

        var rangedItem = (Item)RuntimeHelpers.GetUninitializedObject(typeof(Item));
        rangedItem.type = 39;
        rangedItem.ranged = true;
        player.inventory = new[] { rangedItem };

        events.Publish(new NpcHurtEvent(0, 1, 30, 4f, 1, isCritical: true, attacker));
        Assert.Equal(0, events.IsolatedExceptions);
        Assert.Equal(2, proxy.Messages.Count);
        Assert.Equal("Biu biu!", proxy.Messages[1].Text);

        player.inventory = null!;
        events.Publish(new NpcHurtEvent(0, 1, 30, 4f, 1, isCritical: true, attacker));
        Assert.Equal(0, events.IsolatedExceptions);
        Assert.Equal(3, proxy.Messages.Count);
        Assert.Contains(proxy.Messages[2].Text, new[] { "Boom!", "Plop!", "Pop!" });

        events.Publish(new NpcHurtEvent(999, 1, 30, 4f, 1, isCritical: true, attacker));
        Assert.Equal(0, events.IsolatedExceptions);
        Assert.Equal(3, proxy.Messages.Count);
    }

    private static async Task RunWithHarnessAsync(
        Func<EventBus, PluginManager, Player, Item, EngineAccessProxy, Task> body)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"boulder_crit_{Guid.NewGuid():N}");
        try
        {
            string pluginsDir = StageCriticalHitPlugin(tempRoot);
            var npc = (NPC)RuntimeHelpers.GetUninitializedObject(typeof(NPC));
            npc.active = true;

            var bomb = (Item)RuntimeHelpers.GetUninitializedObject(typeof(Item));
            bomb.type = ItemID.Bomb;

            var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
            player.active = true;
            player.selectedItemState = new Player.SelectedItemState(player);
            player.inventory = new[] { bomb };

            var access = DispatchProxy.Create<IBoulderEngineAccess, EngineAccessProxy>();
            var proxy = (EngineAccessProxy)(object)access;
            proxy.Players = new[] { player };
            proxy.Npcs = new[] { npc };

            using ILoggerFactory loggers = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(Path.Combine(tempRoot, "boulder.db"));
            await db.InitializeSchemaAsync();

            var permissions = new PermissionService(new GroupRepository(db));
            await permissions.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var events = new EventBus(new TickProfiler(), loggers.CreateLogger<EventBus>());
            await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
            var commands = new CommandRegistry(services, loggers.CreateLogger<CommandRegistry>());

            await using var manager = new PluginManager(
                pluginsDir,
                new StubServer(commands),
                events,
                commands,
                new PacketPipeline(),
                permissions,
                regions,
                loggers,
                new PluginServiceRegistry(),
                new PluginStorageRepository(db));
            manager.AddHostService(access);

            await body(events, manager, player, bomb, proxy);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static string StageCriticalHitPlugin(string tempRoot)
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            string binDir = Path.Combine(directory, "plugins", "catalog", "Boulder.Plugin.CriticalHit", "bin");
            if (Directory.Exists(binDir))
            {
                string dllPath = Directory.EnumerateFiles(binDir, "Boulder.Plugin.CriticalHit.dll", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .First();
                string manifestPath = Path.Combine(directory, "plugins", "catalog", "Boulder.Plugin.CriticalHit", "plugin.json");

                string pluginsDir = Path.Combine(tempRoot, "plugins");
                string pluginDir = Path.Combine(pluginsDir, "Boulder.Plugin.CriticalHit");
                Directory.CreateDirectory(pluginDir);
                File.Copy(dllPath, Path.Combine(pluginDir, "Boulder.Plugin.CriticalHit.dll"), overwrite: true);
                File.Copy(manifestPath, Path.Combine(pluginDir, "plugin.json"), overwrite: true);
                return pluginsDir;
            }

            directory = Directory.GetParent(directory)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate Boulder.Plugin.CriticalHit build outputs.");
    }

    private sealed class StubPlayer : IBoulderPlayer
    {
        public StubPlayer(int index, string name)
        {
            Index = index;
            Name = name;
        }

        public int Index { get; }
        public string Name { get; }
        public bool IsConsole => false;
        public string GroupName => "default";
        public bool IsConnected => true;
        public bool IsAuthenticated => true;
        public long? AccountId => 1;
        public string? AccountName => Name;
        public string IpAddress => "127.0.0.1";
        public string ClientUuid => "crit-test";
        public int TileX => 0;
        public int TileY => 0;
        public float PositionX => 0f;
        public float PositionY => 0f;
        public int Health => 400;
        public int MaxHealth => 400;
        public int Mana => 200;
        public int MaxMana => 200;
        public bool IsDead => false;

        public bool HasPermission(string permission) => false;
        public void SendMessage(string message, RgbaColor? color = null) { }
        public void SetAuthentication(long accountId, string accountName, string groupName) { }
        public void SetGroup(string groupName) { }
        public void Kick(string reason) { }
        public void Heal(int amount) { }
        public void Teleport(int tileX, int tileY) { }
        public void SendRawPacket(byte[] framedPacket) { }
        public void SendNpcBuff(int npcIndex, int buffId, int durationTicks) { }
        public void SendWorldInfoOverride(bool? remixWorld = null, bool? tenthAnniversaryWorld = null) { }
        public void SyncWorldInfo() { }
        public SscCharacterSnapshot CaptureSscSnapshot() => throw new NotSupportedException();
        public void ApplySscSnapshot(SscCharacterSnapshot snapshot) => throw new NotSupportedException();
        public void AddBuff(int buffType, int durationTicks) { }
    }

    private sealed class StubServer : IBoulderServer
    {
        private readonly ICommandRegistry _commands;

        public StubServer(ICommandRegistry commands) => _commands = commands;

        public string Version => "0.6.0-test";
        public string EngineName => "CriticalHitTest";
        public bool IsRunning => true;
        public int MaxPlayers => 8;
        public IReadOnlyList<IBoulderPlayer> OnlinePlayers => Array.Empty<IBoulderPlayer>();
        public IBoulderPlayer? GetPlayer(int index) => null;
        public IBoulderPlayer? FindPlayerByName(string nameOrPartial) => null;
        public void Broadcast(string message, RgbaColor? color = null) { }
        public ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken ct = default) =>
            _commands.DispatchAsync(sender, rawCommand, ct);
        public void RunOnMainThread(Action action) => action();
        public WorldSummary GetWorldSummary() => new("CriticalHitTest", 4200, 1200, false, true, 0, 2100, 300);
        public ServerMetricsSnapshot GetMetricsSnapshot() => throw new NotSupportedException();
        public ValueTask SaveWorldAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
        public void RequestShutdown(string reason = "") { }
    }
}
