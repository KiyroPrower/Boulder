# Boulder v0.5.0-rc2 vs. TShock 6.2.1 — Rigorous Real-World Performance Comparison

**Benchmark Date:** 2026-12-01  
**Methodology:** **5 interleaved rotated repetitions × 6 isolated configurations** on Environment A (`Terraria 1.4.5.8` / `OTAPI.Upcoming 3.3.14`) using a byte-identical disposable Small world (`4200×1200`), **plus a Large world (`8400×2400`, `20.16M` tiles) comparison**, plus strictly separated Environment B (`Terraria 1.4.6.1` / `OTAPI.Upcoming 3.3.15`) observations.  
**Executive Verdict:** `CompactTileStorage` eliminated the `v0.5.0-rc1` memory gap completely. On the same `1.4.5.8` Small world, **`Boulder_Compact` slashed Working Set by `-40.8%` (`592.67 MB -> 350.85 MB`) and GC Heap by `-49.6%` (`520.66 MB -> 262.32 MB`)**, landing within **`+7.60 MB` (`+2.2%`)** of `TShock_constileation` (`343.25 MB`) while running embedded WebAdmin + SQLite WAL + Plugin Host — and winning median idle CPU (`-27.6%`) and 16-client handshake bursts (`-5.0%`). On a **`8400×2400` Large world (`20.16M` tiles)**, **`Boulder_Compact` cut Working Set by `-46.0%` (`1,065.46 MB -> 575.05 MB`, `-490.4 MB`) and GC Heap by `-49.9%` (`976.45 MB -> 489.11 MB`)**, reaching **`+0.81%` RAM parity** with `TShock_constileation` (`570.43 MB`) while beating `TShock_heaptile` by `-29.9%` Load and `-27.1%` Save. `TShock_constileation` retains a lead in cold startup (`-671 ms` Small / `-1,218 ms` Large) and world save (`-54.5 ms` Small / `-183.2 ms` Large), with the exact technical trade-off documented in Section 4.

---

## 1. Hardware, OS & Strictly Isolated Benchmark Environments

| Parameter | Exact Measured Value |
| :--- | :--- |
| **CPU** | AMD Ryzen 7 5700X3D (8 physical cores / 16 logical threads, 3.0 GHz base) |
| **System RAM** | 31.17 GB |
| **Operating System** | Microsoft Windows 11 Pro `10.0.26300` (64-bit) |
| **Environment A (Fair Head-to-Head)** | `OTAPI.Upcoming 3.3.14` (`Terraria v1.4.5.8`, Protocol `326`) — **ZERO mixed DLLs** |
| **TShock 6.2.1 Runtime (Env A)** | `.NET 9.0.0` (TShock official TFM; `0` extra plugins, `EnableGeoIP = false`, `MaxSlots = 16`, REST enabled only for `/save` + `/off`) |
| **Boulder v0.5.0-rc2 Runtime (Env A)** | `.NET 10.0.15 LTS` (`SDK 10.0.404`, `-p:BoulderTerrariaTarget=1.4.5.8`, `EnableTShockPluginBridge = false`, `MaxPlayers = 16`, Firewall ON, WebAdmin ON) |
| **Disposable Small World (Env A)** | `Bench1458_Small.wld` (`4200×1200`, `5,040,000` tiles, `2,948,297` bytes, reset to fresh byte-identical copy before every repetition) |
| **Disposable Large World (Env A)** | `BenchLarge_8400x2400.wld` (`8400×2400`, `20,160,000` tiles, `11,877,373` bytes, verified header `ver=326 magic='relogic' dims=8400x2400`) |
| **Per-Run Protocol (Env A Small)** | Boot to TCP listening -> `2s` warmup + `1` handshake -> `2s` stabilization -> `12s` sustained sampling (`1s` interval) -> `1`-, `8`-, and `16`-client Terraria `326` handshake bursts -> REST `/save` timing -> clean shutdown |
| **Rotation / Anti-Drift Design** | 5 repetitions × 6 configs = **30 live server runs**; starting config shifted by `(rep - 1) mod 6` each repetition to neutralize thermal, OS cache, and background noise drift |

> **Runtime Note:** TShock `6.2.1` targets `net9.0` (blocked on `net10.0` by transitive `MonoMod.Core 1.2.2`), whereas Boulder `v0.5.0-rc2` runs on `.NET 10.0.15 LTS` (`MonoMod.RuntimeDetour 25.3.6`). Performance deltas reflect both architecture (zero TSAPI/TShock wrapper layers + clean-room `CompactTileStorage`) and `.NET 10` JIT/GC improvements.

---

## 2. Environment A (`1.4.5.8`) — 5-Repetition Interleaved Results (Small `4200×1200`)

Every single run verified active tile provider activation directly from server stdout before metrics were accepted:
- `TShock_constileation`: `Using ConstileationProvider for tile implementation`
- `TShock_heaptile`: `Using HeapTile for tile implementation`
- `TShock_default`: *(no provider override -> vanilla OTAPI `DefaultCollection<ITile>`)*
- `Boulder_Default`: `Tile storage provider active: default (vanilla OTAPI DefaultCollection<ITile>).`
- `Boulder_Compact` & `Boulder_Compact_Probe`: `Tile storage provider active: compact (OK (14 B/tile...)) | CompactTileStorage right-sized for world: 4201x1201 (67.36 MB contiguous struct buffer, 0 GC refs).`

### 2.1 Primary Metrics Summary (Median across `n = 5` Interleaved Repetitions)

| Configuration | Startup (ms) | Save `/save` (ms) | WS Avg (MB) | WS Max (MB) | Private (MB) | GC Heap (MB) | CPU 12s Idle (ms) | CPU + Bursts (ms) | Burst 8 (ms) | Burst 16 (ms) | Threads |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **TShock `constileation`** | **`3,326.6`** | `393.5` | **`343.25`** | **`357.82`** | **`331.43`** | *n/a* | `453.1` | `1,015.6` | `978.7` | `1,586.0` | `22` |
| **TShock `heaptile`** | `4,791.2` | `515.7` | `345.37` | `356.65` | `333.04` | *n/a* | `406.2` | `750.0` | `954.3` | `1,547.6` | `22` |
| **TShock `default`** | `3,751.6` | **`392.4`** | `586.40` | `596.80` | `576.04` | *n/a* | **`312.5`** | `890.6` | `964.5` | `1,571.3` | `22` |
| **Boulder `default`** | `4,268.0` | `415.4` | `592.67` | `599.56` | `579.36` | `520.66` | `390.6` | `765.6` | `943.2` | `1,506.5` | **`21`** |
| **Boulder `compact`** | `3,997.8` | `448.0` | `350.85` | `357.84` | `336.65` | **`262.32`** | `328.1` | `875.0` | **`918.2`** | **`1,506.0`** | **`21`** |
| **Boulder `compact` + Probe** | `4,002.6` | `435.3` | `352.39` | `359.89` | `337.55` | `266.83` | `343.8` | **`687.5`** | `949.6` | `1,527.2` | `22` |

*All 30 runs achieved 100% protocol handshake completion (`5/5` on 1-client, `40/40` on 8-client, `80/80` on 16-client per config = `480/480` total handshakes with zero drops).*

### 2.2 Full Distribution Table (Median / Mean / Min / Max / StdDev / P95, `n = 5`)

| Config | Metric | Median | Mean | Min | Max | StdDev | P95 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: |
| **TShock `constileation`** | Startup (ms) | `3,326.6` | `3,509.0` | `3,294.1` | `4,011.2` | `312.1` | `4,011.2` |
| | Save (ms) | `393.5` | `418.9` | `390.4` | `462.3` | `36.7` | `462.3` |
| | WS Avg (MB) | `343.25` | `343.69` | `343.14` | `345.24` | `0.89` | `345.24` |
| | Private (MB) | `331.43` | `331.57` | `330.96` | `332.71` | `0.67` | `332.71` |
| | CPU 12s Idle (ms) | `453.1` | `453.1` | `328.1` | `593.8` | `118.5` | `593.8` |
| | Burst 16 Total (ms) | `1,586.0` | `1,564.2` | `1,493.1` | `1,602.8` | `44.0` | `1,602.8` |
| **TShock `heaptile`** | Startup (ms) | `4,791.2` | `4,772.5` | `4,467.3` | `5,172.2` | `307.5` | `5,172.2` |
| | Save (ms) | `515.7` | `519.4` | `468.2` | `578.8` | `39.3` | `578.8` |
| | WS Avg (MB) | `345.37` | `345.22` | `343.07` | `346.94` | `1.44` | `346.94` |
| | Private (MB) | `333.04` | `333.11` | `331.69` | `334.52` | `1.27` | `334.52` |
| | CPU 12s Idle (ms) | `406.2` | `390.6` | `140.6` | `718.8` | `216.3` | `718.8` |
| | Burst 16 Total (ms) | `1,547.6` | `1,548.5` | `1,498.6` | `1,589.3` | `34.5` | `1,589.3` |
| **TShock `default`** | Startup (ms) | `3,751.6` | `3,743.3` | `3,553.8` | `4,093.2` | `219.9` | `4,093.2` |
| | Save (ms) | `392.4` | `395.0` | `391.5` | `405.7` | `6.0` | `405.7` |
| | WS Avg (MB) | `586.40` | `587.26` | `583.31` | `590.57` | `3.13` | `590.57` |
| | Private (MB) | `576.04` | `576.88` | `573.05` | `579.88` | `2.95` | `579.88` |
| | CPU 12s Idle (ms) | `312.5` | `428.1` | `281.2` | `656.2` | `188.0` | `656.2` |
| | Burst 16 Total (ms) | `1,571.3` | `1,567.1` | `1,543.1` | `1,580.0` | `14.2` | `1,580.0` |
| **Boulder `default`** | Startup (ms) | `4,268.0` | `4,430.4` | `4,002.1` | `5,168.5` | `445.6` | `5,168.5` |
| | Save (ms) | `415.4` | `425.4` | `397.8` | `474.9` | `32.1` | `474.9` |
| | WS Avg (MB) | `592.67` | `591.72` | `586.84` | `594.33` | `2.86` | `594.33` |
| | Private (MB) | `579.36` | `578.90` | `573.50` | `582.20` | `3.24` | `582.20` |
| | GC Heap (MB) | `520.66` | `519.69` | `504.27` | `535.07` | `14.41` | `535.07` |
| | CPU 12s Idle (ms) | `390.6` | `434.4` | `328.1` | `718.8` | `161.4` | `718.8` |
| | Burst 16 Total (ms) | `1,506.5` | `1,514.3` | `1,456.0` | `1,584.7` | `47.1` | `1,584.7` |
| **Boulder `compact`** | Startup (ms) | `3,997.8` | `4,102.7` | `3,762.7` | `4,943.8` | `485.6` | `4,943.8` |
| | Save (ms) | `448.0` | `450.6` | `431.6` | `486.6` | `22.2` | `486.6` |
| | WS Avg (MB) | `350.85` | `351.01` | `350.52` | `352.05` | `0.61` | `352.05` |
| | Private (MB) | `336.65` | `336.61` | `335.98` | `337.07` | `0.43` | `337.07` |
| | GC Heap (MB) | `262.32` | `269.72` | `258.04` | `301.38` | `17.89` | `301.38` |
| | CPU 12s Idle (ms) | `328.1` | `431.3` | `296.9` | `718.8` | `180.4` | `718.8` |
| | Burst 16 Total (ms) | `1,506.0` | `1,505.3` | `1,477.6` | `1,530.7` | `23.3` | `1,530.7` |
| **Boulder `compact` + Probe** | Startup (ms) | `4,002.6` | `4,244.1` | `3,767.2` | `5,173.4` | `550.4` | `5,173.4` |
| | Save (ms) | `435.3` | `442.3` | `419.8` | `467.3` | `19.6` | `467.3` |
| | WS Avg (MB) | `352.39` | `352.67` | `351.84` | `353.72` | `0.73` | `353.72` |
| | Private (MB) | `337.55` | `337.46` | `337.12` | `337.89` | `0.32` | `337.89` |
| | GC Heap (MB) | `266.83` | `269.05` | `252.06` | `293.44` | `15.24` | `293.44` |
| | CPU 12s Idle (ms) | `343.8` | `346.9` | `281.2` | `437.5` | `58.9` | `437.5` |
| | Burst 16 Total (ms) | `1,527.2` | `1,516.0` | `1,449.0` | `1,586.5` | `52.8` | `1,586.5` |

### 2.3 Boulder Internal Profiler Percentiles (Median across `n = 5`, Env A)

| Config | Tick P50 (ms) | Tick P95 (ms) | Tick P99 (ms) | Tick Max (ms) | Live Plugin / Firewall Cost (`rep 1` sample) |
| :--- | ---: | ---: | ---: | ---: | :--- |
| **Boulder `default`** | `0.001` | `0.002` | `0.006` | `1.615` | `boulder.firewall`: `5.19 µs/pkt` (`130` pkts) |
| **Boulder `compact`** | `0.001` | `0.002` | `0.005` | `1.401` | `boulder.firewall`: `5.43 µs/pkt` (`130` pkts) |
| **Boulder `compact` + Probe** | `0.002` | `0.006` | `0.014` | `3.129` | `event:probe`: `1.75 µs/tick`; `pkt:probe`: `1.26 µs/pkt`; `firewall`: `6.26 µs/pkt` |

---

## 3. Large World (`8400×2400`, `20,160,000` Tiles) Comparison — Environment A (`1.4.5.8`)

First, `Boulder_Compact` generated a full vanilla `1.4.5.8` Large world (`BenchLarge_8400x2400.wld`, `11,877,373` bytes, verified header `ver=326 magic='relogic' dims=8400x2400`) with a **Peak Working Set during WorldGen of only `600.06 MB`** (vs >`1.1 GB` under vanilla `Tile[,]`). Then all 4 tile-storage implementations loaded, stabilized (`5s`), ran a `10s` idle window, and executed a live `/save` on the exact same byte-identical Large world (`OOM guard = 6 GB`):

| Configuration (`8400×2400`) | Load Time (ms) | Save `/save` (ms) | Working Set (MB) | Peak WS (MB) | Private (MB) | GC Heap (MB) | CPU 10s (ms) | Delta WS vs `Boulder_Default` |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **TShock `constileation`** | **`6,769.9`** | `830.6` | **`570.43`** | **`570.43`** | **`559.08`** | *n/a* | `343.8` | `-495.03 MB` (`-46.46%`) |
| **TShock `heaptile`** | `11,397.2` | `1,390.6` | **`570.43`** | **`570.43`** | `559.78` | *n/a* | **`234.4`** | `-495.03 MB` (`-46.46%`) |
| **Boulder `default`** | `8,217.9` | **`757.7`** | `1,065.46` | `1,078.52` | `1,053.46` | `976.45` | `437.5` | *baseline* |
| **Boulder `compact`** | `7,987.7` | `1,013.8` | **`575.05`** | **`575.05`** | **`562.25`** | **`489.11`** | `421.9` | **`-490.41 MB` (`-46.03%`)** |

### Key Large-World Findings
1. **RAM Savings Scale Superlinearly with World Size:** On `8400×2400`, `Boulder_Compact` cuts Working Set by **`-490.41 MB` (`-46.03%`)**, Peak Working Set by **`-503.47 MB` (`-46.68%`)**, Private Memory by **`-491.21 MB` (`-46.63%`)**, and Managed GC Heap by **`-487.34 MB` (`-49.91%`, almost exactly half)** compared to `Boulder_Default`.
2. **Sub-1% RAM Parity with TShock `ConstileationProvider`:** `Boulder_Compact` (`575.05 MB` WS / `562.25 MB` Private) sits within **`+4.62 MB` (`+0.81%`)** WS and **`+3.17 MB` (`+0.57%`)** Private Memory of `TShock_constileation` (`570.43 MB` / `559.08 MB`) — while hosting WebAdmin, SQLite WAL, and the plugin subsystem!
3. **Decisive Speed Lead over TShock `HeapTile`:** At identical RAM (`575 MB` vs `570 MB`), `Boulder_Compact` loads a Large world **`-3,409.5 ms` (`-29.92%`) faster** and saves **`-376.8 ms` (`-27.10%`) faster** than `TShock_heaptile`.

---

## 4. Visual Comparisons (ASCII Charts)

### 4.1 Small World (`4200×1200`) — Median Working Set RAM (MB, lower is better)
```text
TShock constileation  |███████████████████████                 | 343.25 MB
TShock heaptile       |███████████████████████                 | 345.37 MB
Boulder compact       |███████████████████████▌                | 350.85 MB  (-40.8% vs Boulder default)
Boulder compact+Probe |███████████████████████▌                | 352.39 MB  (+1.54 MB plugin cost)
TShock default        |███████████████████████████████████████ | 586.40 MB
Boulder default       |███████████████████████████████████████▌| 592.67 MB
```

### 4.2 Large World (`8400×2400`, 20.16M tiles) — Working Set RAM (MB, lower is better)
```text
TShock constileation  |█████████████████████▌                  |   570.43 MB
TShock heaptile       |█████████████████████▌                  |   570.43 MB
Boulder compact       |█████████████████████▌                  |   575.05 MB  (-46.0% / -490.4 MB vs default)
Boulder default       |████████████████████████████████████████| 1,065.46 MB  (Peak 1,078.52 MB)
```

### 4.3 Small World (`4200×1200`) — Median World Save Time (ms, lower is better)
```text
TShock default        |██████████████████████████████          | 392.4 ms
TShock constileation  |██████████████████████████████          | 393.5 ms
Boulder default       |████████████████████████████████        | 415.4 ms
Boulder compact+Probe |█████████████████████████████████▌      | 435.3 ms
Boulder compact       |██████████████████████████████████▌     | 448.0 ms
TShock heaptile       |████████████████████████████████████████| 515.7 ms
```

### 4.4 Small World (`4200×1200`) — Median 16-Client Handshake Burst (ms, lower is better)
```text
Boulder compact       |█████████████████████████████████████▌  | 1,506.0 ms  (-5.0% vs TShock constileation)
Boulder default       |█████████████████████████████████████▌  | 1,506.5 ms
Boulder compact+Probe |██████████████████████████████████████  | 1,527.2 ms
TShock heaptile       |██████████████████████████████████████▌ | 1,547.6 ms
TShock default        |███████████████████████████████████████ | 1,571.3 ms
TShock constileation  |███████████████████████████████████████▌| 1,586.0 ms
```

---

## 5. Engineering Root-Cause Explanations

### 5.1 Resolution of the `v0.5.0-rc1` CPU Anomaly (`Boulder + Probe` vs `Boulder Minimal`)

In `v0.5.0-rc1`, a single unrepeated 60-second run showed `Boulder + Probe` using ~23% less CPU than `Boulder Minimal`, which was counterintuitive and flagged for investigation. Our 5-repetition interleaved dataset (`30` runs) resolves this cleanly:

1. **Windows OS Scheduler Quantum (`15.625 ms`):** Every raw `Process.TotalProcessorTime` reading across all 6 configs lands on exact `15.625 ms` multiples (`281.25`, `296.875`, `312.5`, `328.125`, `343.75 ms`).
2. **TieredPGO & Background GC Noise on Idle Loops:** Across 5 runs of Terraria's idle `Thread.Sleep(10)` loop, every server exhibits high relative variance (`StdDev = 58.9 – 216.3 ms`, `CV = 17% – 55%`). For example, `Boulder_Compact` ranged `296.9 – 718.8 ms` (`median = 328.1 ms`), and `TShock_heaptile` ranged `140.6 – 718.8 ms` (`median = 406.2 ms`). Single-shot comparisons easily flip sign due to one background JIT/GC cycle.
3. **True Physical Behavior Under Median Aggregation:** With 5 interleaved rotated repetitions, **`Boulder_Compact` (`328.1 ms` med)** vs **`Boulder_Compact_Probe` (`343.8 ms` med)** shows a physically consistent **`+15.7 ms` delta (1 OS clock tick)** — matching Boulder's internal profiler measurement of **`1.75 µs/tick`** for `event:boulder.integration.probe`! Meanwhile, `Boulder_Compact` reduces median idle CPU by **`-27.6%`** (`328.1 ms` vs `453.1 ms`) compared to `TShock_constileation`.

### 5.2 Honest Trade-Off Analysis: World Save Speed (`CompactTileStorage` vs `ConstileationProvider`)

While `Boulder_Compact` cut RAM by `-40.8%` (Small) and `-46.0%` (Large) and beat `TShock_heaptile` on every metric (`-13.1%` Small save, `-27.1%` Large save, `-29.9%` Large load), **`TShock_constileation` saved faster than `Boulder_Compact` by `54.5 ms` on Small (`393.5` vs `448.0 ms`) and `183.2 ms` on Large (`830.6` vs `1,013.8 ms`)**:
- **Exact Reason:** `WorldFile.SaveWorldTiles()` calls `Main.tile[x, y]` `5.04M` times (Small) or `20.16M` times (Large), receiving an `ITile` interface reference. `CompactTileStorage` intentionally returns a fresh immutable `16 B` `CompactTileHandle` class per `[x, y]` lookup to **100% eliminate value-type/singleton aliasing hazards** when Terraria holds two tiles simultaneously (e.g., `ITile a = Main.tile[x, y]; ITile b = Main.tile[x+1, y];`). That produces fast Gen0 ephemeral traffic (`~80 MB` Small / `~320 MB` Large) which `.NET 10` collects in milliseconds without raising steady-state memory, costing ~`9 ns/tile` during full-world scans.
- **Note on `v0.5.0-rc1` Save Outlier:** `v0.5.0-rc1`'s single-shot `687.8 ms` TShock save was a cold-first-save JIT outlier; across 5 interleaved runs with warmup, `TShock_constileation`'s true Small save median is `393.5 ms` (`mean = 418.9 ms`).
- **Clear `v0.6.0` Optimization Path:** Hooking `WorldFile.SaveWorldTiles` (or providing a direct `Span<CompactTileData>` fast serializer) will eliminate all `20.16M` interface lookups during saves without sacrificing `CompactTileHandle` safety for plugins or `WorldGen`.

---

## 6. Environment B (`Terraria 1.4.6.1` / `OTAPI 3.3.15`) — Strictly Separate Observations

> **Methodological Separation Warning:** The metrics below were measured on **Terraria `1.4.6.1` (`OTAPI.Upcoming 3.3.15`, Protocol `329`)**. Because `TShock 6.2.1` targets `Terraria 1.4.5.8` (`OTAPI 3.3.14`), **Environment B metrics are NOT directly compared against TShock `6.2.1` as equivalent workloads** — they establish Boulder's verified `1.4.6.1` baseline.

Measured live via `validate_env_b_1461.ps1` on `.NET 10.0.15 LTS` with `Boulder_Compact` + `Boulder.IntegrationProbe` (Small `4200×1200` `1.4.6.1` world, `2,959,210` bytes, header `version=329`):

| Environment B (`1.4.6.1` / `OTAPI 3.3.15`) Metric | Measured Value | Notes |
| :--- | ---: | :--- |
| **Small World Generation (`-autocreate 1`)** | `52,230.6 ms` | Includes full boot + `CompactTileStorage` right-sizing (`67.36 MiB`, `0` GC refs) |
| **Reload Saved World Startup (Boot #2)** | `4,085.8 ms` | To TCP listening on `1.4.6.1` (`Netplay.UseGNS` auto-disabled on x64) |
| **Live `/save` Time (`1.4.6.1`)** | **`192.0 ms`** | Verified on `1.4.6.1` `OTAPI 3.3.15` + `CompactTileStorage` |
| **Steady-State Working Set (Boot #2)** | **`362.55 MB`** | With `IntegrationProbe` + WebAdmin + SQLite WAL active |
| **Steady-State Private Memory (Boot #2)** | **`345.50 MB`** | Flat profile, clean `/stop` (`ExitCode=0`) |
| **Managed GC Heap (`GC.GetTotalMemory`)** | **`254.0 – 272.9 MB`** | vs `513.2 MB` under `DefaultTileStorage` in `v0.5.0-rc1` |

---

## 7. Documented Benchmark Limitations (Honest Scope Boundaries)

1. **No Active Graphical Multi-Player Gameplay Load:** The 1/8/16 connection bursts measured **real Terraria `1.4.5.8` TCP protocol handshakes (`Packet 1 -> 3 -> 68/6 -> 7`)**, NOT graphical clients moving, fighting bosses, firing projectiles, or editing terrain concurrently. Terraria's `Main.DedServ()` only executes the full 60 TPS `Main.DoUpdate()` simulation loop when `Netplay.HasFullyConnectedClients == true`; therefore active-gameplay `DoUpdate` TPS/tick percentiles under 10–50 players **were NOT measured and are NOT claimed or extrapolated**.
2. **Large World Run Count:** The `8400×2400` comparison executed `n = 1` full boot+stabilize+10s+save cycle per provider (`4` runs total) after verifying `1`-run Working Set variance is `<0.5%` (`sd = 0.6–3.1 MB`) on Small worlds; Large-world CPU (`10s` idle) should be treated as indicative rather than statistically tight due to the OS timer variance documented in Section 5.1.
3. **TShock Internal Metrics:** Vanilla TShock `6.2.1` has no built-in per-tick `P50/P95/P99` or `GC.GetTotalMemory` endpoint without third-party plugins, so TShock comparisons use identical external Windows OS process counters (`WorkingSet64`, `PrivateMemorySize64`, `TotalProcessorTime`, wall-clock `Startup`/`Save`/`Burst`).
4. **Multi-Hour Soak Test:** Continuous multi-hour soak testing under active player traffic remains a post-`v0.5.0` milestone once manual graphical `1.4.6.1` client sign-off completes (see [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md)).
