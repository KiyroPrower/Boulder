using System.Text;
using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Terraria;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class BossRecapHandler
{
    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Dictionary<int, BossFightTracker> _activeFights = new();

    public BossRecapHandler(
        QoLHostContext context,
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
    }

    public void OnNpcHurt(NpcHurtEvent evt)
    {
        QoLSettings config = _getConfig();
        if (!config.Combat.EnableBossRecap || evt.Attacker is null)
        {
            return;
        }

        NPC[] npcs = _engine.Npcs;
        int npcIndex = evt.NpcIndex;
        if (npcs is null || npcIndex < 0 || npcIndex >= npcs.Length || npcIndex >= Main.maxNPCs)
        {
            return;
        }

        NPC? npc = npcs[npcIndex];
        if (npc is not { active: true, boss: true })
        {
            return;
        }

        if (!_activeFights.TryGetValue(npcIndex, out BossFightTracker? tracker) || tracker.NpcType != npc.type)
        {
            tracker = new BossFightTracker(npc.type, npc.FullName);
            _activeFights[npcIndex] = tracker;
        }

        int effectiveDamage = evt.Damage > 0 ? evt.Damage : 1;
        tracker.RecordDamage(evt.Attacker.Name, effectiveDamage);
    }

    public void OnNpcDeath(NpcDeathEvent evt)
    {
        QoLSettings config = _getConfig();
        if (!_activeFights.Remove(evt.NpcIndex, out BossFightTracker? tracker))
        {
            return;
        }

        if (!config.Combat.EnableBossRecap || tracker.DamageByPlayer.Count == 0)
        {
            return;
        }

        double seconds = Math.Max(1.0, (DateTime.UtcNow - tracker.StartedAtUtc).TotalSeconds);
        long totalDamage = 0;
        foreach (long dmg in tracker.DamageByPlayer.Values)
        {
            totalDamage += dmg;
        }

        if (totalDamage <= 0)
        {
            return;
        }

        string summary = FormatRecapMessage(tracker, seconds, totalDamage, config.Combat.BossRecapTopPlayers);
        _context.Server.Broadcast(summary, new RgbaColor(255, 215, 90));
    }

    public void CleanupStaleFights()
    {
        if (_activeFights.Count == 0)
        {
            return;
        }

        NPC[] npcs = _engine.Npcs;
        List<int>? stale = null;
        foreach (var kv in _activeFights)
        {
            int idx = kv.Key;
            bool valid = npcs is not null && idx >= 0 && idx < npcs.Length && idx < Main.maxNPCs &&
                         npcs[idx] is { active: true } npc && npc.type == kv.Value.NpcType;
            if (!valid)
            {
                stale ??= new List<int>();
                stale.Add(idx);
            }
        }

        if (stale is not null)
        {
            foreach (int idx in stale)
            {
                _activeFights.Remove(idx);
            }
        }
    }

    public void Clear() => _activeFights.Clear();

    private static string FormatRecapMessage(BossFightTracker tracker, double seconds, long totalDamage, int topCount)
    {
        var top = tracker.DamageByPlayer
            .OrderByDescending(kv => kv.Value)
            .Take(topCount)
            .ToList();

        string durationText = seconds >= 60.0
            ? $"{(int)(seconds / 60)}m {(int)(seconds % 60)}s"
            : $"{seconds:F1}s";

        var sb = new StringBuilder(160);
        sb.Append($"[SmartQoL] {tracker.BossName} defeated in {durationText} | Top Damage: ");
        for (int i = 0; i < top.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(" | ");
            }

            double pct = (top[i].Value * 100.0) / totalDamage;
            double dps = top[i].Value / seconds;
            sb.Append($"#{i + 1} {top[i].Key}: {top[i].Value:N0} ({pct:F1}%, {dps:F0} DPS)");
        }

        return sb.ToString();
    }
}
