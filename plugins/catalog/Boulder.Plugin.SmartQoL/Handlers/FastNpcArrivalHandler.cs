using Boulder.Engine.Api;
using Boulder.Plugin.SmartQoL.Configuration;
using Terraria;

namespace Boulder.Plugin.SmartQoL.Handlers;

public sealed class FastNpcArrivalHandler
{
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<PluginConfig> _getConfig;

    public FastNpcArrivalHandler(IBoulderEngineAccess engine, Func<PluginConfig> getConfig)
    {
        _engine = engine;
        _getConfig = getConfig;
    }

    public void Tick(long currentTick)
    {
        PluginConfig config = _getConfig();
        if (!config.EnableFastTownNpcArrival)
        {
            return;
        }

        long intervalTicks = config.FastNpcCheckIntervalSeconds * 60L;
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

        if (!config.AllowNightTownNpcSpawn)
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
