using ModFramework;
using Terraria;

namespace Boulder.Engine.Otapi.TileStorage;

public readonly record struct TileStorageValidationResult(
    bool Passed,
    string ProviderName,
    int BytesPerTile,
    string Details);

/// <summary>
/// Interchangeable world tile storage contract inside Boulder.Engine.Otapi.
/// Adapts clean-room Boulder tile backing stores to OTAPI/ModFramework's ICollection&lt;ITile&gt;
/// without leaking internal storage representation into Boulder.Sdk.
/// </summary>
public interface IWorldTileStorage : ModFramework.ICollection<ITile>, IDisposable
{
    string ProviderName { get; }
    long EstimatedManagedBytes { get; }
    bool IsAllocated { get; }

    ITile GetTile(int x, int y);
    void SetTile(int x, int y, ITile? tile);

    /// <summary>
    /// Ensures backing storage matches the active world dimensions and resets all tiles to empty.
    /// </summary>
    void ResizeOrClear(int width, int height);

    void Clear();

    /// <summary>
    /// Runs an isolated round-trip self-test verifying all Terraria tile fields and flags.
    /// </summary>
    TileStorageValidationResult ValidateSelf();
}
