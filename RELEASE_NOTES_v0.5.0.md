# Boulder v0.5.0 — Official Release Notes

**Release Date:** 2026-12-01  
**Predecessors:** `v0.5.0-rc1` (`2834748`), `v0.5.0-rc2` (`91b13f5`), `v0.5.0-rc3` (`a305157`)  
**Release Authorization:** Promoted to official `v0.5.0` following completion of the RC3 final audit and explicit project owner release sign-off. (Manual graphical client checklist remains documented in [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md).)

**Boulder — Your Server. Your Rules. Your Ecosystem.**

Boulder `v0.5.0` marks the milestone where Boulder transitions from a modular server architecture into an empirically audited, production-ready Terraria dedicated server running natively on **.NET 10.0.15 LTS** directly over **OTAPI** — with **zero TSAPI/TShock runtime dependencies**, clean-room MIT compact tile storage, dual-target Terraria `1.4.6.1` & `1.4.5.8` builds, collectible ALC plugin hot-reload, and verified real-world memory and save performance beating TShock `6.2.1` on both Small and Large worlds.

---

## Highlights

### 1. Clean-Room MIT `CompactTileStorage` + Zero-Allocation `CompactTileWorldSerializer`
- **14 bytes/tile** blittable `CompactTileData` struct (`Pack = 2`, `0` GC object pointers) in a lazily right-sized, column-major contiguous array (`67.36 MiB` Small, `153.91 MiB` Medium, `269.31 MiB` Large).
- **`CompactTileHandle`** (`32 B` immutable non-aliasing accessor) preserves 100% `Terraria.ITile` fidelity with **zero breaking changes to `Boulder.Sdk`**.
- **`CompactTileWorldSerializer`** (`v0.5.0-rc3`) eliminates 100% of tile-handle allocations during `WorldFile.SaveWorldTiles` (`0 B` vs `3.31 MB` on 80k-tile benchmark) and `99.998%` during `WorldFile.LoadWorldTiles` (`40 B`), producing **SHA-256 bit-for-bit identical `.wld` tile sections** (`0` bits diff across `11,972,723 B` on a live Large `8400×2400` world!).
- Configurable via `boulder.json` (`Engine.TileStorage.Provider`: `"compact"` | `"default"`, `ValidateOnStartup`: `true`).

### 2. Measured Performance vs. TShock 6.2.1 (`1.4.5.8` Env A, `n = 5` Interleaved Rotated Runs)

| Metric (`n = 5` medians, same machine & world) | TShock `6.2.1` (`Constileation`) | Boulder `default` | **Boulder `compact` (`v0.5.0`)** | Delta (`Boulder compact` vs TShock) |
| :--- | ---: | ---: | ---: | :--- |
| **Small (`4200×1200`) Working Set RAM** | `350.26 MB` | `587.61 MB` | **`347.64 MB`** | **`-2.62 MB` (`-0.75%`; Boulder wins)** |
| **Small (`4200×1200`) World `/save`** | `458.9 ms` | `433.6 ms` | **`178.2 ms`** | **`-280.7 ms` (`2.57×` faster; Boulder wins)** |
| **Large (`8400×2400`) Working Set RAM** | `567.61 MB` | `1,064.82 MB` | **`560.10 MB`** | **`-7.51 MB` (`-1.32%`; Boulder wins)** |
| **Large (`8400×2400`) Private Memory** | `557.00 MB` | `1,052.75 MB` | **`547.85 MB`** | **`-9.15 MB` (`-1.64%`; Boulder wins)** |
| **Large (`8400×2400`) World `/save`** | `832.3 ms` | `755.6 ms` | **`378.0 ms`** (`+0` GC) | **`-454.3 ms` (`2.20×` faster; Boulder wins)** |
| **Large (`8400×2400`) Cold Load/Boot** | **`5,457.9 ms`** | `6,743.4 ms` | `6,532.6 ms` | `+1,074.7 ms` (TShock wins) |
| **16-Client Protocol Handshake Burst** | `1,586.0 ms` | `1,506.5 ms` | **`1,506.0 ms`** | **`-80.0 ms` (`-5.0%`; Boulder wins)** |

Full distributions (Median, Mean, Min, Max, StdDev, P95, GC Gen0/1/2, Allocations): [PERFORMANCE_COMPARISON.md](PERFORMANCE_COMPARISON.md).

### 3. `.NET 10.0.15 LTS` & Dual-Target Terraria `1.4.6.1` / `1.4.5.8`
- Runs on **`.NET 10.0.15 LTS`** (`SDK 10.0.404`, supported through Nov 2028) using `MonoMod.RuntimeDetour 25.3.6` (`MonoMod.Core 1.3.6`).
- **Default Target (Env B):** **Terraria `1.4.6.1` (`Protocol 329`)** via `OTAPI.Upcoming 3.3.15` — includes `ConfigureGnsTransportCompatibility()` to auto-disable `Netplay.UseGNS` when x64 `GNS_Wrapper.dll` is unavailable, ensuring reliable standard TCP hosting on 64-bit Windows/Linux.
- **Benchmark/Legacy Target (Env A):** **Terraria `1.4.5.8` (`Protocol 326`)** via `-p:BoulderTerrariaTarget=1.4.5.8` (`OTAPI.Upcoming 3.3.14`).
- `Boulder.Launcher` (`Boulder.exe`) detects `./dotnet`, user-local `%LOCALAPPDATA%\Microsoft\dotnet`, or `PATH` `.NET 10`, and configures `DOTNET_DefaultStackSize=400000`.

### 4. Verified Platform Architecture & Tests
- **34/34 automated xUnit tests PASS** with `0` warnings / `0` errors on **both** `1.4.6.1` and `1.4.5.8` targets:
  - Byte-for-byte `.wld` Save/Load parity + `0 B` save handle allocation forensics
  - `1,000`-tile fuzz parity + `200×150` network section RLE + liquids/wiring parity
  - Collectible ALC plugin hot-reload, Kahn topological dependency & conflict resolution, resilience isolation
  - Async SQLite WAL storage + PBKDF2-SHA512 + versioned SSC, O(1) `SpatialRegionIndex`, zero-alloc `PacketPipeline` & `PacketFirewallMiddleware`, embedded Web Admin UI + REST/WebSocket API.
- Zero GPL-3.0 code in Boulder core (full legal audit in [docs/architecture/LICENSES.md](docs/architecture/LICENSES.md)).

---

## Installation & Quick Start

1. Install [.NET 10 LTS Runtime / SDK](https://dotnet.microsoft.com/download) (`10.0.15+`).
2. Build & publish for Terraria `1.4.6.1` (default):
   ```powershell
   dotnet publish src/Boulder.Server/Boulder.Server.csproj -c Release -o ./publish
   ```
   *(For Terraria `1.4.5.8`, add `-p:BoulderTerrariaTarget=1.4.5.8`.)*
3. Launch with an existing world or auto-create a new one:
   ```powershell
   dotnet ./publish/Boulder.Server.dll -world "C:\path\to\World.wld" -port 7777 -maxplayers 16
   ```
4. Drop compiled Boulder plugin folders (`MyPlugin.dll` + `plugin.json`) into `./publish/plugins/` and manage live via `/plugins list`, `/plugins reload <id>`, or the embedded Web Admin UI (`http://127.0.0.1:7878`).

---

## Known Limitations

1. **Manual Graphical Vanilla `1.4.6.1` Client Checklist:** Automated validation verified real TCP handshakes (`Terraria329` / `326` rejection), world gen/load/save, live `/probe tiletest`, and hot-reload; full 20-point human gameplay sign-off using Steam `Terraria.exe` `1.4.6.1` is available via:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File scripts\run-vanilla-1461-acceptance.ps1
   ```
   Connect to `127.0.0.1:17777` and track in [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md).
2. **Legacy `TShockCompatBridge` (`TSAPI 6.2.1`) Requires `1.4.5.8`:** Because `TSAPI 6.2.1` / `TShock 6.2.1` only targets `Terraria 1.4.5.8` (`OTAPI 3.3.14`) and throws `MissingFieldException: Terraria.RemoteClient.IsActive` on `OTAPI 3.3.15` (`1.4.6.1`), `EnableTShockPluginBridge: true` is supported only on `-p:BoulderTerrariaTarget=1.4.5.8`. Pure Boulder plugins run natively on both `1.4.6.1` and `1.4.5.8`.
2. **Vanilla Client Protocol Boundaries:** Unmodified vanilla clients cannot load custom sprites, custom item/tile IDs, or custom UI panels (server plugins operate strictly within official Terraria protocol packets).
3. **x64 `GNS_Wrapper` (UDP/Steam GNS):** Because `OTAPI.Upcoming 3.3.15` does not bundle a 64-bit `GNS_Wrapper.dll` and Steam ships 32-bit `x86` only, Boulder defaults cleanly to standard Terraria TCP transport on x64 (`Netplay.UseGNS = false`).
4. **Active Multi-Player 60 TPS & Multi-Hour Soak Benchmarks:** Sustained 10–50 player active `Main.DoUpdate()` simulation benchmarks and multi-hour soak tests are scheduled post-`v0.5.0` sign-off.
5. **Post-Load `QuickWater` Gen0 Traffic:** While `LoadWorldTiles` and `SaveWorldTiles` use zero-allocation direct buffer paths (`-73.8%` Gen1, `-28.6%` Gen2, `+0` save GC), Terraria's post-load liquid settling (`Liquid.QuickWater`) still iterates via `ITile` handles during startup.
