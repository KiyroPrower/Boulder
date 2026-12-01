# Changelog

All notable changes to **Boulder** are documented in this file.  
Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and Semantic Versioning.

---

## [0.5.0-rc3] — 2026-12-01 *(Release Candidate Final Audit — Pending Manual Vanilla 1.4.6.1 Graphical Sign-Off)*

### Added
- **`CompactTileWorldSerializer`** (`src/Boulder.Engine.Otapi/TileStorage/CompactTileWorldSerializer.cs`): clean-room zero-allocation direct `CompactTileData[]` bulk serializer/deserializer hooked to `On.Terraria.IO.WorldFile.SaveWorldTiles` and `On.Terraria.IO.WorldFile.LoadWorldTiles` (only when `Main.tile is CompactTileStorage`), using 64 KiB `ArrayPool<byte>` write buffering and vectorized `Span<CompactTileData>.Fill` RLE expansion.
- **`CompactTileData.IsTheSameAs` direct struct fast-path** inside `CompactTileHandle.isTheSameAs` (eliminates virtual `ITile` calls on neighbor comparisons across `WorldFile` and `NetMessage.CompressTileBlock_Inner`).
- **Additive GC & Save/Load Allocation Telemetry** (zero `Boulder.Sdk` changes):
  - `OtapiServerEngine` logs exact elapsed time, allocated MB, and Gen0/Gen1/Gen2 collection deltas on every world tile load and `/save`.
  - `GET /api/v1/metrics` includes additive `gc` object (`gen0`, `gen1`, `gen2`, `totalAllocatedBytes`).
- **World Integrity & Allocation Forensics Tests** (`tests/Boulder.Tests/CompactTileStorageTests.cs`, total `34` tests):
  - Byte-for-byte `.wld` Save/Load equivalence proof (`64×400`, all 4 liquids, 4 wires, actuators, slopes, paints, coatings, timers `type=144`, >255 block/wall IDs, non-batchable chests, 2-byte RLE -> `0` byte diff).
  - Allocation forensic test proving `CompactTileHandle = 32 B`, vanilla ITile save `3.31 MB` vs `CompactTileWorldSerializer` **`0 B`** save / **`40 B`** load on `80,000` tiles.
  - `200×150` network section RLE + liquid/wiring parity proof vs vanilla `Terraria.Tile`.
- **Production Release Documentation:** `RELEASE_NOTES_v0.5.0.md`, `CHANGELOG.md`, revised `README.md` with installation/configuration/plugin guides and known limitations.

### Changed
- **Vanilla Acceptance Kit Hardening** (`scripts/run-vanilla-1461-acceptance.ps1` & `VANILLA_CLIENT_ACCEPTANCE.md`):
  - Fixed default acceptance port from `7777` to isolated **`17777`** (WebAdmin `17878`).
  - Added hard path guardrails blocking execution against Steam Terraria, `Documents\My Games\Terraria`, or `C:\Users\Casa\Desktop\TShock`.
  - Added explicit protocol banner (`Terraria v1.4.6.1 / Protocol 329`), timestamped log headers, exit code capture, and graceful REST `/stop` shutdown fallback.
- **Memory Math Reconciliation** (`TILE_STORAGE_ANALYSIS.md`, `TILE_STORAGE_IMPLEMENTATION.md`): explicitly separated theoretical dense grid (`269.16 MiB`), allocated LOH buffer with `+1` sentinel (`269.31 MiB`), resident OS Working Set (`~575 MiB`), ephemeral wrapper traffic, and compressed `.wld` disk file size (`11.88 MB` / `11.33 MiB`).
- Updated Web Admin dashboard badge (`DashboardHtml.cs`) from stale `v0.4.1` to `v0.5.0-rc3`.

### Verification Status
- `v0.5.0-rc2` tag preserved intact (`91b13f5`).
- Stable `v0.5.0` tag intentionally deferred until manual graphical Steam Terraria `1.4.6.1` client completes the 20-point checklist in [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md).

---

## [0.5.0-rc2] — 2026-12-01 (`91b13f5`)

### Added
- Clean-room MIT **`CompactTileStorage`** (`14 B/tile`, `Pack = 2`, column-major `CompactTileData[]`, `0` GC references, lazy right-sizing in `WorldGen.clearWorld`, `CompactTileHandle` 100% `ITile` parity, startup `ValidateSelf()`, `Engine.TileStorage.Provider = "compact" | "default"`).
- **Terraria `1.4.6.1` (`OTAPI.Upcoming 3.3.15`, Protocol `329`)** support with dual-target MSBuild switch (`-p:BoulderTerrariaTarget=1.4.6.1 | 1.4.5.8`).
- Automatic x64 `Netplay.UseGNS` fallback (`ConfigureGnsTransportCompatibility()`) preventing `DllNotFoundException: GNS_Wrapper` on `OTAPI 3.3.15` x64.
- `PlayerSlotPacket` (`Packet 5`) & `PlayerInventoryChangeEvent` + `/probe tiletest` in `Boulder.IntegrationProbe`.
- Turnkey isolated vanilla `1.4.6.1` acceptance kit (`scripts/run-vanilla-1461-acceptance.ps1`, `VANILLA_CLIENT_ACCEPTANCE.md`).
- Engineering reports: `TILE_STORAGE_ANALYSIS.md`, `TILE_STORAGE_IMPLEMENTATION.md`, `TERRARIA_1.4.6.1_COMPATIBILITY.md`, `VANILLA_CLIENT_ACCEPTANCE.md`, updated `PERFORMANCE_COMPARISON.md` (5-rep interleaved Env A + Large `8400×2400`), `RUNTIME_COMPATIBILITY.md`, and `docs/architecture/LICENSES.md`.

### Changed
- Upgraded runtime environment & launcher discovery to **`.NET 10.0.15 LTS`** (`SDK 10.0.404`).

---

## [0.5.0-rc1] — 2026-12-01 (`2834748`)

### Added
- Migrated full solution from EOL `.NET 9` to **`.NET 10 LTS`** using explicit `MonoMod.RuntimeDetour 25.3.6` (`MonoMod.Core 1.3.6`).
- Real-engine pure-OTAPI validation (`ENGINE_VALIDATION.md`, `RUNTIME_COMPATIBILITY.md`, `PLUGIN_INTEGRATION_TESTS.md`, initial `PERFORMANCE_COMPARISON.md`).
- `Boulder.IntegrationProbe` real-engine validation plugin and resilience isolation tests.
- Dedicated 16 MB stack thread hook for `WorldGen.serverLoadWorld` preventing recursive stack overflow during world generation.

---

## [0.4.1] — 2026-12-01 (`3799b77`)

### Fixed
- Sanitized out-of-range `windSpeedTarget` / `maxRaining` prior to `WorldInfo` (`Packet 7`) transmission to prevent vanilla Terraria client `Main.UpdateWeather` `ArgumentOutOfRangeException` crash on join.

---

## [0.4.0] — 2026-12-01 (`0136c69`)

### Added
- Formal `plugin.json` v1.0 manifest schema, lifecycle state machine, and Kahn topological dependency/conflict resolver.
- High-Level Engine Abstractions (`IWorld`, `INpc`, `IProjectile`, `IBoulderPlayer`, `IServiceRegistry`, `IPluginStorage`) + opt-in Low-Level API (`ILowLevelAccess`).
- Official `Boulder.WelcomePlugin`, CLI (`doctor`, `config validate`, `plugins list`, `migrate --dry-run`), and Architecture Decision Records (`ADR-001` through `ADR-004`).

---

## [0.3.0] — 2026-12-01 (`12d9dda`)

### Added
- Paper-grade plugin APIs (`LoadConfig<T>()`, auto-cleaned `RunEvery`/`RunAfter` scheduler, outbound `PacketPipeline`, per-player `SendWorldInfoOverride`, `SendNpcBuff`).
- Runtime `/boulder reload` and native `Boulder.HappinessRemoval` plugin.

---

## [0.2.0] — 2026-12-01 (`2a70931`)

### Added
- Zero-AspNetCore-dependency embedded Web Admin Dashboard, Bearer REST API (`/api/v1/*`), and live WebSocket console (`/ws/console`).
- Read-only TShock configuration migrator, optional reflection-based `TShockCompatBridge`, and `Boulder.Launcher`.

---

## [0.1.0] — 2026-12-01 (`a4e4a99`)

### Added
- Initial modular Terraria server foundation: `Boulder.Protocol`, `Boulder.Sdk`, `Boulder.Storage` (async SQLite WAL + PBKDF2-SHA512 + versioned SSC), `Boulder.Core` (collectible ALC hot-reload, O(1) `SpatialRegionIndex`, RBAC, `PacketFirewallMiddleware`, 60 TPS profiler), `Boulder.Engine.Otapi`, and `Boulder.Server`.
