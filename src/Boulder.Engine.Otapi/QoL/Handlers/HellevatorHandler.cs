using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Sdk;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class HellevatorHandler
{
    private const int RowsPerTick = 50;
    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly List<HellevatorJob> _activeJobs = new();

    private sealed class HellevatorJob
    {
        public int PlayerIndex { get; init; }
        public int LeftX { get; init; }
        public int RightX { get; init; }
        public int CenterX { get; init; }
        public int StartY { get; init; }
        public int EndY { get; init; }
        public int CurrentY { get; set; }
        public bool PlaceRope { get; init; }
        public bool PlaceTorches { get; init; }
        public int ClearedTiles { get; set; }
        public int SkippedProtectedTiles { get; set; }
    }

    public HellevatorHandler(
        QoLHostContext context,
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
    }

    public void StartHellevator(ICommandSender sender, IBoulderPlayer? player, int? requestedWidth)
    {
        QoLSettings config = _getConfig();
        if (!config.Tools.EnableHellevatorBuilder)
        {
            sender.SendInfo("[SmartQoL] Instant Hellevator Builder is disabled on this server.");
            return;
        }

        if (player is null || !SmartQoLHelpers.TryGetNativePlayer(player, _engine, out Player tPlayer) || _engine.Tiles.Width <= 0)
        {
            sender.SendError("This subcommand can only be used in-game.");
            return;
        }

        for (int i = 0; i < _activeJobs.Count; i++)
        {
            if (_activeJobs[i].PlayerIndex == player.Index)
            {
                player.SendError("[SmartQoL] You already have a hellevator construction in progress.");
                return;
            }
        }

        int width = Math.Clamp(requestedWidth ?? config.Tools.HellevatorDefaultWidth, 2, 5);
        int centerX = (int)(tPlayer.Center.X / 16f);
        int leftX = centerX - (width / 2);
        int rightX = leftX + width - 1;

        int playerBottomTileY = (int)(tPlayer.Bottom.Y / 16f);
        int startY = Math.Clamp(playerBottomTileY + 1, 10, _engine.Tiles.Height - 80);
        int endY = Math.Clamp(Main.UnderworldLayer + 6, startY + 5, _engine.Tiles.Height - 50);

        if (leftX < 6 || rightX > _engine.Tiles.Width - 7)
        {
            player.SendError("[SmartQoL] Too close to the world edge to dig a hellevator here.");
            return;
        }

        if (startY >= endY)
        {
            player.SendInfo("[SmartQoL] You are already in the Underworld!");
            return;
        }

        _activeJobs.Add(new HellevatorJob
        {
            PlayerIndex = player.Index,
            LeftX = leftX,
            RightX = rightX,
            CenterX = centerX,
            StartY = startY,
            EndY = endY,
            CurrentY = startY,
            PlaceRope = config.Tools.HellevatorPlaceRope,
            PlaceTorches = config.Tools.HellevatorPlaceTorches
        });

        player.SendSuccess(
            $"[SmartQoL] Digging {width}-wide hellevator from Y={startY} to Y={endY} (X={leftX}..{rightX})...");
    }

    public void Tick()
    {
        if (_activeJobs.Count == 0 || _engine.Tiles.Width <= 0)
        {
            return;
        }

        for (int j = _activeJobs.Count - 1; j >= 0; j--)
        {
            HellevatorJob job = _activeJobs[j];
            IBoulderPlayer? owner = _context.Server.GetPlayer(job.PlayerIndex);
            if (owner is not { IsConnected: true })
            {
                _activeJobs.RemoveAt(j);
                continue;
            }

            if (ProcessJobSlice(job, owner))
            {
                _activeJobs.RemoveAt(j);
            }
        }
    }

    public void Clear() => _activeJobs.Clear();

    private bool ProcessJobSlice(HellevatorJob job, IBoulderPlayer owner)
    {
        int sliceStartY = job.CurrentY;
        int sliceEndY = Math.Min(job.EndY, sliceStartY + RowsPerTick - 1);

        for (int y = sliceStartY; y <= sliceEndY; y++)
        {
            DigRow(job, owner, y);
        }

        FrameAndSyncSlice(job, sliceStartY, sliceEndY);

        job.CurrentY = sliceEndY + 1;
        if (job.CurrentY <= job.EndY)
        {
            return false;
        }

        string skippedNote = job.SkippedProtectedTiles > 0
            ? $" (safely skipped {job.SkippedProtectedTiles} protected/chest/temple tiles)"
            : string.Empty;
        owner.SendSuccess($"[SmartQoL] Hellevator complete! Cleared {job.ClearedTiles} tiles{skippedNote}.");
        return true;
    }

    private void DigRow(HellevatorJob job, IBoulderPlayer owner, int y)
    {
        // Seal liquid pockets on immediate left/right borders with Obsidian Brick so water/lava doesn't flood in
        SealBorderLiquidIfPermitted(owner, job.LeftX - 1, y);
        SealBorderLiquidIfPermitted(owner, job.RightX + 1, y);

        for (int x = job.LeftX; x <= job.RightX; x++)
        {
            ClearShaftCell(job, owner, x, y);
        }

        if (job.PlaceRope)
        {
            TryPlaceRope(owner, job.CenterX, y);
        }

        if (job.PlaceTorches && (y - job.StartY) % 15 == 2)
        {
            int torchX = job.LeftX == job.CenterX ? job.RightX : job.LeftX;
            TryPlaceTorch(owner, torchX, y);
        }
    }

    private void ClearShaftCell(HellevatorJob job, IBoulderPlayer owner, int x, int y)
    {
        if (!_context.Regions.CanBuild(owner, x, y, out _))
        {
            job.SkippedProtectedTiles++;
            return;
        }

        ITile? tile = _engine.Tiles.GetTile(x, y);
        if (tile is null)
        {
            return;
        }

        if ((tile.active() && IsProtectedStructureTile(tile.type)) || SupportsProtectedTileAbove(x, y))
        {
            job.SkippedProtectedTiles++;
            return;
        }

        if (tile.active())
        {
            tile.ClearTile();
            job.ClearedTiles++;
        }

        if (tile.liquid > 0)
        {
            tile.liquid = 0;
            tile.liquidType(0);
        }
    }

    private void TryPlaceRope(IBoulderPlayer owner, int x, int y)
    {
        if (!_context.Regions.CanBuild(owner, x, y, out _))
        {
            return;
        }

        ITile? ropeTile = _engine.Tiles.GetTile(x, y);
        if (ropeTile is not null && !ropeTile.active())
        {
            WorldGen.PlaceTile(x, y, TileID.Rope, mute: true, forced: false);
        }
    }

    private void TryPlaceTorch(IBoulderPlayer owner, int x, int y)
    {
        if (!_context.Regions.CanBuild(owner, x, y, out _))
        {
            return;
        }

        ITile? torchTile = _engine.Tiles.GetTile(x, y);
        if (torchTile is null || torchTile.active())
        {
            return;
        }

        if (torchTile.wall == 0)
        {
            torchTile.wall = WallID.Stone;
        }

        WorldGen.PlaceTile(x, y, TileID.Torches, mute: true, forced: false);
    }

    private void FrameAndSyncSlice(HellevatorJob job, int sliceStartY, int sliceEndY)
    {
        for (int y = sliceStartY; y <= sliceEndY; y++)
        {
            WorldGen.SquareTileFrame(job.LeftX - 1, y, resetFrame: false);
            WorldGen.SquareTileFrame(job.RightX + 1, y, resetFrame: false);
        }

        int syncX = Math.Max(1, job.LeftX - 1);
        int syncY = Math.Max(1, sliceStartY);
        int syncW = (job.RightX - job.LeftX) + 3;
        int syncH = (sliceEndY - sliceStartY) + 2;
        SmartQoLHelpers.SyncTileArea(_context, _engine, syncX, syncY, syncW, syncH);
    }

    private void SealBorderLiquidIfPermitted(IBoulderPlayer owner, int x, int y)
    {
        if (x <= 1 || x >= _engine.Tiles.Width - 2 || !_context.Regions.CanBuild(owner, x, y, out _))
        {
            return;
        }

        ITile? border = _engine.Tiles.GetTile(x, y);
        if (border is null || border.active() || border.liquid == 0)
        {
            return;
        }

        border.liquid = 0;
        border.liquidType(0);
        border.active(true);
        border.type = TileID.ObsidianBrick;
        border.slope(0);
        border.halfBrick(false);
    }

    private bool SupportsProtectedTileAbove(int x, int y)
    {
        if (y <= 1)
        {
            return false;
        }

        ITile? above = _engine.Tiles.GetTile(x, y - 1);
        return above is not null && above.active() && IsProtectedStructureTile(above.type);
    }

    private static bool IsProtectedStructureTile(ushort tileType)
    {
        if (tileType < Main.tileContainer.Length && Main.tileContainer[tileType])
        {
            return true;
        }

        return tileType is TileID.Containers
            or TileID.Containers2
            or TileID.DemonAltar
            or TileID.LihzahrdBrick
            or TileID.LihzahrdAltar;
    }
}
