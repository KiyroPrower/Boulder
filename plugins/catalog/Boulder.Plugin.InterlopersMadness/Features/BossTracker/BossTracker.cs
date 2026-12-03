using System.Buffers.Binary;
using System.Text.Json;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.InterlopersMadness;

internal sealed class BossTracker : IFeature
{
    private const int MinHealOtherPayloadLength = 3;

    // Instance-scoped so collectible AssemblyLoadContext is never pinned by cached reflection metadata.
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
    private readonly object _gate = new();
    private readonly List<FightRecord> _history = new();
    private readonly HashSet<(int Index, int Type)> _tracked = new();
    private readonly IBoulderEngineAccess? _engine;
    private readonly IBoulderServer _server;
    private readonly ILogger _logger;
    private readonly string _bossFightsDirectory;

    private BossTrackerConfig _config = new();
    private HashSet<int> _extraBossIds = new();
    private FightRecord? _current;
    private bool _anyBossKilled;
    private long _now;
    private long _lastBossAliveTick;

    public string Name => "BossTracker";
    public bool Enabled => _config.Enabled;

    public BossTracker(IBoulderEngineAccess? engine, IPluginContext context)
    {
        _engine = engine;
        _server = context.Server;
        _logger = context.Logger;
        _bossFightsDirectory = Path.Combine(context.DataDirectory, "BossFights");
    }

    public void Reload(MadnessConfig config)
    {
        lock (_gate)
        {
            _config = config.BossTracker;
            _extraBossIds = new HashSet<int>(_config.ExtraBossNpcIds);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _history.Clear();
            _tracked.Clear();
            _current = null;
            _anyBossKilled = false;
            _lastBossAliveTick = 0L;
        }
    }

    public void OnNpcHurt(NpcHurtEvent evt)
    {
        IBoulderEngineAccess? engine = _engine;
        IBoulderPlayer? attacker = evt.Attacker;
        if (engine is null
            || !Enabled
            || evt.IsCancelled
            || attacker is null
            || (uint)evt.NpcIndex >= (uint)Main.maxNPCs
            || (uint)evt.NpcIndex >= (uint)engine.Npcs.Length
            || (uint)attacker.Index >= (uint)engine.Players.Length)
        {
            return;
        }

        NPC npc = engine.Npcs[evt.NpcIndex];
        if (!IsBoss(npc))
        {
            return;
        }

        int damage = CalculateEffectiveDamage(engine.Npcs, npc, evt.Damage, evt.IsCritical);
        (string weapon, string weaponClass) = DescribeWeapon(engine.Players[attacker.Index]);

        lock (_gate)
        {
            EnsureFightStartedLocked();
            _tracked.Add((evt.NpcIndex, npc.type));
            NoteBossLocked(npc);
            _current!.Player(attacker.Name).RecordHit(damage, evt.IsCritical, weapon, weaponClass, _now);
        }
    }

    public void OnPlayerHurt(PlayerHurtEvent evt)
    {
        if (!Enabled || evt.IsCancelled || evt.IsPvp)
        {
            return;
        }

        lock (_gate)
        {
            if (_current is null)
            {
                return;
            }

            PlayerFightStats stats = _current.Player(evt.Player.Name);
            stats.DamageTaken += evt.Damage;
            stats.TimesHit++;
        }
    }

    public void OnPlayerDeath(PlayerDeathEvent evt)
    {
        if (!Enabled || evt.IsCancelled)
        {
            return;
        }

        lock (_gate)
        {
            if (_current is not null)
            {
                _current.Player(evt.Player.Name).Deaths++;
            }
        }
    }

    public void OnNpcKilled(NpcKilledEvent evt)
    {
        if (!Enabled)
        {
            return;
        }

        lock (_gate)
        {
            if (_current is null)
            {
                return;
            }

            if (_tracked.Contains((evt.NpcIndex, evt.NpcType))
                || evt.IsBoss
                || _extraBossIds.Contains(evt.NpcType))
            {
                _anyBossKilled = true;
            }
        }
    }

    public bool OnPacketFilter(
        int clientId,
        PacketDirection direction,
        PacketId packetId,
        ReadOnlySpan<byte> payload,
        out string? rejectReason)
    {
        rejectReason = null;
        if (direction != PacketDirection.Inbound
            || packetId != PacketId.PlayerHealOther
            || payload.Length < MinHealOtherPayloadLength
            || !Enabled)
        {
            return true;
        }

        short amount = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(1, 2));
        if (amount <= 0)
        {
            return true;
        }

        IBoulderPlayer? healer = _server.GetPlayer(clientId);
        if (healer is null)
        {
            return true;
        }

        lock (_gate)
        {
            if (_current is not null)
            {
                _current.Player(healer.Name).HealedOthers += amount;
            }
        }

        return true;
    }

    public void Update(long tick)
    {
        _now = tick;
        IBoulderEngineAccess? engine = _engine;
        if (engine is null)
        {
            return;
        }

        FightRecord? finished = null;
        BossTrackerConfig configSnapshot;

        lock (_gate)
        {
            if (_current is null || !Enabled)
            {
                return;
            }

            configSnapshot = _config;
            bool anyBossAlive = ScanLiveBossesLocked(engine.Npcs);
            if (anyBossAlive)
            {
                _lastBossAliveTick = tick;
            }

            TickDeadPlayersLocked(engine.Players);
            if (!anyBossAlive && tick - _lastBossAliveTick >= configSnapshot.EndGraceTicks)
            {
                _current.EndTick = _lastBossAliveTick;
                _current.Victory = _anyBossKilled;
                finished = _current;
                _current = null;
                _tracked.Clear();
                _anyBossKilled = false;
            }
        }

        if (finished is not null)
        {
            Finish(finished, configSnapshot);
        }
    }

    public void HandleCommand(CommandContext ctx)
    {
        IReadOnlyList<string> args = ctx.Args;
        lock (_gate)
        {
            if (args.Count > 0 && args[0].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                ReplyListLocked(ctx);
                return;
            }

            (FightRecord? fight, int playerArgOffset) = ResolveRequestedFightLocked(args);
            if (fight is null)
            {
                ctx.ReplyInfo(_config.NoFightMessage);
                return;
            }

            if (args.Count <= playerArgOffset)
            {
                ReplySummaryLocked(ctx, fight);
                return;
            }

            string playerName = ctx.JoinArgs(playerArgOffset);
            ReplyPlayerDetailLocked(ctx, fight, playerName);
        }
    }

    private bool IsBoss(NPC? npc) =>
        npc is not null && npc.active && (npc.boss || _extraBossIds.Contains(npc.type));

    private static int CalculateEffectiveDamage(NPC[] npcs, NPC npc, int rawDamage, bool isCritical)
    {
        NPC target = npc.realLife >= 0 && npc.realLife < npcs.Length ? npcs[npc.realLife] : npc;
        double effective = Math.Max(1.0, Main.CalculateDamageNPCsTake(rawDamage, npc.defense) * (isCritical ? 2.0 : 1.0));
        if (npc.takenDamageMultiplier > 1f)
        {
            effective *= npc.takenDamageMultiplier;
        }

        return (int)Math.Min(effective, Math.Max(0, target.life));
    }

    private static (string Weapon, string Class) DescribeWeapon(Player? nativePlayer)
    {
        if (nativePlayer is null)
        {
            return ("(no weapon held)", "Other");
        }

        int selected = nativePlayer.selectedItem;
        Item? held = (uint)selected < (uint)nativePlayer.inventory.Length
            ? nativePlayer.inventory[selected]
            : null;
        if (held is null || held.type <= 0 || held.damage <= 0)
        {
            return ("(no weapon held)", "Other");
        }

        string weaponClass = held.summon || held.sentry ? "Summoner"
            : held.melee ? "Melee"
            : held.ranged ? "Ranged"
            : held.magic ? "Magic"
            : "Other";
        return (held.Name, weaponClass);
    }

    private void EnsureFightStartedLocked()
    {
        if (_current is not null)
        {
            return;
        }

        _current = new FightRecord
        {
            StartTick = _now,
            StartedUtc = DateTime.UtcNow
        };
        _lastBossAliveTick = _now;
        _tracked.Clear();
        _anyBossKilled = false;
    }

    private void NoteBossLocked(NPC npc)
    {
        string fullName = npc.FullName;
        if (_current is not null && !_current.Bosses.Contains(fullName))
        {
            _current.Bosses.Add(fullName);
        }
    }

    private bool ScanLiveBossesLocked(NPC[] npcs)
    {
        bool anyAlive = false;
        int limit = Math.Min(Main.maxNPCs, npcs.Length);
        for (int i = 0; i < limit; i++)
        {
            NPC npc = npcs[i];
            if (!IsBoss(npc))
            {
                continue;
            }

            anyAlive = true;
            _tracked.Add((i, npc.type));
            NoteBossLocked(npc);
        }

        return anyAlive;
    }

    private void TickDeadPlayersLocked(Player[] nativePlayers)
    {
        if (_current is null || _current.Players.Count == 0)
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> online = _server.OnlinePlayers;
        for (int i = 0; i < online.Count; i++)
        {
            IBoulderPlayer player = online[i];
            int idx = player.Index;
            if (!player.IsConnected || (uint)idx >= (uint)nativePlayers.Length)
            {
                continue;
            }

            Player nativePlayer = nativePlayers[idx];
            if (nativePlayer is { active: true, dead: true }
                && _current.Players.TryGetValue(player.Name, out PlayerFightStats? stats))
            {
                stats.DeadTicks++;
            }
        }
    }

    private void Finish(FightRecord fight, BossTrackerConfig config)
    {
        if (fight.Seconds < config.MinSecondsToReport || fight.Players.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            _history.Add(fight);
            while (_history.Count > config.KeepFights)
            {
                _history.RemoveAt(0);
            }
        }

        if (config.Broadcast)
        {
            _server.Broadcast(ReportFormatter.Header(fight, config), RgbaColor.Info);
            foreach (string line in ReportFormatter.PlayerLines(fight, config))
            {
                _server.Broadcast(line, RgbaColor.Info);
            }

            _server.Broadcast(ReportFormatter.Footer(fight, config), RgbaColor.Info);
        }

        _logger.LogInformation(
            "[InterlopersMadness] Boss fight over: {Bosses}, {Result}, {Duration}, {Players} players.",
            fight.BossNames,
            fight.Victory ? "victory" : "boss got away",
            ReportFormatter.FormatTime(fight.Seconds),
            fight.Players.Count);

        if (config.SaveToFile)
        {
            SaveAsync(fight);
        }
    }

    private void SaveAsync(FightRecord fight)
    {
        string json = JsonSerializer.Serialize(fight.Export(), _jsonOptions);
        string folder = _bossFightsDirectory;
        string sanitizedBoss = string.Concat(fight.BossNames.Where(char.IsLetterOrDigit));
        string fileName = $"{fight.StartedUtc:yyyyMMdd-HHmmss}-{(sanitizedBoss.Length == 0 ? "boss" : sanitizedBoss)}.json";
        string path = Path.Combine(folder, fileName);

        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[InterlopersMadness] Could not save the boss fight file.");
            }
        });
    }

    private void ReplyListLocked(CommandContext ctx)
    {
        if (_history.Count == 0)
        {
            ctx.ReplyInfo(_config.NoFightMessage);
            return;
        }

        for (int i = 0; i < _history.Count; i++)
        {
            FightRecord fight = _history[i];
            string result = fight.Victory ? _config.ResultVictory : _config.ResultFailed;
            ctx.ReplyInfo(
                $"#{i + 1} {fight.BossNames} - {result} - {ReportFormatter.FormatTime(fight.Seconds)} - {fight.StartedUtc.ToLocalTime():g}");
        }
    }

    private (FightRecord? Fight, int PlayerArgOffset) ResolveRequestedFightLocked(IReadOnlyList<string> args)
    {
        if (args.Count > 0 && args[0].Equals("live", StringComparison.OrdinalIgnoreCase))
        {
            if (_current is not null)
            {
                _current.EndTick = Math.Max(_now, _current.StartTick);
            }

            return (_current, 1);
        }

        if (args.Count > 0 && int.TryParse(args[0], out int index) && index >= 1 && index <= _history.Count)
        {
            return (_history[index - 1], 1);
        }

        return (_history.Count > 0 ? _history[^1] : null, 0);
    }

    private void ReplySummaryLocked(CommandContext ctx, FightRecord fight)
    {
        ctx.ReplyInfo(ReportFormatter.Header(fight, _config));
        foreach (string line in ReportFormatter.PlayerLines(fight, _config))
        {
            ctx.ReplyInfo(line);
        }

        ctx.ReplyInfo(ReportFormatter.Footer(fight, _config));
    }

    private void ReplyPlayerDetailLocked(CommandContext ctx, FightRecord fight, string playerName)
    {
        if (!fight.Players.TryGetValue(playerName, out PlayerFightStats? stats))
        {
            stats = fight.Players.Values.FirstOrDefault(p =>
                p.Name.StartsWith(playerName, StringComparison.OrdinalIgnoreCase));
        }

        if (stats is null)
        {
            ctx.ReplyError(ReportFormatter.Fill(_config.PlayerNotFoundMessage, ("player", playerName)));
            return;
        }

        foreach (string line in ReportFormatter.Detail(fight, stats, _config))
        {
            ctx.ReplyInfo(line);
        }
    }
}
