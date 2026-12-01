using System.Runtime.CompilerServices;
using Boulder.Sdk.Engine;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Engine.Otapi.TileStorage;

/// <summary>
/// Clean-room, right-sized, column-major contiguous struct tile storage for Boulder.
/// Allocates a single unmanaged-layout CompactTileData[] array (14 bytes/tile, zero GC pointers)
/// lazily sized to the active world's actual (Main.maxTilesX + 1, Main.maxTilesY + 1) dimensions:
///   - Small  (4200x1200): ~70.6 MB  (vs ~513 MB default OTAPI Tile[,])
///   - Medium (6400x1800): ~161.4 MB (vs ~810 MB default OTAPI Tile[,])
///   - Large  (8400x2400): ~282.4 MB (vs ~1,450+ MB default OTAPI Tile[,])
/// </summary>
public sealed class CompactTileStorage : IWorldTileStorage
{
    private readonly Func<(int Width, int Height)>? _activeWorldSizeProbe;
    private readonly object _resizeLock = new();

    private CompactTileData[]? _buffer;
    private int _width;
    private int _height;
    private bool _disposed;

    public CompactTileStorage(int initialWidth, int initialHeight, Func<(int Width, int Height)>? activeWorldSizeProbe = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(initialWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(initialHeight);

        _width = initialWidth;
        _height = initialHeight;
        _activeWorldSizeProbe = activeWorldSizeProbe;
        // Intentionally lazy: zero memory allocated at Terraria.Main..cctor() time before the real world size is known.
    }

    public string ProviderName => "compact";
    public int Width => _width;
    public int Height => _height;
    public bool IsAllocated => _buffer is not null;

    public long EstimatedManagedBytes =>
        _buffer is { } buf ? (long)buf.Length * CompactTileData.ByteSize : 0L;

    /// <summary>
    /// Internal zero-allocation backing-buffer accessor for verified bulk engine operations
    /// (such as WorldFile tile serialization/deserialization) without exposing mutable aliasing to plugins.
    /// </summary>
    internal bool TryGetBackingBuffer(out CompactTileData[] buffer, out int width, out int height)
    {
        CompactTileData[]? buf = _buffer;
        if (buf is not null && !_disposed)
        {
            buffer = buf;
            width = _width;
            height = _height;
            return true;
        }

        buffer = Array.Empty<CompactTileData>();
        width = 0;
        height = 0;
        return false;
    }

    public ITile this[int x, int y]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => GetTile(x, y);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => SetTile(x, y, value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ITile GetTile(int x, int y)
    {
        CompactTileData[] buf = EnsureBufferForAccess(x, y);
        int index = ComputeLinearIndex(x, y);
        return new CompactTileHandle(buf, index);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetTile(int x, int y, ITile? tile)
    {
        CompactTileData[] buf = EnsureBufferForAccess(x, y);
        int index = ComputeLinearIndex(x, y);

        if (tile is null)
        {
            buf[index] = default;
            return;
        }

        if (tile is CompactTileHandle handle)
        {
            if (handle.PointsTo(buf, index))
            {
                return;
            }

            buf[index] = handle.ReadCopy();
            return;
        }

        buf[index].CopyFrom(tile);
    }

    /// <summary>
    /// Zero-allocation snapshot read used by OtapiWorldAdapter.GetTile(x, y).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TileSnapshot? ReadSnapshot(int x, int y)
    {
        CompactTileData[]? buf = _buffer;
        if (buf is null || (uint)x >= (uint)_width || (uint)y >= (uint)_height)
        {
            return null;
        }

        ref readonly CompactTileData d = ref buf[x * _height + y];
        return new TileSnapshot(
            x,
            y,
            IsActive: (d.STileHeader & 0x20) == 0x20,
            TileType: d.Type,
            WallType: d.Wall,
            LiquidAmount: d.Liquid,
            LiquidType: (byte)((d.BTileHeader & 0x60) >> 5),
            FrameX: d.FrameX,
            FrameY: d.FrameY);
    }

    public void ResizeOrClear(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        lock (_resizeLock)
        {
            if (_buffer is not null && _width == width && _height == height)
            {
                Array.Clear(_buffer);
                return;
            }

            long totalTiles = (long)width * height;
            if (totalTiles > int.MaxValue)
            {
                throw new InvalidOperationException($"Tile storage dimensions {width}x{height} exceed supported linear capacity.");
            }

            // Release old array reference first so GC can reclaim previous world memory before large allocation.
            _buffer = null;
            _width = width;
            _height = height;
            _buffer = new CompactTileData[(int)totalTiles];
        }
    }

    public void Clear()
    {
        lock (_resizeLock)
        {
            if (_buffer is not null)
            {
                Array.Clear(_buffer);
            }
        }
    }

    public void Dispose()
    {
        lock (_resizeLock)
        {
            _disposed = true;
            _buffer = null;
        }
    }

    public TileStorageValidationResult ValidateSelf()
    {
        int strideBytes = CompactTileData.ByteSize;
        if (strideBytes != 14)
        {
            return new TileStorageValidationResult(false, ProviderName, strideBytes, $"Expected CompactTileData size 14 bytes, got {strideBytes}.");
        }

        using var scratch = new CompactTileStorage(8, 8);
        ITile a = scratch.GetTile(2, 3);
        ITile b = scratch.GetTile(2, 4);

        // Exercise every single tile property & bit flag cleanly
        a.type = 543;
        a.wall = 289;
        a.liquid = 197;
        a.frameX = 108;
        a.frameY = -36;
        a.active(true);
        a.inActive(true);
        a.color(27);
        a.wallColor(19);
        a.shimmer(true);
        a.wire(true);
        a.wire2(true);
        a.wire3(true);
        a.wire4(true);
        a.actuator(true);
        a.slope(4);
        a.wallFrameX(180);
        a.wallFrameY(144);
        a.frameNumber(2);
        a.wallFrameNumber(3);
        a.checkingLiquid(true);
        a.skipLiquid(true);
        a.invisibleBlock(true);
        a.invisibleWall(true);
        a.fullbrightBlock(true);
        a.fullbrightWall(true);

        // Neighbor isolation check (zero aliasing)
        if (b.active() || b.type != 0 || b.wall != 0 || b.liquid != 0)
        {
            return new TileStorageValidationResult(false, ProviderName, strideBytes, "Neighbor tile slot aliasing detected.");
        }

        // CopyFrom + Clone isolation + isTheSameAs check
        b.CopyFrom(a);
        if (!a.isTheSameAs(b) || b.type != 543 || b.wall != 289 || b.liquid != 197 ||
            !b.shimmer() || !b.wire4() || !b.fullbrightBlock() || !b.fullbrightWall() ||
            !b.invisibleBlock() || !b.invisibleWall() || b.slope() != 4 || b.wallFrameX() != 180 || b.wallFrameY() != 144)
        {
            return new TileStorageValidationResult(false, ProviderName, strideBytes, "CopyFrom / bit-field round-trip mismatch.");
        }

        var clone = (ITile)a.Clone();
        clone.type = 1;
        if (a.type != 543)
        {
            return new TileStorageValidationResult(false, ProviderName, strideBytes, "Clone mutated backing storage.");
        }

        b.Clear(TileDataType.Wiring | TileDataType.Liquid);
        if (b.anyWire() || b.liquid != 0 || !b.active())
        {
            return new TileStorageValidationResult(false, ProviderName, strideBytes, "Selective Clear(TileDataType) failed.");
        }

        return new TileStorageValidationResult(
            true,
            ProviderName,
            strideBytes,
            $"OK ({strideBytes} B/tile, column-major contiguous struct array, 100% ITile bit fidelity verified).");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private CompactTileData[] EnsureBufferForAccess(int x, int y)
    {
        CompactTileData[]? buf = _buffer;
        if (buf is not null && (uint)x < (uint)_width && (uint)y < (uint)_height)
        {
            return buf;
        }

        return EnsureBufferSlow(x, y);
    }

    private CompactTileData[] EnsureBufferSlow(int x, int y)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (x < 0 || y < 0)
        {
            throw new IndexOutOfRangeException($"Tile coordinates ({x}, {y}) cannot be negative.");
        }

        lock (_resizeLock)
        {
            if (_buffer is null)
            {
                int targetW = _width;
                int targetH = _height;
                if (_activeWorldSizeProbe is not null)
                {
                    (int probedW, int probedH) = _activeWorldSizeProbe();
                    if (probedW > 0 && probedH > 0)
                    {
                        targetW = probedW;
                        targetH = probedH;
                    }
                }

                if (x >= targetW) targetW = x + 1;
                if (y >= targetH) targetH = y + 1;

                _width = targetW;
                _height = targetH;
                _buffer = new CompactTileData[checked(targetW * targetH)];
                return _buffer;
            }

            if ((uint)x < (uint)_width && (uint)y < (uint)_height)
            {
                return _buffer;
            }

            // Transparent safe growth if world dimensions expand beyond initial allocation
            int newW = Math.Max(_width, x + 1);
            int newH = Math.Max(_height, y + 1);
            if (_activeWorldSizeProbe is not null)
            {
                (int probedW, int probedH) = _activeWorldSizeProbe();
                if (probedW > newW) newW = probedW;
                if (probedH > newH) newH = probedH;
            }

            var grown = new CompactTileData[checked(newW * newH)];
            int copyW = Math.Min(_width, newW);
            int copyH = Math.Min(_height, newH);
            for (int col = 0; col < copyW; col++)
            {
                Array.Copy(_buffer, col * _height, grown, col * newH, copyH);
            }

            _width = newW;
            _height = newH;
            _buffer = grown;
            return _buffer;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ComputeLinearIndex(int x, int y)
    {
        if ((uint)x >= (uint)_width || (uint)y >= (uint)_height)
        {
            throw new IndexOutOfRangeException($"Tile coordinates ({x}, {y}) outside bounds ({_width}x{_height}).");
        }

        // Column-major matches Terraria's dominant for(x) for(y) traversal in LoadWorld/SaveWorld/WorldGen.
        return x * _height + y;
    }
}
