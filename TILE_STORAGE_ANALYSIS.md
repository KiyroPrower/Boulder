# Boulder v0.5.0-rc2 — Tile Storage Architecture & Memory Audit

**Audit Date:** 2026-12-01  
**Target Engines Audited:** `OTAPI.Upcoming 3.3.14` (Terraria `1.4.5.8`) and `OTAPI.Upcoming 3.3.15` (Terraria `1.4.6.1`)  
**Audited Projects:** `Boulder.Engine.Otapi`, `Boulder.Server`, `Boulder.Core`, `Boulder.Sdk`, `Boulder.IntegrationProbe`

---

## 1. Exact Root Cause of Boulder v0.5.0-rc1's Memory Footprint

In the v0.5.0-rc1 apples-to-apples benchmark (`4200×1200` Small world, Terraria `1.4.5.8`), process memory measured:

- **TShock 6.2.1** (`ConstileationProvider` active): `347.96 MB` avg Working Set (`334.09 MB` Private Bytes)
- **Boulder v0.5.0-rc1** (vanilla OTAPI default): `605.01 MB` avg Working Set (`591.38 MB` Private Bytes, **`513.24 MB` managed GC Heap**)

Decompiling `OTAPI.dll` (`Terraria.Main`, `Terraria.Tile`, `Terraria.IO.WorldFile`) and `ModFramework.dll` (`ModFramework.ICollection<T>`, `ModFramework.DefaultCollection<T>`) revealed **two compounding allocations** responsible for ~85% of Boulder's RAM consumption:

### 1.1 Static Initialization Over-Allocation (`DefaultCollection<ITile>`)

In `Terraria.Main..cctor()` (line 10960):

```csharp
public static int maxTilesX = (int)rightWorld / 16 + 1; // 8401
public static int maxTilesY = (int)bottomWorld / 16 + 1; // 2401
public static ICollection<ITile> tile;

// Inside static Main():
tile = DefaultCollection<ITile>.CreateCollection(
    maxTilesX, maxTilesY, "System.Void Terraria.Main::.cctor()");
```

Because `Terraria.Main.maxTilesX`/`maxTilesY` default to Large-world dimensions (`8401 × 2401`) at static initialization time — and `DefaultCollection<ITile>` never resizes when a Small (`4200×1200`) or Medium (`6400×1800`) world loads — the very first tile access allocates:

$$\text{Pointer matrix} = 8401 \times 2401 \times 8\text{ bytes (x64 refs)} = 161.37\text{ MB}$$

**even when hosting a Small `4200×1200` world.**

### 1.2 Per-Tile Heap Object Allocation (`Terraria.Tile`)

Vanilla `Terraria.Tile` is a reference `class` (`public class Tile : ITile`). On 64-bit .NET, every individual `Tile` instance occupies:

- `16 bytes`: CLR object header (8B SyncBlock + 8B MethodTable pointer)
- `14 bytes`: 9 primitive fields (`type`, `wall`, `liquid`, `sTileHeader`, `bTileHeader`, `bTileHeader2`, `bTileHeader3`, `frameX`, `frameY`)
- `2 bytes` (or `10 bytes` with 8B alignment): padding -> **`32 bytes` minimum object size** (plus GC card-table & Gen2 tracking overhead across millions of references).

| World Size | Active Tiles (`W × H`) | `DefaultCollection<ITile>` (`ITile[8401,2401]` + `Tile` objects) | Compact 14-Byte Flat Struct Array (`CompactTileData[]`) | Theoretical Memory Savings |
| :--- | ---: | ---: | ---: | ---: |
| **Small (`4200×1200`)** | `5,045,401` | `~161 MB` refs + `~161–352 MB` objects = **`~322–513 MB`** | **`70.64 MB`** (`1` contiguous array, `0` GC refs) | **`~250–440 MB` (-78% to -86%)** |
| **Medium (`6400×1800`)** | `11,528,201` | `~161 MB` refs + `~369–650 MB` objects = **`~530–810 MB`** | **`161.39 MB`** (`1` contiguous array, `0` GC refs) | **`~370–650 MB` (-70% to -80%)** |
| **Large (`8400×2400`)** | `20,170,801` | `~161 MB` refs + `~645–1,290 MB` objects = **`~806–1,450+ MB`** | **`282.39 MB`** (`1` contiguous array, `0` GC refs) | **`~525–1,170+ MB` (-65% to -80%)** |

Additionally, because `DefaultCollection<ITile>` holds 5–20 million managed object references on the Large Object Heap and Gen2 heap, every Gen2 GC mark phase must traverse millions of object pointers. A flat array of pure value-type structs (`CompactTileData[]`) contains **zero managed references**, so the .NET GC marks the entire world array in **O(1) time (a single header check)**.

---

## 2. Complete Audit of `Terraria.ITile` & `Terraria.Tile` State (1.4.5.8 & 1.4.6.1)

Decompiling `Terraria.ITile` and `Terraria.Tile` from both `OTAPI.Upcoming 3.3.14` (`1.4.5.8`) and `OTAPI.Upcoming 3.3.15` (`1.4.6.1`) confirmed that **both versions are 100% identical** (`ITile`: 2,831 bytes, 10 properties, 65 methods; `Tile`: 16,306 bytes).

Every single gameplay state in Terraria (tile ID, wall ID, liquid amount, water/lava/honey/shimmer type, wires 1–4, block & wall paints, invisible & fullbright coatings, actuators & actuated state, slopes 0–4, half-bricks, tile & wall frames, liquid simulation flags) is encoded inside **exactly 9 primitive fields totaling 14 bytes**:

| Field | Type | Bytes | Bit / State Responsibilities |
| :--- | :--- | ---: | :--- |
| `type` | `ushort` | 2 | Block ID (`0..65535`) |
| `wall` | `ushort` | 2 | Background wall ID (`0..65535`) |
| `sTileHeader` | `ushort` | 2 | Bits `0..4`: block paint `color` (0–31); Bit `5`: `active`; Bit `6`: `inActive` (actuated); Bits `7..9`: `wire`, `wire2`, `wire3`; Bit `10`: `halfBrick`; Bit `11`: `actuator`; Bits `12..14`: `slope` (0–4); Bit `15`: `fullbrightWall` |
| `frameX` | `short` | 2 | Sprite sheet X coordinate (important for multi-tiles, chests, furniture, wiring) |
| `frameY` | `short` | 2 | Sprite sheet Y coordinate |
| `liquid` | `byte` | 1 | Liquid volume (`0..255`) |
| `bTileHeader` | `byte` | 1 | Bits `0..4`: `wallColor` (0–31); Bits `5..6`: `liquidType` (`0`=Water, `1`=Lava, `2`=Honey, `3`=Shimmer); Bit `7`: `wire4` |
| `bTileHeader2` | `byte` | 1 | Bits `0..3`: `wallFrameX / 36`; Bits `4..5`: `frameNumber`; Bits `6..7`: `wallFrameNumber` |
| `bTileHeader3` | `byte` | 1 | Bits `0..2`: `wallFrameY / 36`; Bit `3`: `checkingLiquid`; Bit `4`: `skipLiquid`; Bit `5`: `invisibleBlock`; Bit `6`: `invisibleWall`; Bit `7`: `fullbrightBlock` |
| **Total** | | **14 B** | **100% of `ITile` state — zero hidden fields, zero loss of information** |

---

## 3. OTAPI Extension Points & Engine Dependencies

### 3.1 Extension Point (`ModFramework`)

`ModFramework.DefaultCollection<ITile>` exposes a static factory hook:

```csharp
ModFramework.DefaultCollection<ITile>.OnCreateCollection += (width, height, source) => ...
```

AND `Terraria.Main.tile` is a mutable `public static ModFramework.ICollection<ITile>` field.

### 3.2 World Sizing Lifecycle (`WorldFile.LoadHeader` & `WorldGen.clearWorld`)

Verified directly in `Terraria.IO.WorldFile.mfwh_LoadHeader` (lines 2555–2557) and `Terraria.Main.mfwh_DedServ`:
1. `Terraria.Main..cctor()` invokes `DefaultCollection<ITile>.CreateCollection(8401, 2401, ...)` before any world path is read.
2. When loading or creating a world, Terraria sets `Main.maxTilesX` and `Main.maxTilesY` to the real world dimensions (`4200×1200`, `6400×1800`, or `8400×2400`) **before** calling `WorldGen.clearWorld()` and loading/generating tiles.
3. All major Terraria loops (`WorldFile.SaveWorld`, `WorldFile.LoadTiles`, `WorldGen`, `Liquid`, `Wiring`, `NetMessage.SendSection`) iterate **column-major**: outer `x` (`0..Main.maxTilesX`), inner `y` (`0..Main.maxTilesY`).

### 3.3 Engine Operations Relying on `Main.tile`

- **`Main.tile[x, y]` getter:** Must return a live `ITile` reference whose mutations immediately update backing storage. Two simultaneously held variables (`ITile a = Main.tile[x, y]; ITile b = Main.tile[x, y + 1];`) **must never alias each other** (critical for `a.CopyFrom(b)`, `a.isTheSameAs(b)`, `WorldGen.TileFrame`, `SmoothSlope`, and chest/furniture checks).
- **`Main.tile[x, y] = value` setter:** Must support setting `null` (clears the tile slot to zero), assigning another handle from the same storage, or assigning a standalone `Terraria.Tile` (e.g., from `Hooks.Tile.InvokeCreate()` or plugins).
- **`ITile.Clone()`:** Must return a detached copy (`Terraria.Tile`) so mutating the clone never mutates world storage.
- **`collisionType` & `isTheSameAs`:** Read `Main.tileSolid[type]`, `Main.tileSolidTop[type]`, and `Main.tileFrameImportant[type]`.
- **`Boulder.Sdk` (`IWorld`):** `OtapiWorldAdapter` interacts solely through `Main.tile[x, y]` (`ITile`) — **zero breaking changes to `Boulder.Sdk` are required.**

---

## 4. Technical Comparison of Storage Strategies (Clean-Room Evaluation)

TSAPI/TShock's GPL-3.0 providers (`TileProvider` / `HeapTile` and `ConstileationProvider`) were noted solely at the conceptual architectural level (flat byte/struct buffers implementing `ModFramework.ICollection<ITile>`). **Zero GPL-3.0 code was copied or adapted.**

| Candidate Architecture | Backing Store | Small World (`4200×1200`) | Large World (`8400×2400`) | Cache Locality | Gen0 Handle Allocation | Verdict for Boulder v0.5.0-rc2 |
| :--- | :--- | ---: | ---: | :--- | :--- | :--- |
| **`DefaultTileStorage`** | `ITile[8401,2401]` + `Terraria.Tile` heap objects | `~513 MB` GC heap | `~1,450+ MB` GC heap | Poor (pointer chasing across scattered heap objects) | Zero on read (already heap objects) | Keep as `"default"` fallback & benchmark baseline |
| **`CompactTileStorage` (Right-Sized Contiguous Column-Major `CompactTileData[]`)** | `CompactTileData[W * H]` (`14 B/tile`, `Pack = 2`, column-major `x * H + y`, lazy right-sizing to `Main.maxTilesX+1 × Main.maxTilesY+1`) | **`70.64 MB`** (`0` GC refs) | **`282.39 MB`** (`0` GC refs) | **Optimal** (matches Terraria's `for(x) for(y)` scan order) | `32 B` ephemeral Gen0 `CompactTileHandle` per indexer access | **Selected primary `"compact"` provider** — best balance of massive RAM reduction, simplicity, thread safety, and 100% bit fidelity |
| **Chunked / Sparse Storage (`16×16` or `32×32` chunks)** | `CompactTileData[chunkId][256]` allocated lazily | `~50–75 MB` | `~200–290 MB` | Good within chunk; extra indirection on cross-chunk access | Same `32 B` `ITile` handle | Deferred — Terraria worlds populate >80% of tiles (sky is only ~15–20%), so chunk indirection complexity yields small marginal savings over right-sized contiguous array |

---

## 5. Impact on `Boulder.Sdk`

**Zero breaking changes to `Boulder.Sdk`.**

`IWorldTileStorage` and its implementations (`CompactTileStorage`, `DefaultTileStorage`) live cleanly inside `Boulder.Engine.Otapi.TileStorage`, configured via `BoulderConfig.Engine.TileStorage` (`Provider`: `"compact"` | `"default"`, `ValidateOnStartup`: `true`), completely opaque to native Boulder plugins.
