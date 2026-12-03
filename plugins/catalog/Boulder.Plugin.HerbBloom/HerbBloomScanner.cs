using Boulder.Engine.Api;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.HerbBloom;

internal sealed class HerbBloomScanner
{
    private const int BorderMargin = 10;
    private const int MaxHerbStyle = 6;
    private const int MaxColumnsScannedPerTick = 60;

    private readonly record struct PendingHerbChange(short X, short Y, ushort ExpectedType);

    private sealed class ScanRegion(int startX, int startY, int endX, int endY, bool scanImmature)
    {
        public int NextX { get; set; } = startX;
        public int EndX { get; } = endX;
        public int StartY { get; } = startY;
        public int EndY { get; } = endY;
        public bool ScanImmature { get; } = scanImmature;
    }

    private readonly Queue<ScanRegion> _scanQueue = new();
    private readonly Queue<PendingHerbChange> _pendingChanges = new();
    private readonly HashSet<long> _knownBlooming = new();

    private int _sweepX = BorderMargin;
    private int _lastMaxTilesX = -1;
    private int _lastMaxTilesY = -1;
    private long _lastCycleStartedAt;
    private long _cycleEnqueued;
    private long _statConverted;
    private long _statSkippedStale;
    private long _statBadFrame;

    public long TotalConverted => _statConverted;
    public int PendingCount => _pendingChanges.Count;

    public void Reset()
    {
        _scanQueue.Clear();
        _pendingChanges.Clear();
        _knownBlooming.Clear();
        _sweepX = BorderMargin;
        _lastMaxTilesX = -1;
        _lastMaxTilesY = -1;
        _lastCycleStartedAt = 0;
        _cycleEnqueued = 0;
    }

    public void Tick(IBoulderEngineAccess engine, HerbBloomConfig config, ILogger logger)
    {
        if (!config.Enabled || engine.Tiles.Width <= BorderMargin * 2 || engine.Tiles.Height <= BorderMargin * 2)
        {
            return;
        }

        HandleWorldDimensionChange(engine.Tiles.Width, engine.Tiles.Height);

        if (config.BloomIgnoreConditions && _knownBlooming.Count > 0)
        {
            _knownBlooming.Clear();
        }

        MaybeScheduleScanCycle(engine, config);
        AdvanceScheduledScans(engine, config, logger);
        DrainPendingChanges(engine, config, logger);
    }

    private void HandleWorldDimensionChange(int width, int height)
    {
        if (width == _lastMaxTilesX && height == _lastMaxTilesY)
        {
            return;
        }

        _scanQueue.Clear();
        _pendingChanges.Clear();
        _knownBlooming.Clear();
        _sweepX = BorderMargin;
        _lastMaxTilesX = width;
        _lastMaxTilesY = height;
    }

    private void MaybeScheduleScanCycle(IBoulderEngineAccess engine, HerbBloomConfig config)
    {
        if (_scanQueue.Count > 0)
        {
            return;
        }

        long now = Environment.TickCount64;
        long intervalMs = (long)(config.ScanIntervalSeconds * 1000.0);
        if (_lastCycleStartedAt != 0 && now - _lastCycleStartedAt < intervalMs)
        {
            return;
        }

        _lastCycleStartedAt = now;
        _cycleEnqueued = 0;

        EnqueuePlayerRegions(engine, config);
        EnqueueWorldSweepRegion(engine, config);
    }

    private void EnqueuePlayerRegions(IBoulderEngineAccess engine, HerbBloomConfig config)
    {
        int radius = config.PlayerScanRadiusTiles;
        int playerLimit = Math.Min(Main.maxPlayers, engine.Players.Length);

        for (int i = 0; i < playerLimit; i++)
        {
            Player? player = engine.Players[i];
            if (player is not { active: true })
            {
                continue;
            }

            int cx = (int)(player.Center.X / 16f);
            int cy = (int)(player.Center.Y / 16f);
            EnqueuePlayerRegion(engine.Tiles, cx, cy, radius);
        }
    }

    private void EnqueueWorldSweepRegion(IBoulderEngineAccess engine, HerbBloomConfig config)
    {
        int maxX = engine.Tiles.Width - BorderMargin;
        int maxY = engine.Tiles.Height - BorderMargin;
        int x0 = Math.Clamp(_sweepX, BorderMargin, maxX);
        int x1 = Math.Min(maxX, x0 + config.WorldSweepColumnsPerCycle);

        if (x1 > x0)
        {
            _scanQueue.Enqueue(new ScanRegion(x0, BorderMargin, x1, maxY, scanImmature: false));
        }

        _sweepX = x1 >= maxX ? BorderMargin : x1;
    }

    private void EnqueuePlayerRegion(IGuardedTileAccess tiles, int centerX, int centerY, int radius)
    {
        int maxX = tiles.Width - BorderMargin;
        int maxY = tiles.Height - BorderMargin;
        int clampedX0 = Math.Max(BorderMargin, centerX - radius);
        int clampedY0 = Math.Max(BorderMargin, centerY - radius);
        int clampedX1 = Math.Min(maxX, centerX + radius);
        int clampedY1 = Math.Min(maxY, centerY + radius);

        if (clampedX1 > clampedX0 && clampedY1 > clampedY0)
        {
            _scanQueue.Enqueue(new ScanRegion(clampedX0, clampedY0, clampedX1, clampedY1, scanImmature: true));
        }
    }

    private void AdvanceScheduledScans(IBoulderEngineAccess engine, HerbBloomConfig config, ILogger logger)
    {
        if (_scanQueue.Count == 0)
        {
            return;
        }

        bool trackKnownBlooming = !config.BloomIgnoreConditions && config.PreventUnbloom;
        int columnBudget = MaxColumnsScannedPerTick;

        while (columnBudget > 0 && _scanQueue.Count > 0)
        {
            ScanRegion region = _scanQueue.Peek();
            int endX = Math.Min(region.EndX, region.NextX + columnBudget);
            int scannedCols = endX - region.NextX;

            for (int x = region.NextX; x < endX; x++)
            {
                ScanColumn(engine.Tiles, region, x, trackKnownBlooming);
            }

            region.NextX = endX;
            columnBudget -= scannedCols;

            if (region.NextX >= region.EndX)
            {
                _scanQueue.Dequeue();
            }
        }

        if (_scanQueue.Count == 0 && config.VerboseLog)
        {
            logger.LogInformation(
                "[HerbBloom] Scan cycle enqueued {Enqueued} herb(s); queue={Queue}, totalConverted={Converted}, skippedStale={Stale}, badFrame={BadFrame}.",
                _cycleEnqueued,
                _pendingChanges.Count,
                _statConverted,
                _statSkippedStale,
                _statBadFrame);
        }
    }

    private void ScanColumn(IGuardedTileAccess tiles, ScanRegion region, int x, bool trackKnownBlooming)
    {
        for (int y = region.StartY; y < region.EndY; y++)
        {
            ITile? tile = tiles.GetTile(x, y);
            if (tile is null || !tile.active())
            {
                continue;
            }

            ushort type = tile.type;
            if (type == TileID.BloomingHerbs)
            {
                if (trackKnownBlooming)
                {
                    _knownBlooming.Add(PackCoord(x, y));
                }

                continue;
            }

            if (type == TileID.MatureHerbs || (region.ScanImmature && type == TileID.ImmatureHerbs))
            {
                _pendingChanges.Enqueue(new PendingHerbChange((short)x, (short)y, type));
                _cycleEnqueued++;
            }
        }
    }

    private void DrainPendingChanges(IBoulderEngineAccess engine, HerbBloomConfig config, ILogger logger)
    {
        if (_pendingChanges.Count == 0)
        {
            return;
        }

        int budget = config.MaxTileSquaresPerTick;
        long convertedThisTick = 0;

        while (budget-- > 0 && _pendingChanges.Count > 0)
        {
            PendingHerbChange change = _pendingChanges.Dequeue();
            if (TryApplyHerbChange(engine, config, change))
            {
                convertedThisTick++;
            }
        }

        if (convertedThisTick > 0)
        {
            _statConverted += convertedThisTick;
            if (config.VerboseLog)
            {
                logger.LogInformation("[HerbBloom] Converted {Count} herb(s) this tick.", convertedThisTick);
            }
        }
    }

    private bool TryApplyHerbChange(IBoulderEngineAccess engine, HerbBloomConfig config, PendingHerbChange change)
    {
        ITile? tile = engine.Tiles.GetTile(change.X, change.Y);
        if (tile is null || !tile.active())
        {
            return false;
        }

        ushort type = tile.type;
        if (type != change.ExpectedType)
        {
            _statSkippedStale++;
            return false;
        }

        if (type is not (TileID.ImmatureHerbs or TileID.MatureHerbs) ||
            Main.tileAlch is null || type >= Main.tileAlch.Length || !Main.tileAlch[type])
        {
            return false;
        }

        int style = tile.frameX / 18;
        if (style < 0 || style > MaxHerbStyle || tile.frameX % 18 != 0)
        {
            _statBadFrame++;
            return false;
        }

        ushort target = ResolveTargetTileType(config, change.X, change.Y, type);
        if (target == type)
        {
            return false;
        }

        tile.type = target;
        tile.frameX = (short)(18 * style);
        tile.frameY = 0;

        engine.SendTileSquare(-1, change.X, change.Y, 1, 1, TileChangeType.None);
        return true;
    }

    private ushort ResolveTargetTileType(HerbBloomConfig config, int x, int y, ushort currentType)
    {
        if (currentType == TileID.ImmatureHerbs)
        {
            if (config.BloomImmatureHerbs)
            {
                return TileID.BloomingHerbs;
            }

            double chance = config.EffectiveGrowthChancePerScan();
            return chance > 0.0 && Random.Shared.NextDouble() < chance
                ? TileID.MatureHerbs
                : currentType;
        }

        if (config.BloomIgnoreConditions)
        {
            return TileID.BloomingHerbs;
        }

        if (config.PreventUnbloom && _knownBlooming.Contains(PackCoord(x, y)))
        {
            return TileID.BloomingHerbs;
        }

        return currentType;
    }

    private static long PackCoord(int x, int y) => ((long)x << 32) | (uint)y;
}
