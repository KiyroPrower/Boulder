# Boulder v0.5.0-rc3 vs. TShock 6.2.1 — Rigorous Real-World Performance Comparison

**Benchmark Date:** 2026-12-01  
**Methodology:**
- **Suite 1 (Env A Small `4200×1200`, `rc2` baseline):** 5 interleaved rotated repetitions × 6 configs (`30` runs, `480/480` protocol handshakes).
- **Suite 2 (Env A Small `4200×1200` + Large `8400×2400`, `rc3` final audit):** **5 interleaved rotated repetitions × 3 configs** on BOTH Small (`4200×1200`, `5.04M` tiles) AND **Large (`8400×2400`, `20.16M` tiles)** = `30` additional live server runs, measuring **Working Set, Peak WS, Private Bytes, Managed GC Heap, CPU, Load, Save, Allocations, GC Collections (Gen0/1/2), and SHA-256 bit-for-bit `.wld` tile-section parity**.
- **Suite 3 (Env B `1.4.6.1` / `OTAPI 3.3.15`):** Strictly separated baseline observations (never compared directly against TShock `1.4.5.8` as equivalent).

**Executive Verdict (`v0.5.0-rc3`):** After eliminating `SaveWorldTiles` & `LoadWorldTiles` wrapper allocations via `CompactTileWorldSerializer` (zero `CompactTileHandle` allocations, zero aliasing, **SHA-256 bit-for-bit identical `.wld` output** across all `11,972,723` Large tile-section bytes):
- **Small `4200×1200` (`n = 5`):** `Boulder_Compact` (`rc3`) achieves **`347.64 MB` WS** (beating `TShock_constileation` `350.26 MB` by `-2.62 MB` and `Boulder_Default` `587.61 MB` by **`-40.8%`**), and saves in **`178.2 ms`** (**`-60.2%` vs `rc2` `448.0 ms`**, **`2.57×` faster than `TShock_constileation` `458.9 ms`**, **`2.43×` faster than `Boulder_Default` `433.6 ms`**).
- **Large `8400×2400` (`20.16M` tiles, `n = 5`):** `Boulder_Compact` (`rc3`) achieves **`560.10 MB` WS / `547.85 MB` Private / `487.58 MB` GC Heap** (**`-47.4%` WS / `-51.3%` GC Heap** vs `Boulder_Default` `1,064.82 MB` / `1,001.84 MB`, and **`-7.51 MB` / `-1.32%` LOWER RAM than `TShock_constileation` `567.61 MB`** while hosting WebAdmin + SQLite WAL + Plugin Host!), and saves in **`378.0 ms`** (**`-62.7%` vs `rc2` `1,013.8 ms`**, **`2.20×` faster than `TShock_constileation` `832.3 ms`**, **`2.00×` faster than `Boulder_Default` `755.6 ms`**, with **`+0` Gen0/Gen1/Gen2 GC collections on all 5/5 saves**!).
- **Remaining TShock Lead:** `TShock_constileation` still boots faster on cold process start (`3,395.6 ms` vs `4,122.2 ms` Small; `5,457.9 ms` vs `6,532.6 ms` Large) because Boulder starts SQLite WAL, embedded WebAdmin HTTP/WS, PluginManager, and `CompactTileStorage.ValidateSelf()` on startup, and post-load `Liquid.QuickWater` still traverses `Main.tile[x, y]` handles (`Gen0` boot traffic is higher while `Gen1` drops `-73.8%` and `Gen2` drops `-28.6%`).

---

## 1. Hardware, OS & Strictly Isolated Environments

| Parameter | Exact Measured Value |
| :--- | :--- |
| **CPU** | AMD Ryzen 7 5700X3D (8 physical cores / 16 logical threads, 3.0 GHz base) |
| **System RAM** | 31.17 GB |
| **Operating System** | Microsoft Windows 11 Pro `10.0.26300` (64-bit) |
| **Environment A (Fair Head-to-Head)** | `OTAPI.Upcoming 3.3.14` (`Terraria v1.4.5.8`, Protocol `326`) — **ZERO mixed DLLs** |
| **TShock 6.2.1 Runtime (Env A)** | `.NET 9.0.0` (official TFM; `0` extra plugins, `EnableGeoIP = false`, `MaxSlots = 16`, REST enabled only for `/save` + `/off`) |
| **Boulder v0.5.0-rc3 Runtime (Env A)** | `.NET 10.0.15 LTS` (`SDK 10.0.404`, `-p:BoulderTerrariaTarget=1.4.5.8`, `EnableTShockPluginBridge = false`, `MaxPlayers = 16`, Firewall ON, WebAdmin ON) |
| **Disposable Small World (`rc3` Suite)** | `Bench1458_Small.wld` (`4200×1200`, `5,040,000` tiles, `2,921,612 B` on disk, `2,887,900 B` tile section, WorldGen Peak WS `411.88 MB`) |
| **Disposable Large World (`rc3` Suite)** | `Bench1458_Large.wld` (`8400×2400`, `20,160,000` tiles, `12,045,130 B` on disk, `11,972,723 B` tile section, WorldGen Peak WS `646.80 MB`) |
| **Rotation / Anti-Drift Design** | Fresh byte-identical world copy restored before every run; starting config rotated `(rep - 1) mod N` each repetition |

---

## 2. Large World (`8400×2400`, `20.16M` Tiles) — 5-Repetition Interleaved Audit (`v0.5.0-rc3`, Env A)

### 2.1 Primary Median Summary (`n = 5` Interleaved Rotated Repetitions)

| Configuration (`8400×2400`) | Boot/Load (ms) | Save `/save` (ms) | WS Avg (MB) | Peak WS (MB) | Private (MB) | GC Heap (MB) | CPU 10s (ms) | Save Alloc (MB) | Save GC (`0/1/2`, 5 reps) | Pre-Save GC (`0/1/2` med) |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: | :---: |
| **TShock `constileation`** | **`5,457.9`** | `832.3` | `567.61` | **`570.43`** | `557.00` | *n/a* | **`281.2`** | *n/a* | *n/a* | *n/a* |
| **Boulder `default`** | `6,743.4` | `755.6` | `1,064.82` | `1,082.01` | `1,052.75` | `1,001.84` | `437.5` | `73.73` | `+0,+1,+1,+1,+0` / `0` / `0` | `324 / 65 / 7` |
| **Boulder `compact` (`rc3`)** | `6,532.6` | **`378.0`** | **`560.10`** | `574.16` | **`547.85`** | **`487.58`** | `343.8` | **`64.80`** | **`+0,+0,+0,+0,+0` / `0` / `0`** | `569 / 17 / 5` |

*Internal `LoadWorldTiles` phase measured directly via `OtapiServerEngine`: `Boulder_Default` **`~538 ms`** (`gen0=+60`, `fastPath=False`) -> `Boulder_Compact` (`rc3`) **`~128 ms`** (`gen0=+11`, `fastPath=True`, **`4.2×` faster**).*

### 2.2 Full Large-World Statistical Distribution (`n = 5`, `8400×2400`)

| Config | Metric | Median | Mean | Min | Max | StdDev | P95 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: |
| **TShock `constileation`** | Load (ms) | `5,457.9` | `5,600.0` | `5,247.4` | `6,189.2` | `359.5` | `6,189.2` |
| | Save (ms) | `832.3` | `844.8` | `830.5` | `895.4` | `28.3` | `895.4` |
| | WS Avg (MB) | `567.61` | `567.34` | `565.36` | `569.39` | `1.58` | `569.39` |
| | Peak WS (MB) | `570.43` | `570.15` | `568.56` | `571.40` | `1.23` | `571.40` |
| | Private (MB) | `557.00` | `557.11` | `555.16` | `558.82` | `1.39` | `558.82` |
| | CPU 10s (ms) | `281.2` | `312.5` | `31.2` | `734.4` | `257.5` | `734.4` |
| **Boulder `default`** | Load (ms) | `6,743.4` | `7,092.2` | `6,722.8` | `8,229.3` | `647.9` | `8,229.3` |
| | Save (ms) | `755.6` | `751.1` | `730.9` | `770.4` | `15.6` | `770.4` |
| | WS Avg (MB) | `1,064.82` | `1,065.39` | `1,063.40` | `1,069.11` | `2.18` | `1,069.11` |
| | Peak WS (MB) | `1,082.01` | `1,082.61` | `1,076.21` | `1,088.89` | `5.55` | `1,088.89` |
| | Private (MB) | `1,052.75` | `1,053.30` | `1,051.08` | `1,057.42` | `2.41` | `1,057.42` |
| | GC Heap (MB) | `1,001.84` | `996.25` | `970.96` | `1,013.26` | `17.48` | `1,013.26` |
| | Save Alloc (MB) | `73.73` | `73.65` | `73.21` | `73.99` | `0.29` | `73.99` |
| | Total Process Alloc (MB) | `15,507.49` | `15,662.58` | `15,258.81` | `16,057.52` | `353.85` | `16,057.52` |
| | CPU 10s (ms) | `437.5` | `431.2` | `250.0` | `625.0` | `172.8` | `625.0` |
| **Boulder `compact` (`rc3`)** | Load (ms) | `6,532.6` | `6,680.2` | `6,278.1` | `7,060.8` | `358.0` | `7,060.8` |
| | Save (ms) | **`378.0`** | **`379.3`** | **`342.2`** | **`410.6`** | `25.8` | `410.6` |
| | WS Avg (MB) | **`560.10`** | **`560.45`** | **`558.88`** | **`561.76`** | **`1.18`** | `561.76` |
| | Peak WS (MB) | `574.16` | `573.96` | `572.54` | `574.71` | `0.83` | `574.71` |
| | Private (MB) | **`547.85`** | **`548.30`** | **`547.24`** | **`550.07`** | **`1.10`** | `550.07` |
| | GC Heap (MB) | **`487.58`** | **`486.51`** | **`473.93`** | **`502.46`** | `12.62` | `502.46` |
| | Save Alloc (MB) | **`64.80`** | **`64.81`** | **`64.29`** | **`65.32`** | `0.41` | `65.32` |
| | Total Process Alloc (MB) | `27,404.30` | `28,064.28` | `26,437.08` | `31,478.78` | `1,970.24` | `31,478.78` |
| | CPU 10s (ms) | `343.8` | `350.0` | `218.8` | `500.0` | `102.2` | `500.0` |

### 2.3 Real Live Saved `.wld` SHA-256 Bit-for-Bit Parity Proof

After executing live `/save` on the exact same worlds across all 3 engines, the complete binary tile section (`positions[1] .. positions[2]`) was hashed with SHA-256:

| World Size | Server Engine | `.wld` File Size | Tile Section Bytes | Tile Section SHA-256 | Diff |
| :--- | :--- | ---: | ---: | :--- | :---: |
| **Small (`4200×1200`)** | `TShock_constileation` | `2,921,612 B` | `2,887,900 B` | `EB7121577454FCA410DFB1E73EFDDC8E07D8312ED236F08F5F85025FADB65912` | baseline |
| | `Boulder_Default` | `2,921,612 B` | `2,887,900 B` | `EB7121577454FCA410DFB1E73EFDDC8E07D8312ED236F08F5F85025FADB65912` | **0 bits** |
| | **`Boulder_Compact` (`rc3`)** | **`2,921,612 B`** | **`2,887,900 B`** | **`EB7121577454FCA410DFB1E73EFDDC8E07D8312ED236F08F5F85025FADB65912`** | **0 bits** |
| **Large (`8400×2400`)** | `TShock_constileation` | `12,045,130 B` | `11,972,723 B` | `376185A991088843CB06D1D24A5D314FD647DBB5BB192D5F652758BCB229B537` | baseline |
| | `Boulder_Default` | `12,045,130 B` | `11,972,723 B` | `376185A991088843CB06D1D24A5D314FD647DBB5BB192D5F652758BCB229B537` | **0 bits** |
| | **`Boulder_Compact` (`rc3`)** | **`12,045,130 B`** | **`11,972,723 B`** | **`376185A991088843CB06D1D24A5D314FD647DBB5BB192D5F652758BCB229B537`** | **0 bits** |

---

## 3. Small World (`4200×1200`, `5.04M` Tiles) — Before/After `rc2 -> rc3` & Full 6-Config Matrix

### 3.1 `v0.5.0-rc3` Interleaved Verification (`n = 5`, Env A `1.4.5.8`)

| Config (`4200×1200`, `n = 5`) | Load med (ms) | Save med (ms) | Save sd (ms) | WS Avg med (MB) | Private med (MB) | GC Heap med (MB) | Save Alloc med (MB) | Save GC (`0/1/2`) | Pre-Save GC (`0/1/2` med) |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: | :---: |
| **TShock `constileation`** | **`3,395.6`** | `458.9` | `52.6` | `350.26` | `338.92` | *n/a* | *n/a* | *n/a* | *n/a* |
| **Boulder `default`** | `4,418.2` | `433.6` | `14.4` | `587.61` | `576.14` | `521.03` | `26.23` | `0,0,0,+1,0` | `163 / 33 / 5` |
| **Boulder `compact` (`rc3`)** | `4,122.2` | **`178.2`** | `15.4` | **`347.64`** | **`334.69`** | **`287.67`** | **`20.67`** | `0,0,0,0,+1` | `207 / 15 / 4` |

### 3.2 Direct Before/After Optimization Impact (`v0.5.0-rc2` -> `v0.5.0-rc3`)

| Workload (`Boulder_Compact`) | `v0.5.0-rc2` (Vanilla `ITile` loop) | `v0.5.0-rc3` (`CompactTileWorldSerializer`) | Measured Improvement |
| :--- | ---: | ---: | :--- |
| **Small (`4200×1200`) `/save` median (`n=5`)** | `448.0 ms` | **`178.2 ms`** | **`-269.8 ms` (`-60.2%`, `2.51×` faster)** |
| **Large (`8400×2400`) `/save` median** | `1,013.8 ms` (`n=1`) | **`378.0 ms`** (`n=5`) | **`-635.8 ms` (`-62.7%`, `2.68×` faster)** |
| **Large (`8400×2400`) Load median** | `7,987.7 ms` (`n=1`) | **`6,532.6 ms`** (`n=5`) | **`-1,455.1 ms` (`-18.2%` faster)** |
| **80k-tile forensic Save handle allocations** | `3,309,064 B` (`32 ms`) | **`0 B` (`12 ms`)** | **`-100.00%` tile wrapper allocations** |
| **80k-tile forensic Load handle allocations** | `~2,560,000 B` | **`40 B` (`12 ms`)** | **`-99.998%` tile wrapper allocations** |

### 3.3 Full 6-Configuration Handshake & Tile-Provider Matrix (`v0.5.0-rc2` Suite 1, `n = 5`, `480/480` Handshakes)

Retained verbatim from the 30-run 6-config Env A suite (showing `heaptile`, `TShock_default`, `Boulder_Compact_Probe`, and 1/8/16 handshake scaling):

| Config (`4200×1200`, `n = 5`) | Startup (ms) | WS Avg (MB) | CPU 12s Idle (ms) | CPU + Bursts (ms) | Burst 8 (ms) | Burst 16 (ms) | Tick P50 / P99 (ms) |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | :---: |
| **TShock `constileation`** | `3,326.6` | `343.25` | `453.1` | `1,015.6` | `978.7` | `1,586.0` | *n/a* |
| **TShock `heaptile`** | `4,791.2` | `345.37` | `406.2` | `750.0` | `954.3` | `1,547.6` | *n/a* |
| **TShock `default`** | `3,751.6` | `586.40` | `312.5` | `890.6` | `964.5` | `1,571.3` | *n/a* |
| **Boulder `default`** | `4,268.0` | `592.67` | `390.6` | `765.6` | `943.2` | `1,506.5` | `0.001 / 0.006` |
| **Boulder `compact`** | `3,997.8` | `350.85` | `328.1` | `875.0` | **`918.2`** | **`1,506.0`** | `0.001 / 0.005` |
| **Boulder `compact` + Probe** | `4,002.6` | `352.39` | `343.8` | **`687.5`** | `949.6` | `1,527.2` | `0.002 / 0.014` |

---

## 4. Visual Comparisons (ASCII Charts — `v0.5.0-rc3`, `n = 5` Medians)

### 4.1 Large World (`8400×2400`, `20.16M` tiles) — Working Set RAM (MB, lower is better)
```text
Boulder compact (rc3) |█████████████████████                   |   560.10 MB  (-47.4% vs default; -1.3% vs TShock)
TShock constileation  |█████████████████████▌                  |   567.61 MB
Boulder default       |████████████████████████████████████████| 1,064.82 MB  (Peak 1,082.01 MB)
```

### 4.2 Large World (`8400×2400`) — World Save Time `/save` (ms, lower is better)
```text
Boulder compact (rc3) |██████████████████                      |   378.0 ms   (-62.7% vs rc2; 2.20x faster than TShock)
Boulder default       |████████████████████████████████████    |   755.6 ms
TShock constileation  |████████████████████████████████████████|   832.3 ms
Boulder compact (rc2) |████████████████████████████████████████████████▌ 1,013.8 ms (pre-optimization baseline)
```

### 4.3 Small World (`4200×1200`) — World Save Time `/save` (ms, lower is better)
```text
Boulder compact (rc3) |███████████████▌                        |   178.2 ms   (-60.2% vs rc2; 2.57x faster than TShock)
Boulder default       |█████████████████████████████████████▌  |   433.6 ms
TShock constileation  |████████████████████████████████████████|   458.9 ms
```

---

## 5. Deep Engineering Findings (GC Behavior & CPU Variance)

### 5.1 Why `Boulder_Compact` Has Fewer Gen1/Gen2 Collections (`-73.8%` Gen1 / `-28.6%` Gen2) Despite Higher Boot Gen0
During Large-world startup (`Pre-Save GC` table in Section 2.1):
- `Boulder_Default`: `Gen0 = 324`, **`Gen1 = 65`**, **`Gen2 = 7`**, `TotalAlloc = 15.51 GB`, `GC Heap = 1,001.84 MB`
- `Boulder_Compact`: `Gen0 = 569`, **`Gen1 = 17` (`-73.8%`)**, **`Gen2 = 5` (`-28.6%`)**, `TotalAlloc = 27.40 GB`, `GC Heap = 487.58 MB`

**Exact Cause:** After `LoadWorldTiles` finishes in `128 ms` (`fastPath=True`, `gen0=+11`), Terraria's post-load pass (`Liquid.QuickWater`, tile framing, settle loops) iterates tiles through `Main.tile[x, y]`, creating short-lived `32 B` `CompactTileHandle` instances that die instantly in Gen0 (microsecond nursery sweeps) and **never promote to Gen1 or Gen2**. By contrast, `Boulder_Default` promotes **20.16 million `Terraria.Tile` objects** into Gen1/Gen2 (`65` Gen1 sweeps, `7` Gen2 sweeps, `1.00 GB` live GC heap). During steady-state `/save`, `Boulder_Compact` (`rc3`) allocates **`64.80 MB`** (purely Terraria's own `SaveWorld_Version2` `MemoryStream` + backup file buffer — `8.93 MB` *less* than `Boulder_Default`!) and triggered **`+0` Gen0/Gen1/Gen2 collections across all 5/5 Large saves**.

### 5.2 Resolution of the `v0.5.0-rc1` Idle CPU Anomaly
All raw Windows `Process.TotalProcessorTime` readings quantize to exact `15.625 ms` OS scheduler ticks, and background TieredPGO/GC work produces `StdDev = 59–258 ms` across idle `Thread.Sleep(10)` loops. Single-shot comparisons routinely flip sign; 5-repetition interleaved medians establish the real physical ordering (`Boulder_Compact` `328.1 ms` vs `Boulder_Compact_Probe` `343.8 ms` = `+15.7 ms`, matching `1.75 µs/tick` internal profiler cost, and `-27.6%` below `TShock_constileation` `453.1 ms`).

---

## 6. Environment B (`Terraria 1.4.6.1` / `OTAPI 3.3.15`) — Strictly Separate Baseline

> **Methodological Separation Warning:** Measured on **Terraria `1.4.6.1` (`OTAPI.Upcoming 3.3.15`, Protocol `329`)**. Never compared directly against `TShock 6.2.1` (`1.4.5.8`) as equivalent workloads.

Measured live via `validate_env_b_1461.ps1` on `.NET 10.0.15 LTS` (`Boulder_Compact` + `CompactTileWorldSerializer` + `Boulder.IntegrationProbe`, Small `4200×1200` `1.4.6.1` world, `ver=329`, `2,953,716 B`):
- Small WorldGen + Boot: `44,524 ms` (`CompactTileStorage` right-sized `4201×1201 = 67.36 MiB`, `0` GC refs)
- Reject outdated `1.4.5.8` (`"Terraria326"`): `[163, 2]` (`Disconnect`) | Accept `1.4.6.1` (`"Terraria329"`): `[163, 3] + [7]` (`WorldInfo`)
- Reload Saved World Startup (Boot #2): `4,094.8 ms` | Live `/save` (`rc3`): **`91.5 ms`** (down from `192.0 ms` in `rc2`, **`2.10×` faster**) | Steady-state RAM: **`361.28 MB` WS / `344.78 MB` Private / `254–286 MB` GC Heap** | `ExitCode=0`.

---

## 7. Documented Benchmark Limitations (Honest Scope Boundaries)

1. **No Active Graphical Multi-Player Gameplay Load:** Handshake bursts (`1/8/16`) tested real TCP Terraria protocol framing (`Packet 1 -> 3 -> 68/6 -> 7`), NOT graphical clients actively moving, fighting bosses, spawning projectiles, or modifying tiles concurrently under the full 60 TPS `Main.DoUpdate()` simulation loop. Active-player TPS percentiles under 10–50 concurrent players are **NOT claimed or extrapolated**.
2. **TShock Internal Metrics:** Vanilla TShock `6.2.1` does not expose `GC.CollectionCount`, `GC.GetTotalAllocatedBytes`, or per-tick `P50/P95/P99` without modifying its baseline; TShock comparisons use identical Windows OS process counters (`WorkingSet64`, `PrivateMemorySize64`, `TotalProcessorTime`, wall-clock `Load`/`Save`/`Burst`).
3. **Multi-Hour Soak Test:** Continuous multi-hour soak testing under active player traffic remains a post-`v0.5.0` milestone after manual graphical `1.4.6.1` client sign-off completes ([VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md)).
