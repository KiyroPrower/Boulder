using ModFramework;
using Terraria;

namespace Boulder.Engine.Otapi.TileStorage;

/// <summary>
/// Baseline wrapper over OTAPI/ModFramework's default 2D reference array DefaultCollection&lt;ITile&gt;.
/// Preserved for troubleshooting, fallback, and apples-to-apples memory benchmarking.
/// </summary>
public sealed class DefaultTileStorage : IWorldTileStorage
{
    private DefaultCollection<ITile> _inner;

    public DefaultTileStorage(int width, int height)
    {
        _inner = new DefaultCollection<ITile>(width, height);
    }

    public string ProviderName => "default";
    public int Width => _inner.Width;
    public int Height => _inner.Height;
    public bool IsAllocated => true;

    // Conservative estimate: 8 B ref slot per matrix cell (does not include per-Tile heap object allocations).
    public long EstimatedManagedBytes => (long)Width * Height * IntPtr.Size;

    public ITile this[int x, int y]
    {
        get => _inner[x, y];
        set => _inner[x, y] = value;
    }

    public ITile GetTile(int x, int y) => _inner[x, y];

    public void SetTile(int x, int y, ITile? tile) => _inner[x, y] = tile!;

    public void ResizeOrClear(int width, int height)
    {
        if (_inner.Width != width || _inner.Height != height)
        {
            _inner = new DefaultCollection<ITile>(width, height);
            return;
        }

        Clear();
    }

    public void Clear()
    {
        _inner = new DefaultCollection<ITile>(_inner.Width, _inner.Height);
    }

    public TileStorageValidationResult ValidateSelf() =>
        new(true, ProviderName, 32, "OK (default OTAPI DefaultCollection<ITile> heap array baseline).");

    public void Dispose() { }
}
