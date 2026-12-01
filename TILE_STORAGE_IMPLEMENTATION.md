# Boulder v0.5.0-rc2 — Clean-Room Compact Tile Storage Implementation

**Module:** `src/Boulder.Engine.Otapi/TileStorage/`  
**Public SDK Impact:** **ZERO breaking changes to `Boulder.Sdk`**  
**License Origin:** **100% original clean-room Boulder C# implementation** (zero GPL-3.0 code copied from TShock/TSAPI `TileProvider` or `ConstileationProvider`).

---

## 1. Architecture Overview

Boulder isolates world tile memory behind an engine-level interchangeable contract (`IWorldTileStorage`) that implements OTAPI/ModFramework's `ModFramework.ICollection<ITile>`:

```text
Boulder.Sdk (IWorld / TileSnapshot)     <-- Unchanged public plugin API
        │
OtapiWorldAdapter (fast ReadSnapshot path when CompactTileStorage active)
        │
Terraria.Main.tile (ModFramework.ICollection<ITile>)
        │
        ├── CompactTileStorage ("compact", default)
        │     ├── CompactTileData[]  (14 B/tile contiguous column-major struct array, 0 GC refs)
        │     └── CompactTileHandle  (immutable non-aliasing ITile accessor)
        │
        └── DefaultTileStorage ("default", fallback / baseline)
              └── ModFramework.DefaultCollection<ITile> (vanilla OTAPI Tile[,])
```

### Files Added (`src/Boulder.Engine.Otapi/TileStorage/`)

1. **`IWorldTileStorage.cs`** — Engine contract (`ProviderName`, `EstimatedManagedBytes`, `IsAllocated`, `GetTile`, `SetTile`, `ResizeOrClear`, `Clear`, `ValidateSelf`, `Dispose`).
2. **`CompactTileData.cs`** — `[StructLayout(LayoutKind.Sequential, Pack = 2)]` value struct of **exact size 14 bytes** (`Unsafe.SizeOf<CompactTileData>() == 14`, `RuntimeHelpers.IsReferenceOrContainsReferences<CompactTileData>() == false`), storing all 9 Terraria tile primitive fields (`Type`, `Wall`, `STileHeader`, `FrameX`, `FrameY`, `Liquid`, `BTileHeader`, `BTileHeader2`, `BTileHeader3`).
3. **`CompactTileHandle.cs`** — Clean-room `ITile` implementation holding `(CompactTileData[] buffer, int index)`:
   - Implements **100% of `ITile`** (10 properties, 65 methods) directly via `ref CompactTileData`.
   - Immutable `(buffer, index)` guarantees zero aliasing when Terraria or plugins hold multiple neighbor `ITile` handles simultaneously (`WorldGen.TileFrame`, `SmoothSlope`, `CopyFrom`, `isTheSameAs`, chest checks).
   - `Clone()` returns a detached `Terraria.Tile` so mutations to clones never corrupt the world buffer.
   - Guards `Main.tileSolid` / `Main.tileFrameImportant` against `Terraria.Program.SavePath` so unit tests and pre-init self-validation never prematurely poison `Terraria.Main..cctor()`.
4. **`CompactTileStorage.cs`** — Right-sized contiguous linear storage:
   - **Lazy allocation:** Allocates `0 bytes` at `Terraria.Main..cctor()` time (preventing the 161 MB Large-world matrix allocation on Small/Medium worlds).
   - **Exact right-sizing on `WorldGen.clearWorld`:** `OtapiServerEngine.OnTerrariaClearWorld` invokes `compact.ResizeOrClear(Main.maxTilesX + 1, Main.maxTilesY + 1)` right after `WorldFile.LoadHeader` sets real world dimensions:
     - Small (`4201 × 1201`): **`67.36 MiB` (`70,635,614` bytes)**, 1 contiguous array, 0 GC pointers.
     - Medium (`6401 × 1801`): **`153.91 MiB` (`161,394,814` bytes)**, 1 contiguous array, 0 GC pointers.
     - Large (`8401 × 2401`): **`269.31 MiB` (`282,391,214` bytes)**, 1 contiguous array, 0 GC pointers.
   - **Column-major indexing (`index = x * _height + y`):** Matches Terraria's dominant `for (x) for (y)` loops in `WorldFile.SaveWorld`, `LoadWorld`, and `WorldGen`, maximizing CPU L1/L2 prefetching.
   - **Transparent safe growth:** If out-of-initial-bounds coordinates are accessed, copies existing columns safely into a grown array instead of crashing.
   - **Zero-allocation `ReadSnapshot(x, y)`:** Used by `OtapiWorldAdapter.GetTile(x, y)` so native Boulder plugins inspect tiles with zero heap allocations.
   - **Startup self-validation (`ValidateSelf()`):** Verifies 14-byte struct size, neighbor isolation, every header flag (`active`, `inActive`, `wire1..4`, `shimmer/lava/honey/water`, paints, coatings, slopes, frames, actuators), `CopyFrom`, `isTheSameAs`, `Clone` isolation, and selective `Clear(TileDataType)` before booting the world.
5. **`DefaultTileStorage.cs`** — Thin wrapper over `ModFramework.DefaultCollection<ITile>` for baseline benchmarking and fallback.

---

## 2. Configuration (`boulder.json`)

Administrators select or switch tile storage without touching code:

```json
{
  "Engine": {
    "TileStorage": {
      "Provider": "compact",
      "ValidateOnStartup": true
    }
  }
}
```

- Supported values for `Provider`: `"compact"` (default) or `"default"`.
- On every boot, Boulder logs explicitly which provider is active and the startup self-validation result.
- If `ValidateOnStartup` fails or an unknown provider string is configured, Boulder logs an explicit diagnostic error/warning and falls back safely to `"default"`.

---

## 3. Automated Verification & Microbenchmarks (`CompactTileStorageTests`)

Executed on `.NET 10.0.15 LTS` (`SDK 10.0.404`):

| Test Case | Coverage | Result |
| :--- | :--- | :---: |
| `CompactTileData_IsExactly14Bytes_WithZeroGcReferences` | `Unsafe.SizeOf == 14`, `!IsReferenceOrContainsReferences` | **PASS** |
| `CompactTileStorage_ValidateSelf_Passes` | Full startup self-check | **PASS** |
| `CompactTileHandle_MatchesVanillaTerrariaTile_AcrossEveryPropertyAndFlag` | Bit-exact comparison vs `new Terraria.Tile()` across all 30+ properties, all 4 liquids, 4 wires, slopes 0–4, half-bricks, paints, coatings, wall/tile frames, `actColor`, `Clear(TileDataType)`, `ResetToType`, `ClearEverything` | **PASS** |
| `CompactTileStorage_Fuzz1000RandomTiles_MatchesVanillaBitForBit` | Seeded 1,000-tile fuzz round-trip vs `Terraria.Tile` | **PASS** |
| `CompactTileStorage_LazyAllocation_RightSizing_And_GrowthPreserveExistingTiles` | Lazy `0 B` init -> right-sized `4201×1201 = 70,635,614 B` -> safe growth preserving data -> `null` clear | **PASS** |
| `CompactTileStorage_SequentialAndRandomAccess_Benchmark` | `1,000,000` sequential write+read = **`26.86 ms`** (`~37.2M ops/s`); `250,000` random zero-alloc `ReadSnapshot` = **`7.36 ms`** (`~34.0M ops/s`); backing buffer = **`13.35 MiB`** | **PASS** |
| Live Engine `/probe tiletest` (Terraria `1.4.6.1`) | Real world `SetTile(Stone)` -> `SyncTileSquare` -> readback -> `ClearTile` restore on `CompactTileStorage` | **PASS** |

---

## 4. Measured Real-World Memory & Scaling Impact (Summary)

Full 5-repetition interleaved statistics and Large-world metrics are documented in [PERFORMANCE_COMPARISON.md](PERFORMANCE_COMPARISON.md):

| World Size (`1.4.5.8` Env A) | `Boulder_Default` WS / GC | `Boulder_Compact` WS / GC | Reduction | `TShock_constileation` WS |
| :--- | ---: | ---: | ---: | ---: |
| **Small (`4200×1200`, 5.04M tiles, median `n=5`)** | `592.67 MB` / `520.66 MB` | **`350.85 MB` / `262.32 MB`** | **`-40.8%` WS / `-49.6%` GC** | `343.25 MB` (`+2.2%` delta) |
| **Large (`8400×2400`, 20.16M tiles)** | `1,065.46 MB` / `976.45 MB` | **`575.05 MB` / `489.11 MB`** | **`-46.0%` WS / `-49.9%` GC** | `570.43 MB` (`+0.81%` delta) |
| **Large WorldGen Peak WS (`-autocreate 3`)** | *>1.1 GB* | **`600.06 MB`** | Peak bounded under 605 MB | *n/a* |

- **Environment B (`Terraria 1.4.6.1` / `OTAPI 3.3.15`, Small + `IntegrationProbe`):** Steady-state Working Set **`362.55 MB`**, Private **`345.50 MB`**, GC Heap **`254–273 MB`**, live `/save` **`192.0 ms`**.
