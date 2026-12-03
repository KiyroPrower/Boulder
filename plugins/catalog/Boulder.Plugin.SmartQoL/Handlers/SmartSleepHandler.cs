using Boulder.Engine.Api;
using Boulder.Plugin.SmartQoL.Configuration;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Models;
using Terraria;

namespace Boulder.Plugin.SmartQoL.Handlers;

public sealed class SmartSleepHandler
{
    private readonly IPluginContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<PluginConfig> _getConfig;
    private bool _isAccelerating;
    private bool _bossActiveCached;
    private int _sleepingCount;
    private int _onlineCount;
    private int _requiredCount;

    public SmartSleepHandler(
        IPluginContext context,
        IBoulderEngineAccess engine,
        Func<PluginConfig> getConfig)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
    }

    public bool IsAccelerating => _isAccelerating;
    public int SleepingCount => _sleepingCount;
    public int OnlineCount => _onlineCount;
    public int RequiredCount => _requiredCount;

    public void Tick(long currentTick)
    {
        PluginConfig config = _getConfig();
        if (!config.EnableSmartSleep)
        {
            _isAccelerating = false;
            return;
        }

        if (currentTick % 30 == 0)
        {
            _bossActiveCached = config.PauseSleepDuringBossFight && SmartQoLHelpers.IsAnyBossActive(_engine.Npcs);
        }

        if (currentTick % 10 == 0)
        {
            UpdateSleepingCounts(config);
        }

        UpdateAccelerationState(config);
        if (_isAccelerating)
        {
            AdvanceAcceleratedTime(config, currentTick);
        }
    }

    private bool ShouldAccelerateTime() =>
        // Let vanilla handle full-server sleep (all players sleeping already runs at 5x natively)
        !_bossActiveCached &&
        !Main.fastForwardTimeToDawn &&
        !Main.fastForwardTimeToDusk &&
        _onlineCount > 0 &&
        _sleepingCount >= _requiredCount &&
        _sleepingCount < _onlineCount;

    private void UpdateAccelerationState(PluginConfig config)
    {
        bool shouldAccelerate = ShouldAccelerateTime();
        if (shouldAccelerate == _isAccelerating)
        {
            return;
        }

        _isAccelerating = shouldAccelerate;
        if (!_isAccelerating)
        {
            return;
        }

        string targetPeriod = Main.dayTime ? "dusk" : "dawn";
        _context.Server.Broadcast(
            $"[SmartQoL] Smart Sleep active ({_sleepingCount}/{_onlineCount} sleeping) — accelerating time ({config.SleepSpeedMultiplier}x) toward {targetPeriod}...",
            new RgbaColor(145, 200, 255));
    }

    private void AdvanceAcceleratedTime(PluginConfig config, long currentTick)
    {
        double maxTime = (Main.dayTime ? Main.dayLength : Main.nightLength) - 10.0;
        double extraStep = config.SleepSpeedMultiplier - 1;
        if (Main.time + extraStep < maxTime)
        {
            Main.time += extraStep;
        }

        if (currentTick % 30 == 0)
        {
            _engine.SendNetMessage(
                (int)PacketId.TimeSet,
                -1,
                -1,
                null,
                Main.dayTime ? 1 : 0,
                (int)Main.time,
                Main.sunModY,
                Main.moonModY);
        }
    }

    private void UpdateSleepingCounts(PluginConfig config)
    {
        int online = 0;
        int sleeping = 0;
        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;

        for (int i = 0; i < players.Count; i++)
        {
            if (!SmartQoLHelpers.TryGetNativePlayer(players[i], _engine, out Player tPlayer))
            {
                continue;
            }

            online++;
            if (tPlayer.sleeping.isSleeping)
            {
                sleeping++;
            }
        }

        _onlineCount = online;
        _sleepingCount = sleeping;
        _requiredCount = online == 0 ? 1 : Math.Max(1, (int)Math.Ceiling(online * config.SleepRequiredPercentage));
    }
}
