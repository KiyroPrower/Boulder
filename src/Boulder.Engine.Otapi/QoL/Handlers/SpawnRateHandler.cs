using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Sdk;
using Boulder.Sdk.Models;
using Terraria;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class SpawnRateHandler
{
    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly int _vanillaDefaultSpawnRate;
    private readonly int _vanillaDefaultMaxSpawns;
    private SpawnRateMode _currentMode;
    private bool _pausedForBoss;

    public SpawnRateHandler(
        QoLHostContext context,
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
        _vanillaDefaultSpawnRate = NPC.defaultSpawnRate > 0 ? NPC.defaultSpawnRate : 600;
        _vanillaDefaultMaxSpawns = NPC.defaultMaxSpawns > 0 ? NPC.defaultMaxSpawns : 5;
        _currentMode = getConfig().NpcsAndSpawns.DefaultSpawnRateMode;
    }

    public SpawnRateMode CurrentMode => _currentMode;
    public bool PausedForBoss => _pausedForBoss;

    public void SetMode(SpawnRateMode mode, ICommandSender? caller = null)
    {
        _currentMode = mode;
        ApplyCurrentValues();

        if (caller is not null)
        {
            string desc = mode switch
            {
                SpawnRateMode.Peace => "Peace (0.25x spawns — calm building)",
                SpawnRateMode.Battle => "Battle (3x faster spawns, 12 max)",
                SpawnRateMode.Zerg => "Zerg (7.5x faster spawns, 22 max)",
                _ => "Normal (vanilla spawn rates)"
            };
            _context.Server.Broadcast(
                $"[SmartQoL] {caller.Name} set world spawn rate to: {desc}.",
                new RgbaColor(255, 200, 110));
        }
    }

    public void Tick(long currentTick)
    {
        QoLSettings config = _getConfig();
        if (!config.NpcsAndSpawns.EnableSpawnRateControl || currentTick % 60 != 0)
        {
            return;
        }

        bool bossActive = config.NpcsAndSpawns.PauseBoostedSpawnsDuringBoss &&
                          _currentMode is SpawnRateMode.Battle or SpawnRateMode.Zerg &&
                          SmartQoLHelpers.IsAnyBossActive(_engine.Npcs);

        if (bossActive != _pausedForBoss)
        {
            _pausedForBoss = bossActive;
            ApplyCurrentValues();
        }
        else if (_currentMode != SpawnRateMode.Normal && !_pausedForBoss)
        {
            ApplyCurrentValues();
        }
    }

    public void RestoreVanillaDefaults()
    {
        NPC.defaultSpawnRate = _vanillaDefaultSpawnRate;
        NPC.defaultMaxSpawns = _vanillaDefaultMaxSpawns;
        _pausedForBoss = false;
    }

    private void ApplyCurrentValues()
    {
        if (!_getConfig().NpcsAndSpawns.EnableSpawnRateControl || _pausedForBoss)
        {
            NPC.defaultSpawnRate = _vanillaDefaultSpawnRate;
            NPC.defaultMaxSpawns = _vanillaDefaultMaxSpawns;
            return;
        }

        (NPC.defaultSpawnRate, NPC.defaultMaxSpawns) = _currentMode switch
        {
            SpawnRateMode.Peace => (2400, 2),
            SpawnRateMode.Battle => (200, 12),
            SpawnRateMode.Zerg => (80, 22),
            _ => (_vanillaDefaultSpawnRate, _vanillaDefaultMaxSpawns)
        };
    }
}
