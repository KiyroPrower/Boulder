# Boulder v0.5.0 — .NET 10 LTS Runtime Compatibility Report

**Audit Date:** 2026-12-01  
**Host Environment:** Windows 11 Pro (`10.0.26300`, x64), AMD Ryzen 7 5700X3D (8C/16T), 31.17 GB RAM  
**Installed SDKs / Runtimes Tested:** `.NET SDK 10.0.400`, `.NET Runtime 10.0.11 LTS` (`Microsoft.NETCore.App 10.0.11`), `.NET Runtime 9.0.0` (bundled reference), `.NET Runtime 8.0.28`

---

## 1. Executive Decision

**Result: MIGRATED TO `.NET 10.0 LTS` (`net10.0`) — VERIFIED EMPIRICALLY.**

`.NET 9` reached end-of-life (EOL) on **November 10, 2026**. Rather than assuming compatibility from NuGet metadata alone, we built and executed an empirical prototype targeting `net10.0` against real `OTAPI.Upcoming 3.3.14` (Terraria `1.4.5.8`), `MonoMod.RuntimeDetour`, world generation, TCP protocol handshakes, collectible plugin `AssemblyLoadContext` hot-reload, and SQLite WAL storage.

**Migration succeeded cleanly across all 13 solution projects (`0` errors, `0` warnings, `24/24` automated tests passing) — with ONE mandatory transitive dependency override and ONE critical WorldGen stack-size fix discovered during real execution.**

---

## 2. Exact Blocker Discovered & How It Was Resolved

### 2.1 Naive `net10.0` Build Failure (`MonoMod.Core 1.2.2`)

`OTAPI.Upcoming 3.3.14` declares target framework `net9.0` with transitive dependency:

```text
OTAPI.Upcoming 3.3.14
  └─ MonoMod.RuntimeDetour 25.2.3
       └─ MonoMod.Core 1.2.2
```

When a project targeting `net10.0` references `OTAPI.Upcoming 3.3.14` directly without overriding `MonoMod.RuntimeDetour`, `MonoMod.Core 1.2.2`'s `buildTransitive/MonoMod.CheckTargetRuntime.targets` aborts compilation with an MSBuild `<Error>`:

> `MonoMod.Core and MonoMod.RuntimeDetour do not support the net10.0 runtime.`

### 2.2 Official Upstream Resolution (`MonoMod.RuntimeDetour 25.3.6` -> `MonoMod.Core 1.3.6`)

Inspecting NuGet and `MonoMod.CheckTargetRuntime.targets` in `MonoMod.Core >= 1.3.4` confirmed that MonoMod added **official `.NET 10.0` runtime support** (blocking only `TFMVersion > 10.0`).

Adding a single explicit package reference in `src/Boulder.Engine.Otapi/Boulder.Engine.Otapi.csproj`:

```xml
<PackageReference Include="OTAPI.Upcoming" Version="3.3.14" />
<PackageReference Include="MonoMod.RuntimeDetour" Version="25.3.6" />
```

resolves the following verified `.NET 10.0` dependency graph with **0 errors and 0 warnings**:

| Package | Resolved Version | Notes |
| :--- | :--- | :--- |
| `OTAPI.Upcoming` | `3.3.14` | Terraria `v1.4.5.8` (`curRelease = 326`), compiled for `net9.0`, runs cleanly on `.NET 10.0.11` |
| `MonoMod.RuntimeDetour` | `25.3.6` | Explicit upgrade from `25.2.3`; official `net10.0` support |
| `MonoMod.Core` | `1.3.6` | Official `net10.0` JIT/detour backend |
| `MonoMod.Utils` | `25.0.14` | Updated runtime helpers |
| `MonoMod.Backports` | `1.1.2` | Compatibility shims |
| `MonoMod.ILHelpers` | `1.1.0` | IL helpers |
| `ModFramework` | `1.1.15` | OTAPI static `HookEvents` runtime |
| `Mono.Cecil` | `0.11.6` | Assembly metadata/IL inspection |
| `MonoMod` | `22.7.31.1` | Legacy transitive ref from OTAPI |
| `Steamworks.NET` | `2024.8.0` | Transitive ref from OTAPI |
| `Newtonsoft.Json` | `13.0.3` | Transitive ref from OTAPI |
| `System.IO.Packaging` | `9.0.2` | Transitive ref from OTAPI |
| `Microsoft.Data.Sqlite` | `9.0.4` | Verified on `.NET 10.0.11` with WAL + concurrent async I/O |
| `SQLitePCLRaw.lib.e_sqlite3` | `2.1.14` | Native `e_sqlite3.dll` (pinned cleanly, zero NU1903 advisories) |

---

## 3. Empirical Runtime Verification Matrix (`.NET 10.0.11` LTS)

Every item below was executed live on `.NET 10.0.11` (not inferred from compile-time success):

| Verification Area | Method Executed | Result on `.NET 10.0.11` |
| :--- | :--- | :--- |
| Full 13-project build (`Boulder.sln -c Release`) | `dotnet build Boulder.sln -c Release` | **PASS** (`0` errors, `0` warnings) |
| Embedded OTAPI DLL resource resolution | `AssemblyLoadContext.Default.Resolving` loading `Ionic.Zip.CF.dll` / `ReLogic.dll` from `OTAPI.dll` manifest resources | **PASS** (required unconditional install in `OtapiServerEngine.EnsureOtapiEnvironment`) |
| `OTAPI.Hooks.*` static hooks | `Hooks.MessageBuffer.GetData`, `Hooks.NetMessage.SendData/SendBytes`, `Hooks.NPC.Spawn/Killed`, `Hooks.Main.CommandProcess` | **PASS** (real packets & NPC spawns captured live) |
| `MonoMod.RuntimeDetour` live detour execution | Installed and invoked `On.Terraria.Chat.ChatCommandProcessor.ProcessIncomingMessage`, `On.Terraria.Main.DoUpdate`, `On.Terraria.NetMessage.greetPlayer`, `On.Terraria.RemoteClient.Reset`, `On.Terraria.WorldGen.serverLoadWorld` | **PASS** (`Proof 1: ChatCommandProcessor detour invoked = True`; `WorldGen.serverLoadWorld` detour executed live) |
| Terraria `1.4.5.8` world creation (`-autocreate 1`) | Generated real 4200x1200 disposable `.wld` file (~2.94 MB, valid `relogic` header) | **PASS** (after fixing 1 MB ThreadPool stack overflow — see Section 4) |
| Terraria `1.4.5.8` world reload & save | Loaded saved `.wld`, executed `/save`, clean shutdown & reload | **PASS** |
| Real TCP Terraria protocol handshake | Sent `Packet 1 (ConnectRequest "Terraria326")` -> received `Packet 3 (ContinueConnecting, slot=0)` -> sent `Packet 68 + Packet 6` -> received `Packet 7 (WorldInfo)` | **PASS** |
| Boulder SDK plugins + Collectible ALC Hot-Reload | Loaded `Boulder.IntegrationProbe`, `Boulder.SamplePlugin`, `Boulder.WelcomePlugin`, `Boulder.HappinessRemoval` in collectible `PluginLoadContext`, hot-reloaded multiple times, verified unload & SQLite persistence | **PASS** |
| SQLite WAL (`Microsoft.Data.Sqlite 9.0.4`) | Concurrent reads, transactional writes, `plugin_kv`, accounts, bans, regions, SSC history | **PASS** |
| `Boulder.Launcher` (`Boulder.exe`) runtime selection | Updated launcher to require `shared/Microsoft.NETCore.App/10.*` before using bundled `./dotnet`, falling back to global `.NET 10` `dotnet` | **PASS** |

---

## 4. Real Runtime Caveats & Pitfalls Discovered During Testing

### 4.1 `WorldGen.nextCount` StackOverflowException on `.NET` ThreadPool Workers

During live `-autocreate 1` world generation on `.NET 10.0.11`, certain random world seeds triggered a fatal `StackOverflowException` (`ExitCode = -1073741571`) inside `Terraria.WorldGen.nextCount` -> `mfwh_nextCount`.

- **Root Cause:** OTAPI's ModFramework wraps every Terraria method with an outer hook dispatcher (`nextCount` -> `mfwh_nextCount`), doubling stack frame consumption during Terraria's deep recursive tile flood-fill pass. Meanwhile, `WorldGen.serverLoadWorld()` dispatches onto the default `.NET` ThreadPool (`1 MB` stack on Windows).
- **Fix Applied in Boulder v0.5.0:**
  1. `OtapiServerEngine` detours `On.Terraria.WorldGen.serverLoadWorld` to execute `WorldGen.serverLoadWorldCallBack()` on a dedicated `Thread` with a **16 MB stack** (`maxStackSize: 16 * 1024 * 1024`).
  2. `Boulder.Launcher` additionally sets `DOTNET_DefaultStackSize=400000` (4 MB hex) for the launched `Boulder.Server` process.

### 4.2 Terraria Protocol Version Alignment (`OTAPI 3.3.14` vs `3.3.15`)

Empirical inspection during v0.5.0 validation revealed an important ecosystem version distinction:

| Component | Terraria Version | Protocol (`curRelease`) |
| :--- | :--- | :--- |
| `OTAPI.Upcoming 3.3.14` (used by Boulder v0.5.0) | `v1.4.5.8` | `326` |
| `TShock 6.2.1` / `TSAPI 6.2.1` (latest on NuGet) | `v1.4.5.8` | `326` |
| `OTAPI.Upcoming 3.3.15` (latest on NuGet) | `v1.4.6.1` | `329` |
| Local Steam `Terraria.exe` (updated `2026-11-24`) | `v1.4.6.1` | `329` |

**Why Boulder v0.5.0 keeps `OTAPI.Upcoming 3.3.14` right now:**
- It matches `TShock 6.2.1` (`1.4.5.8`, protocol `326`) for exact apples-to-apples server benchmarking and legacy bridge compatibility.
- Upgrading Boulder to Terraria `1.4.6.1` (`curRelease = 329`) requires only bumping `<PackageReference Include="OTAPI.Upcoming" Version="3.3.15" />` (already verified to compile cleanly on `net10.0` with `MonoMod.RuntimeDetour 25.3.6` during prototype testing), once the user wants `1.4.6.1` Steam client parity rather than `TShock 6.2.1` (`1.4.5.8`) parity.

### 4.3 Optional TShock Compatibility Bridge on `.NET 10`

`TShock 6.2.1` and `TSAPI 6.2.1` were compiled targeting `net9.0`. While `.NET 10` is backward-compatible with `net9.0` assemblies in general, third-party legacy `ServerPlugins/*.dll` binaries compiled for TShock 6.x were not exhaustively re-tested under `.NET 10` during this v0.5.0 cycle (v0.5.0 focused strictly on **pure Boulder mode**, `EnableTShockPluginBridge = false`).
