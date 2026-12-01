using Boulder.Sdk.Engine;
using Terraria;

namespace Boulder.Engine.Api;

/// <summary>
/// Guarded direct access to Terraria's tile grid that exposes real <see cref="ITile"/> cells while
/// protecting Boulder's <c>CompactTileStorage</c> backing provider against replacement or out-of-bounds corruption.
/// </summary>
public interface IGuardedTileAccess
{
    /// <summary>Current world width in tiles (<c>Main.maxTilesX</c>).</summary>
    int Width { get; }

    /// <summary>Current world height in tiles (<c>Main.maxTilesY</c>).</summary>
    int Height { get; }

    /// <summary>Active storage provider identifier (<c>"compact"</c> or <c>"default"</c>).</summary>
    string StorageProvider { get; }

    /// <summary>True when Boulder's memory-compact tile storage is actively backing <c>Main.tile</c>.</summary>
    bool IsCompactStorageActive { get; }

    /// <summary>Returns true if (<paramref name="x"/>, <paramref name="y"/>) lies within world bounds.</summary>
    bool InBounds(int x, int y);

    /// <summary>
    /// Returns the real <see cref="ITile"/> handle at (<paramref name="x"/>, <paramref name="y"/>) backed by
    /// the active storage provider (preserving <c>CompactTileStorage</c>). Returns null if out of bounds.
    /// </summary>
    ITile? GetTile(int x, int y);

    /// <summary>Reads an immutable <see cref="TileSnapshot"/> without exposing mutable references.</summary>
    TileSnapshot? ReadSnapshot(int x, int y);

    /// <summary>
    /// Safely mutates a single tile on the active tile storage and optionally broadcasts a tile square sync.
    /// </summary>
    bool MutateTile(int x, int y, Action<ITile> mutator, bool sync = false);

    /// <summary>
    /// Safely mutates a rectangular tile region while respecting <c>CompactTileStorage</c> and bounds,
    /// optionally broadcasting the modified area to connected clients.
    /// </summary>
    int MutateRegion(int startX, int startY, int width, int height, Action<int, int, ITile> mutator, bool sync = true);

    /// <summary>
    /// Verifies that <c>Terraria.Main.tile</c> has not been replaced by an incompatible collection.
    /// </summary>
    bool VerifyStorageIntegrity(out string? violation);
}
