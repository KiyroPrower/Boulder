# Boulder v0.5.0-rc2 — Terraria 1.4.6.1 (`OTAPI.Upcoming 3.3.15`) Compatibility Report

**Audit Date:** 2026-12-01  
**Runtime:** `.NET 10.0.15 LTS` (`SDK 10.0.404`, Windows 11 Pro x64)  
**Target Package:** `OTAPI.Upcoming 3.3.15+685c6db` (`OTAPI.dll` AssemblyVersion `1.4.6.1`, `Main.versionNumber = "v1.4.6.1"`, `Main.curRelease = 329`)  
**Installed Local Vanilla Client:** `C:\Program Files (x86)\Steam\steamapps\common\Terraria\Terraria.exe` (`FileVersion = 1.4.6.1`, `curRelease = 329`)

---

## 1. Executive Verdict

**`OTAPI.Upcoming 3.3.15` (Terraria `1.4.6.1`) is VALIDATED for pure Boulder server operation on `.NET 10.0.15 LTS` — AFTER fixing a critical x64 native `GNS_Wrapper` incompatibility uncovered during live boot testing.**

Graphical vanilla `1.4.6.1` client gameplay remains pending manual execution using the turnkey acceptance kit (`scripts/run-vanilla-1461-acceptance.ps1` + [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md)).

---

## 2. Controlled Binary Diff: `OTAPI.Upcoming 3.3.14` (`1.4.5.8`) vs. `3.3.15` (`1.4.6.1`)

Direct IL decompilation comparison between `OTAPI.Upcoming 3.3.14` and `3.3.15`:

| Component / Hook | `3.3.14` (`1.4.5.8`) | `3.3.15` (`1.4.6.1`) | Impact on Boulder |
| :--- | :--- | :--- | :--- |
| `Terraria.Main.curRelease` / `versionNumber` | `326` / `"v1.4.5.8"` | **`329` / `"v1.4.6.1"`** | Protocol string bumped `"Terraria326"` -> `"Terraria329"` |
| `OTAPI.Hooks.*` (all hook signatures & events) | Baseline | **0 lines changed** | 100% source & hook compatible |
| `Terraria.ITile` & `Terraria.Tile` | `2,831 B` / `16,306 B` | **Byte-for-byte identical** | `CompactTileStorage` 100% compatible |
| `MessageBuffer` case `17` (`TileEdit`) | `byte, short, short, short, byte` | **Identical** | `CommonPacketParsers.TryParseTileEdit` compatible |
| `MessageBuffer` case `5` (`PlayerSlot`) | `byte, short, short, byte, short` (+flags) | `byte, short, short, byte, short, BitsByte` | `TryParsePlayerSlot` parses optional trailing flags cleanly |
| **NEW: `Terraria.Netplay.UseGNS` & `GNS_API`** | Not present | **`public static bool UseGNS = true;`** -> P/Invoke `GNS_Wrapper.dll` | **BREAKING ON x64 WITHOUT FIX (see Section 3)** |
| **NEW: `NetMessage` `Packet 163`** | Not present | Sent automatically on new TCP connections before/alongside handshake | Verified (`[163, 2]` on old client, `[163, 3]` on `1.4.6.1`) |
| `Main.UpdateWeather` | Present | Present | Boulder's `SanitizeWeatherState()` guard remains active |

---

## 3. Critical Incompatibility Discovered & Resolved (`DllNotFoundException: GNS_Wrapper`)

### 3.1 Exact Failure Observed on First Live Boot

During the very first live boot of `OTAPI.Upcoming 3.3.15` on `.NET 10.0.15` x64, world generation (`-autocreate 1`) succeeded 100%, then `Netplay.StartServer()` immediately crashed:

```text
Terraria Server v1.4.6.1
Listening on port 17761
System.DllNotFoundException: Unable to load DLL 'GNS_Wrapper' or one of its dependencies (0x8007007E)
   at GNS_API.GNS_Startup()
   at GNS_API.Startup()
   at Terraria.Netplay.mfwh_InitializeServer()
   at Terraria.Netplay.StartServer()
```

### 3.2 Root Cause Analysis

1. Terraria `1.4.6.1` introduced Valve GameNetworkingSockets UDP transport (`Netplay.UseGNS = true`), calling `[DllImport("GNS_Wrapper")] GNS_API.GNS_Startup()` unconditionally inside `Netplay.InitializeServer()`.
2. `OTAPI.Upcoming 3.3.15` NuGet package ships only `OTAPI.dll`, `OTAPI.Runtime.dll`, and `OpenNAT.dll` — **it does NOT bundle `GNS_Wrapper.dll`**.
3. Even copying `GNS_Wrapper.dll` from Steam (`C:\Program Files (x86)\Steam\steamapps\common\Terraria\GNS_Wrapper.dll`, `121,856 B`) fails on 64-bit `.NET 10` because PE header inspection (`0x014C`) confirmed Steam's binary is **32-bit `x86` only**.
4. Inspecting `Terraria.Netplay.mfwh_StartListening()` and `Netplay` client connection code confirmed that Terraria `1.4.6.1` **always runs standard TCP (`TcpListener`) in parallel** and skips GNS cleanly when `Netplay.UseGNS == false` (and `GNS_API.Shutdown()` checks `if (Started)` so shutdown is a clean no-op).

### 3.3 Clean Resolution in `OtapiServerEngine.ConfigureGnsTransportCompatibility()`

Before `Terraria.Program.LaunchGame`, Boulder probes via reflection for `Netplay.UseGNS` (making it compile cleanly on both `3.3.14` and `3.3.15`):
- If a native `GNS_Wrapper` matching the process architecture (`x64`/`arm64`) loads via `NativeLibrary.TryLoad`, `UseGNS` stays enabled.
- Otherwise, Boulder sets `Netplay.UseGNS = false` and logs an explicit warning that standard Terraria TCP transport is active.

---

## 4. Dual Isolated Environment Matrix (Zero Mixed Assemblies)

`Directory.Build.props` selects the exact target cleanly via `-p:BoulderTerrariaTarget`:

| Environment | MSBuild Flag | OTAPI Package | Terraria Protocol | Paired Ecosystem | Purpose |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Environment A (`1.4.5.8`)** | `-p:BoulderTerrariaTarget=1.4.5.8` | `OTAPI.Upcoming 3.3.14` | `v1.4.5.8` (`326`) | `TShock 6.2.1` / `TSAPI 6.2.1` | Fair apples-to-apples performance benchmarks & legacy TShock parity |
| **Environment B (`1.4.6.1`, default)** | *(default)* or `-p:BoulderTerrariaTarget=1.4.6.1` | `OTAPI.Upcoming 3.3.15` | `v1.4.6.1` (`329`) | Current Steam Vanilla Terraria `1.4.6.1` | Modern Terraria `1.4.6.1` server validation & client acceptance |

Both environments publish into completely separate output directories with zero shared or mixed DLLs, and never touch `C:\Users\Casa\Desktop\TShock` or Steam's installation directory.

---

## 5. Live Environment B (`1.4.6.1`) Verification Results

Executed via `validate_env_b_1461.ps1` on `.NET 10.0.15 LTS` with `CompactTileStorage` + `Boulder.IntegrationProbe` (disposable world in `%TEMP%`):

| Check | Measured Live Output | Status |
| :--- | :--- | :---: |
| Full 13-project build (`3.3.15` / `.NET 10.0.15`) | `0` errors, `0` warnings; `34/34` xUnit tests pass (`rc3`) | **PASS** |
| Startup `CompactTileStorage` self-validation & right-sizing | `4201×1201 (67.36 MB contiguous struct buffer, 0 GC refs)` | **PASS** |
| World generation (`-autocreate 1` Small, `1.4.6.1`) | `44,524 ms` (`rc3`), header `version=329, magic='relogic'`, `2,953,716` bytes | **PASS** |
| Reject outdated `1.4.5.8` handshake (`"Terraria326"`) | Server replied `initPacketIds=[163, 2]` (`2 = Disconnect`) | **PASS** |
| Accept `1.4.6.1` handshake (`"Terraria329"`) + WorldInfo | Server replied `initPacketIds=[163, 3]`, `slot=0`, `extra=[7]` (`7 = WorldInfo`) | **PASS** |
| `IntegrationProbe /probe tiletest` (live read/write/sync/restore) | `PASS: pos=(2104,290) origActive=False setOk=True(type=1) restoreOk=True(active=False)` | **PASS** |
| Live Hot-Reload ×2 + SQLite persistence | `load #3`, `duplicates=0` | **PASS** |
| Live `/save` on `1.4.6.1` + `CompactTileWorldSerializer` (`rc3`) | **`91.5 ms`** (down from `192.0 ms` in `rc2`, `2.10×` faster) | **PASS** |
| Clean `/stop` + Boot #2 Reload Saved `1.4.6.1` World | `ExitCode=0`; Reload boot **`4,094.8 ms`**; steady-state RAM **`361.28 MB` WS / `344.78 MB` Private / `285.6 MB` GC Heap** | **PASS** |
| **Graphical Steam Terraria `1.4.6.1` gameplay** | *Pending manual sign-off* (see [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md)) | **PENDING** |
