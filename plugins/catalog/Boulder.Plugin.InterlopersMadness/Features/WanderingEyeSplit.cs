using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk.Events;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.InterlopersMadness;

public static class PhaseRules
{
    public static bool ShouldRelease(int life, int lifeMax, int percent) =>
        life > 0 && lifeMax > 0 && (long)life * 100L <= (long)lifeMax * percent;
}

internal sealed class WanderingEyeSplit : IFeature
{
    private const long NeverScanned = long.MinValue / 2;
    private const int ScanTicks = 5;

    private readonly IBoulderEngineAccess? _engine;
    private readonly bool[] _released = new bool[Main.maxNPCs + 1];
    private readonly bool[] _noDrops = new bool[Main.maxNPCs + 1];
    private WanderingEyeSplitConfig _config = new();
    private IEntitySource? _spawnSource;
    private long _lastScan = NeverScanned;

    public string Name => "WanderingEyeSplit";
    public bool Enabled => _config.Enabled;

    public WanderingEyeSplit(IBoulderEngineAccess? engine)
    {
        _engine = engine;
    }

    public void Reload(MadnessConfig config) => _config = config.WanderingEyeSplit;

    public void Clear()
    {
        Array.Clear(_released);
        Array.Clear(_noDrops);
        _lastScan = NeverScanned;
        _spawnSource = null;
    }

    public void Update(long tick)
    {
        IBoulderEngineAccess? engine = _engine;
        if (engine is null || !Enabled || tick - _lastScan < ScanTicks)
        {
            return;
        }

        _lastScan = tick;
        NPC[] npcs = engine.Npcs;
        int limit = Math.Min(Main.maxNPCs, npcs.Length);
        for (int i = 0; i < limit; i++)
        {
            NPC npc = npcs[i];
            if (_noDrops[i] && (npc is null || !npc.active || npc.type != _config.EyeNpcId))
            {
                _noDrops[i] = false;
            }

            if (npc is null || !npc.active || npc.type != _config.NpcId)
            {
                _released[i] = false;
                continue;
            }

            if (!_released[i] && PhaseRules.ShouldRelease(npc.life, npc.lifeMax, _config.LifePercent))
            {
                _released[i] = true;
                Release(engine, npc);
            }
        }
    }

    public void OnNpcSpawn(NpcSpawnEvent evt)
    {
        if ((uint)evt.NpcIndex < (uint)_noDrops.Length)
        {
            _noDrops[evt.NpcIndex] = false;
            _released[evt.NpcIndex] = false;
        }
    }

    public void OnNpcLoot(NpcLootEvent evt)
    {
        int index = evt.NpcIndex;
        if ((uint)index < (uint)_noDrops.Length && _noDrops[index] && evt.NpcType == _config.EyeNpcId)
        {
            evt.Cancel();
        }
    }

    internal void Release(IBoulderEngineAccess engine, NPC wanderingEye)
    {
        IEntitySource source = _spawnSource ??= NPC.GetSpawnSourceForNaturalSpawn();
        int count = Random.Shared.Next(_config.MinEyes, _config.MaxEyes + 1);
        double baseAngle = Random.Shared.NextDouble() * Math.PI * 2.0;
        NPC[] npcs = engine.Npcs;

        for (int i = 0; i < count; i++)
        {
            int idx = NPC.NewNPC(
                source,
                (int)wanderingEye.Center.X,
                (int)wanderingEye.Center.Y,
                _config.EyeNpcId);
            if ((uint)idx >= (uint)Main.maxNPCs || (uint)idx >= (uint)npcs.Length)
            {
                continue;
            }

            NPC spawned = npcs[idx];
            double angle = baseAngle + i * (Math.PI * 2.0 / count);
            spawned.value = 0f;
            spawned.target = wanderingEye.target;
            spawned.velocity = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * _config.SpreadSpeed;
            spawned.netUpdate = true;
            _noDrops[idx] = true;
            engine.SendNetMessage((int)PacketId.NpcUpdate, -1, -1, null, idx);
        }
    }
}
