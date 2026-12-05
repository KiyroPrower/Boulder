using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Terraria;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class FastNpcArrivalHandler
{
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;

    public FastNpcArrivalHandler(IBoulderEngineAccess engine, Func<QoLSettings> getConfig)
    {
        _engine = engine;
        _getConfig = getConfig;
    }

    public void Tick(long currentTick)
    {
        QoLSettings config = _getConfig();
        if (!config.NpcsAndSpawns.EnableFastTownNpcArrival)
        {
            return;
        }

        long intervalTicks = config.NpcsAndSpawns.FastNpcCheckIntervalSeconds * 60L;
        if (intervalTicks <= 0 || currentTick % intervalTicks != 0)
        {
            return;
        }

        // Skip during active invasions or boss fights
        if (Main.invasionSize > 0 || Main.eclipse || Main.bloodMoon || SmartQoLHelpers.IsAnyBossActive(_engine.Npcs))
        {
            return;
        }

        if (Main.dayTime)
        {
            Main.UpdateTime_SpawnTownNPCs();
            return;
        }

        if (!config.NpcsAndSpawns.AllowNightTownNpcSpawn)
        {
            return;
        }

        bool originalDayTime = Main.dayTime;
        Main.dayTime = true;
        try
        {
            Main.UpdateTime_SpawnTownNPCs();
        }
        finally
        {
            Main.dayTime = originalDayTime;
        }
    }
}
