# Boulder v0.5.0-rc2 — .NET 10 LTS Runtime Compatibility Report

**Audit Date:** 2026-12-01  
**Host Environment:** Windows 11 Pro (`10.0.26300`, x64), AMD Ryzen 7 5700X3D (8C/16T), 31.17 GB RAM  
**Verified Target Runtime:** **`.NET 10.0.15 LTS`** (`Microsoft.NETCore.App 10.0.15`, `.NET SDK 10.0.404`, installed user-locally in `%LOCALAPPDATA%\Microsoft\dotnet`, alongside system `.NET 10.0.11` / `SDK 10.0.400`)  
**Comparison Runtime (TShock 6.2.1 Baseline):** `.NET 9.0.0` (EOL November 10, 2026)

---

## 1. Executive Decision

**Status: UPDATED & VERIFIED ON `.NET 10.0.15 LTS` (`SDK 10.0.404`) — ZERO MIGRATION TO `.NET 11`.**

Boulder v0.5.0-rc2 builds and passes all `31/31` automated tests and live OTAPI validations on the December 1, 2026 reference `.NET 10` patch (**`10.0.15` / `SDK 10.0.404`**) across **both** `OTAPI.Upcoming 3.3.14` (Terraria `1.4.5.8`) and `OTAPI.Upcoming 3.3.15` (Terraria `1.4.6.1`).

---

## 2. Dependency Resolution & Transitive Graph on `.NET 10.0.15`

`OTAPI.Upcoming` (`3.3.14` and `3.3.15`) both declare `net9.0` with transitive `MonoMod.RuntimeDetour 25.2.3` -> `MonoMod.Core 1.2.2`, which blocks `net10.0` at compile time via `MonoMod.CheckTargetRuntime.targets`.

Explicitly upgrading `MonoMod.RuntimeDetour` to **`25.3.6`** in `src/Boulder.Engine.Otapi/Boulder.Engine.Otapi.csproj` pulls `MonoMod.Core 1.3.6` (official `.NET 10.0` support) cleanly:

| Package | Resolved Version | Role & Verification on `.NET 10.0.15` |
| :--- | :--- | :--- |
| `OTAPI.Upcoming` | `3.3.15` (`1.4.6.1`, Env B) / `3.3.14` (`1.4.5.8`, Env A) | Dual-targeted via `BoulderTerrariaTarget`; compiles & boots cleanly on `.NET 10.0.15` |
| `MonoMod.RuntimeDetour` | `25.3.6` | Official `net10.0` detour engine; verified live (`DoUpdate`, `greetPlayer`, `Reset`, `ChatCommandProcessor`, `serverLoadWorld`, `clearWorld`) |
| `MonoMod.Core` | `1.3.6` | Official `net10.0` JIT detour backend |
| `MonoMod.Utils` / `Backports` / `ILHelpers` | `25.0.14` / `1.1.2` / `1.1.0` | Verified clean |
| `ModFramework` | `1.1.15` | `DefaultCollection<ITile>.OnCreateCollection` verified live with `CompactTileStorage` |
| `Mono.Cecil` | `0.11.6` | Transitive of `ModFramework` / `MonoMod` |
| `Microsoft.Data.Sqlite` | `9.0.4` | Async SQLite WAL verified on `.NET 10.0.15` |
| `SQLitePCLRaw.lib.e_sqlite3` | `2.1.14` | Native SQLite binary (zero NU1903 advisories) |
| `Microsoft.Extensions.DependencyInjection` / `Logging` | `9.0.4` | Verified clean |

---

## 3. Empirical Runtime Verification Matrix (`.NET 10.0.15 LTS`)

| Subsystem | Verification Executed | Result |
| :--- | :--- | :---: |
| Solution Build (`13` projects, `OTAPI 3.3.15` & `3.3.14`) | `dotnet build Boulder.sln -c Release` (`SDK 10.0.404`) | **PASS (`0` errors, `0` warnings)** |
| Automated Test Suite (`31` xUnit tests) | `dotnet test` on `64-bit .NET 10.0.15` (`707 ms`) | **PASS (`31/31`)** |
| `Boulder.Launcher` (`Boulder.exe`) | Updated lookup order: bundled `./dotnet` (if `10.*`) -> user-local `%LOCALAPPDATA%\Microsoft\dotnet` (`10.0.15`) -> system `PATH` `dotnet`; sets `DOTNET_DefaultStackSize=400000` | **PASS** |
| Collectible `AssemblyLoadContext` Plugin Hot-Reload | `Boulder.IntegrationProbe`, `Boulder.SamplePlugin`, `Boulder.WelcomePlugin`, `Boulder.HappinessRemoval` compiled on `net10.0` loaded, hot-reloaded ×2 live, unloaded cleanly | **PASS** |
| Clean-Room `CompactTileStorage` on `.NET 10.0.15` | Small (`4201×1201 = 67.36 MiB`) & Large (`8401×2401 = 269.31 MiB`) live worlds with `0` GC references in tile buffer | **PASS** |
| Terraria `1.4.6.1` GNS Native Guard (`x64`) | Probes `NativeLibrary.TryLoad("GNS_Wrapper")` and cleanly disables `Netplay.UseGNS` when x64 binary absent | **PASS** |
| `WorldGen.serverLoadWorld` 16 MB Stack Detour | Prevents OTAPI `WorldGen.nextCount` `StackOverflowException` on Small & Large world generation | **PASS** |

---

## 4. Environment Notes

- Global system installation (`C:\Program Files\dotnet`) remains `.NET 10.0.11` / `SDK 10.0.400` because this shell is non-elevated (`IsAdmin=False`); official Microsoft `dotnet-install.ps1` cleanly installed **`.NET SDK 10.0.404` + `.NET Runtime 10.0.15`** user-locally at `C:\Users\Casa\AppData\Local\Microsoft\dotnet` without requiring UAC elevation or modifying system-wide runtimes.
- `Boulder.Launcher` automatically detects and prefers `%LOCALAPPDATA%\Microsoft\dotnet` when `.NET 10` is present there.
