using Boulder.Core.Commands;
using Boulder.Core.Events;
using Boulder.Core.Gameplay;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Core.Regions;
using Boulder.Core.Security;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Gameplay;
using Boulder.Sdk.Models;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Boulder.Tests;

/// <summary>
/// End-to-end host tests for the Boulder API 2.0 Challenger Werewolf Dash plugin:
/// AI dash cycle (Cooldown -> Windup -> Dashing -> Recovery -> Cooldown), counter-stagger,
/// mid-dash poise, Bleeding debuff on dash hit, /wdash commands, and collectible ALC hot-reload.
/// </summary>
public sealed class WerewolfDashTests
{
    private const int WerewolfNpcId = 104;
    private const int BleedingBuffId = 30;

    [Fact]
    public async Task WerewolfDashPlugin_ExecutesDashCycle_CounterStagger_Debuffs_AndHotReloadsCleanly()
    {
        string temp = Path.Combine(Path.GetTempPath(), $"boulder_wdash_{Guid.NewGuid():N}");
        string pluginsDir = Path.Combine(temp, "plugins");
        string pluginFolder = Path.Combine(pluginsDir, "Boulder.Challenger.WerewolfDash");
        Directory.CreateDirectory(pluginFolder);

        string dllPath = FindPluginFile("Boulder.Challenger.WerewolfDash", "Boulder.Challenger.WerewolfDash.dll");
        string manifestPath = FindPluginFile("Boulder.Challenger.WerewolfDash", "plugin.json");
        File.Copy(dllPath, Path.Combine(pluginFolder, "Boulder.Challenger.WerewolfDash.dll"), overwrite: true);
        File.Copy(manifestPath, Path.Combine(pluginFolder, "plugin.json"), overwrite: true);

        // Speed up initial spawn cooldown in plugin config so the test exercises full cycles rapidly.
        string dataDir = Path.Combine(pluginsDir, "data", "boulder.challenger.werewolfdash");
        Directory.CreateDirectory(dataDir);
        await File.WriteAllTextAsync(Path.Combine(dataDir, "config.json"), """
            {
              "Enabled": true,
              "InitialSpawnCooldownTicks": 2,
              "WindupTicks": 12,
              "DashDurationTicks": 10,
              "RecoveryTicks": 6,
              "CooldownTicks": 30,
              "DashSpeed": 13.5,
              "FrenzyDashSpeed": 15.5,
              "WindupCounterMultiplier": 1.25,
              "StaggerDamageThreshold": 60,
              "MidDashDamageTakenMultiplier": 0.85,
              "BleedingDurationTicks": 240,
              "RequireLineOfSight": false
            }
            """);

        try
        {
            using ILoggerFactory loggers = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(Path.Combine(temp, "boulder.db"));
            await db.InitializeSchemaAsync();
            var permissions = new PermissionService(new GroupRepository(db));
            await permissions.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var events = new EventBus(new TickProfiler(), loggers.CreateLogger<EventBus>());
            var rules = new GameplayRulesEngine(loggers.CreateLogger<GameplayRulesEngine>());

            var player = new TestPlayer(0, "Hunter", x: 500f, y: 200f);
            var server = new TestServer(rules, player);
            await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
            var commands = new CommandRegistry(services, loggers.CreateLogger<CommandRegistry>());

            await using var manager = new PluginManager(
                pluginsDir,
                server,
                events,
                commands,
                new PacketPipeline(),
                permissions,
                regions,
                loggers);
            manager.RegisterCleaner(rules);

            int loaded = await manager.LoadAllFromDirectoryAsync();
            Assert.Equal(1, loaded);
            Assert.True(rules.HasNpcAiProviders);
            Assert.True(rules.HasCombatRules);

            // 1. Non-werewolf NPC (Zombie = 3) must remain completely untouched
            var zombieCtx = new NpcAiContext(1, npcType: 3, aiStyle: 3, x: 250f, y: 200f, velocityX: 1f, velocityY: 0f, targetPlayerIndex: 0, life: 50, lifeMax: 50);
            Assert.False(rules.EvaluateNpcAi(zombieCtx));
            Assert.False(zombieCtx.ApplyMutations);

            // 2. Werewolf (104) 250px away from target -> 2 cooldown ticks, then enters Windup (skips vanilla AI, brakes)
            float vx = 2f, vy = 0f;
            for (int t = 0; t < 2; t++)
            {
                var cd = new NpcAiContext(5, WerewolfNpcId, 3, 250f, 200f, vx, vy, 0, 400, 400);
                Assert.False(rules.EvaluateNpcAi(cd));
            }

            var windupStart = new NpcAiContext(5, WerewolfNpcId, 3, 250f, 200f, 2f, 0f, 0, 400, 400);
            Assert.True(rules.EvaluateNpcAi(windupStart));
            Assert.True(windupStart.ApplyMutations);
            Assert.True(MathF.Abs(windupStart.VelocityX) < 1f, $"Expected Werewolf to halt during windup, got vx={windupStart.VelocityX}");

            // 3. Light hit during Windup applies 1.25x counter-hit multiplier WITHOUT staggering (< 60 threshold)
            var lightHit = new CombatDamageContext("pve", baseDamage: 40, targetDefense: 0, isCritical: false, knockBack: 0f, attackerPlayer: player, npcIndex: 5, npcType: WerewolfNpcId);
            rules.EvaluateCombat(lightHit);
            Assert.Equal(50, lightHit.ComputeEffectiveDamage()); // 40 * 1.25 = 50 (< 60, still winding up)

            // 4. Advance remaining windup ticks -> Werewolf launches Dash at >= 13.5 px/tick toward player (+X)!
            float maxDashVx = 0f;
            for (int t = 0; t < 12; t++)
            {
                var step = new NpcAiContext(5, WerewolfNpcId, 3, 250f, 200f, vx, vy, 0, 400, 400);
                Assert.True(rules.EvaluateNpcAi(step));
                vx = step.VelocityX;
                vy = step.VelocityY;
                if (vx > maxDashVx)
                {
                    maxDashVx = vx;
                }
            }

            Assert.True(maxDashVx >= 13.0f, $"Expected dash launch speed >= 13.0, got {maxDashVx}");

            // 5. Mid-dash poise: striking dashing Werewolf reduces damage by 0.85x
            var midDashHit = new CombatDamageContext("pve", baseDamage: 100, targetDefense: 0, isCritical: false, knockBack: 0f, attackerPlayer: player, npcIndex: 5, npcType: WerewolfNpcId);
            rules.EvaluateCombat(midDashHit);
            Assert.Equal(85, midDashHit.ComputeEffectiveDamage());

            // 6. PlayerHurtEvent from dashing Werewolf applies Bleeding debuff once per dash
            events.Publish(new PlayerHurtEvent(player, 45, 1, isPvp: false, isCritical: false, sourceNpcIndex: 5));
            events.Publish(new PlayerHurtEvent(player, 45, 1, isPvp: false, isCritical: false, sourceNpcIndex: 5)); // Duplicate in same dash ignored
            Assert.Equal(1, player.AddedBuffs.Count(b => b.BuffType == BleedingBuffId && b.Duration == 240));

            // 7. Counter-Stagger test on a second Werewolf (slot #6): heavy hit during Windup cancels the dash!
            for (int t = 0; t < 3; t++)
            {
                rules.EvaluateNpcAi(new NpcAiContext(6, WerewolfNpcId, 3, 250f, 200f, 2f, 0f, 0, 400, 400));
            }

            var heavyCounter = new CombatDamageContext("pve", baseDamage: 80, targetDefense: 0, isCritical: false, knockBack: 0f, attackerPlayer: player, npcIndex: 6, npcType: WerewolfNpcId);
            rules.EvaluateCombat(heavyCounter);
            Assert.Equal(100, heavyCounter.ComputeEffectiveDamage()); // 80 * 1.25 = 100 >= 60 -> STAGGER!

            // Next tick on staggered slot #6 must return to vanilla AI (Cooldown)
            var afterStagger = new NpcAiContext(6, WerewolfNpcId, 3, 250f, 200f, 1f, 0f, 0, 300, 400);
            Assert.False(rules.EvaluateNpcAi(afterStagger));

            // 8. Death event cleans up tracked slot
            events.Publish(new NpcDeathEvent(5, WerewolfNpcId, "Werewolf", false, 300f, 200f));

            // 9. /wdash status command reports dash, stagger, and debuff telemetry
            var sender = new TestSender();
            Assert.True(await commands.DispatchAsync(sender, "/wdash status"));
            Assert.Contains(sender.Messages, m => m.Contains("Dashes=1") && m.Contains("Staggers=1") && m.Contains("Debuffs=1"));

            // 10. Hot-reload and unload release the collectible ALC and clean all rules/commands/events!
            var reload = await manager.HotReloadPluginAsync("boulder.challenger.werewolfdash");
            Assert.True(reload.Success, reload.Message);

            var unload = await manager.UnloadPluginAsync("boulder.challenger.werewolfdash");
            Assert.True(unload.Success, unload.Message);
            Assert.True(unload.ContextCollected, $"Expected collectible ALC unload, got: {unload.Message}");
            Assert.False(rules.HasNpcAiProviders);
            Assert.False(rules.HasCombatRules);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }

    private static string FindPluginFile(string project, string fileName)
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            string bin = Path.Combine(directory, "plugins", project, "bin");
            if (Directory.Exists(bin))
            {
                string? hit = Directory.EnumerateFiles(bin, fileName, SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (hit is not null)
                {
                    return hit;
                }
            }

            directory = Directory.GetParent(directory)?.FullName;
        }

        throw new FileNotFoundException($"{project}/{fileName}");
    }

    private sealed class TestSender : ICommandSender
    {
        public List<string> Messages { get; } = new();
        public string Name => "Admin";
        public bool IsConsole => true;
        public string GroupName => "owner";
        public bool HasPermission(string permission) => true;
        public void SendMessage(string message, RgbaColor? color = null) => Messages.Add(message);
    }

    private sealed class TestPlayer : IBoulderPlayer
    {
        public TestPlayer(int index, string name, float x, float y)
        {
            Index = index;
            Name = name;
            PositionX = x;
            PositionY = y;
        }

        public List<(int BuffType, int Duration)> AddedBuffs { get; } = new();
        public int Index { get; }
        public string Name { get; }
        public bool IsConsole => false;
        public string GroupName => "default";
        public bool IsConnected => true;
        public bool IsAuthenticated => true;
        public long? AccountId => 1;
        public string? AccountName => Name;
        public string IpAddress => "127.0.0.1";
        public string ClientUuid => "test";
        public int TileX => (int)(PositionX / 16f);
        public int TileY => (int)(PositionY / 16f);
        public float PositionX { get; }
        public float PositionY { get; }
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
        public void AddBuff(int buffType, int durationTicks) => AddedBuffs.Add((buffType, durationTicks));
    }

    private sealed class TestServer : IBoulderServer
    {
        private readonly IBoulderPlayer _player;

        public TestServer(IGameplayRulesEngine rules, IBoulderPlayer player)
        {
            GameplayRules = rules;
            _player = player;
        }

        public string Version => "0.6.0-alpha.1";
        public string EngineName => "Test";
        public bool IsRunning => true;
        public int MaxPlayers => 8;
        public IGameplayRulesEngine? GameplayRules { get; }
        public IReadOnlyList<IBoulderPlayer> OnlinePlayers => new[] { _player };
        public IBoulderPlayer? GetPlayer(int index) => index == _player.Index ? _player : null;
        public IBoulderPlayer? FindPlayerByName(string nameOrPartial) => _player;
        public void Broadcast(string message, RgbaColor? color = null) { }
        public ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken ct = default) => ValueTask.FromResult(false);
        public void RunOnMainThread(Action action) => action();
        public WorldSummary GetWorldSummary() => new("Test", 4200, 1200, true, false, 1000, 2100, 300);
        public ServerMetricsSnapshot GetMetricsSnapshot() => throw new NotSupportedException();
        public ValueTask SaveWorldAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
        public void RequestShutdown(string reason = "") { }
    }
}
