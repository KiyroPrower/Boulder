# Boulder v0.5.0 — Engine Audit & Real-World Integration Report

**Audit Date:** 2026-12-01  
**Platform Version:** Boulder `v0.5.0` (`.NET 10.0.11 LTS`, `OTAPI.Upcoming 3.3.14`, `MonoMod.RuntimeDetour 25.3.6`)  
**Target Terraria Version:** `v1.4.5.8` (`curRelease = 326`)  
**Validation Status:** **PARTIALLY VALIDATED (PRE-SIGN-OFF — `v0.5.0-rc1`)** — Real OTAPI dedicated server boot, worldgen, world load/save, TCP protocol handshake (`Packet 1 -> 3 -> 68/6 -> 7`), live native plugin execution, and live hot-reload are **empirically proven** in pure Boulder mode (`EnableTShockPluginBridge = false`). **Mandatory graphical vanilla Terraria client acceptance testing remains PENDING** (see Section 6).

---

## 1. Solution Architecture Audit

Every project in `Boulder.sln` (13 projects) was inspected against actual runtime execution paths rather than interfaces or unit tests:

| Project | Role | Interacts with Real Terraria / OTAPI? | Honest Audit Classification |
| :--- | :--- | :--- | :--- |
| `src/Boulder.Engine.Otapi` | Direct OTAPI runtime engine (`OtapiServerEngine`, `OtapiPlayerAdapter`, `OtapiWorldAdapter`, optional `TShockCompatBridge`) | **YES (Direct)** | **Real engine integration** — directly invokes `Terraria.Program.LaunchGame`, `OTAPI.Hooks.*`, `On.Terraria.*` MonoMod detours, `Main.*`, `Netplay.*`, `WorldFile.*`, `NetMessage.*`. |
| `src/Boulder.Server` | Host executable (`Program.cs`, `BoulderCli.cs`) | **YES (Host bootstrap)** | **Real host** — initializes config, SQLite WAL, DI, `PluginManager`, `WebAdminHost`, prepares OTAPI environment, and launches `OtapiServerEngine.LaunchTerrariaDedicatedServer`. |
| `src/Boulder.Launcher` | Lightweight launcher (`Boulder.exe`) | Indirect (spawns `Boulder.Server.dll`) | **Real host launcher** — selects `.NET 10` runtime and sets `DOTNET_DefaultStackSize=400000` (4 MB). |
| `src/Boulder.Core` | Engine-agnostic runtime services (`PluginManager`, `EventBus`, `CommandRegistry`, `TickProfiler`, `PacketFirewallMiddleware`, `SpatialRegionIndex`, `PermissionService`, `SscService`, `BoulderConfig`, `TShockMigrator`) | Indirect (invoked by `OtapiServerEngine`) | **Real core runtime** — executes inside the live Terraria process for every packet, tick, command, region check, and plugin lifecycle event. |
| `src/Boulder.Protocol` | `SpanPacketReader`, `SpanPacketWriter`, `PacketPipeline`, `CommonPacketParsers`, `PacketId` | Indirect (fed live `MessageBuffer.readBuffer` & `NetMessage.SendBytes` spans) | **Real wire pipeline** — processes live inbound/outbound Terraria packet spans. |
| `src/Boulder.Storage` | Async SQLite WAL (`BoulderDatabase` + 6 repositories) | Indirect (persistent store for accounts, groups, bans, regions, SSC, `plugin_kv`) | **Real persistence layer** — verified live across hot-reloads and server restarts. |
| `src/Boulder.Sdk` | Public plugin contracts (`IBoulderPlugin`, `IBoulderServer`, `IBoulderPlayer`, `IWorld`, `ILowLevelAccess`, events, commands, services) | Contract only (zero OTAPI dependency) | **Abstraction layer** — backed by `OtapiServerEngine` / `OtapiPlayerAdapter` / `OtapiWorldAdapter` at runtime. |
| `src/Boulder.Web` | Pure `.NET` `HttpListener` Web Admin UI, Bearer REST API, WebSocket console | Indirect (queries/commands live `OtapiServerEngine` & `PluginManager`) | **Real management plane** — exercised live during v0.5.0 pure-Boulder validation. |
| `plugins/Boulder.IntegrationProbe` | v0.5.0 engine & plugin validation probe | Via `Boulder.Sdk` on real OTAPI runtime | **Real native plugin** — verified live inside running Terraria `1.4.5.8` process. |
| `plugins/Boulder.HappinessRemoval`, `Boulder.SamplePlugin`, `Boulder.WelcomePlugin` | Native reference/QoL plugins | Via `Boulder.Sdk` | Verified in collectible ALC tests (`HappinessRemoval` also previously tested in bridged mode). |
| `tests/Boulder.Tests` | 24 automated xUnit tests | **NO (Harness / Component tests)** | **Automated regression tests only** — explicitly NOT treated as proof of Terraria gameplay. |

> **Note:** Boulder does not have a separate `Boulder.Runtime` project; runtime hosting and plugin orchestration live in `Boulder.Core` (`PluginManager`, `EventBus`, `CommandRegistry`, `TickProfiler`, `PluginScheduler`) + `Boulder.Engine.Otapi` + `Boulder.Server`.

---

## 2. How Terraria & OTAPI Are Initialized in Pure Boulder Mode

Exact verified call chain when `Boulder.Server.dll` starts with `Compat.EnableTShockPluginBridge = false`:

1. `Program.Main` loads & validates `boulder.json` (fails cleanly with exit code `2` and line/byte diagnostics on invalid JSON).
2. `BoulderDatabase` opens SQLite in WAL mode and initializes schema (fails cleanly with exit code `3` on I/O or permission error).
3. `OtapiServerEngine.PrepareEnvironment(args)` runs **before any native plugin `OnEnableAsync`**:
   - Installs `AssemblyLoadContext.Default.Resolving` and `AppDomain.CurrentDomain.AssemblyResolve` to extract embedded DLLs (`Ionic.Zip.CF.dll`, `ReLogic.dll`, etc.) directly from `typeof(Terraria.Program).Assembly` manifest resources.
   - Initializes `Terraria.Program.SavePath` (honoring `-savedirectory` or `ReLogic.OS.Platform.Get<IPathService>().GetStoragePath("Terraria")`), preventing `Terraria.Main..cctor()` from throwing `ArgumentNullException`.
4. `PluginManager.LoadAllFromDirectoryAsync()` discovers `plugin.json` manifests and standalone DLLs, resolves topological dependencies via Kahn's algorithm, and enables each plugin in its own collectible `PluginLoadContext`.
5. `OtapiServerEngine.LaunchTerrariaDedicatedServer(args)` merges config flags (`-port`, `-maxplayers`, `-pass`, `-world`) with CLI arguments (CLI takes precedence), installs direct OTAPI hooks + `MonoMod.RuntimeDetour` hooks, and calls **`Terraria.Program.LaunchGame(mergedArgs)`**.
6. `Terraria.Program.LaunchGame` runs `LaunchOTAPI()` -> `Main.dedServ = true` -> `LaunchInitializer.LoadParameters(main)` -> `main.DedServ()`, which creates or loads the `.wld` file via our 16 MB stack `On.Terraria.WorldGen.serverLoadWorld` detour, starts `Netplay.StartServer()` TCP listener, and enters Terraria's native dedicated server loop.

---

## 3. Critical Pure-Engine Bugs Uncovered & Fixed During v0.5.0 Audit

Running **pure Boulder** (`EnableTShockPluginBridge = false`) exposed **five genuine engine bugs** that had been masked in v0.4.1 by unit-test stubs or by `TShockCompatBridge`:

| # | Severity | Real Bug Discovered in Audit | Root Cause | Fix Implemented in v0.5.0 |
| :--- | :--- | :--- | :--- | :--- |
| **1** | **Fatal Crash** | Pure Boulder crashed immediately on boot with `TypeInitializationException: ArgumentNullException (path1)` inside `Terraria.Main..cctor()` | `Terraria.Program.SavePath` was only set by `TSAPI.PrepareSavePath` when the TShock bridge was active; native plugins calling `GetWorldSummary()` in `OnEnableAsync` or `InstallOtapiHooks()` triggered `Main..cctor()` while `SavePath == null`. | Added `OtapiServerEngine.PrepareEnvironment()` called before plugin load + guarded `GetWorldSummary()` while `!_isRunning`. |
| **2** | **Fatal Crash** | Embedded OTAPI dependencies (`Ionic.Zip.CF.dll`) could fail to resolve in pure Boulder mode | Embedded-resource `AssemblyResolve` handler previously lived only inside `TShockCompatBridge`. | Installed OTAPI embedded-resource resolver unconditionally in `OtapiServerEngine`. |
| **3** | **Fatal Crash** | `StackOverflowException` (`ExitCode = -1073741571`) during `-autocreate 1` world generation (`WorldGen.nextCount` -> `mfwh_nextCount`) | OTAPI double-frames recursive flood-fill passes on the 1 MB `.NET` ThreadPool worker stack used by `WorldGen.serverLoadWorld()`. | Detoured `On.Terraria.WorldGen.serverLoadWorld` onto a dedicated **16 MB stack thread** + set `DOTNET_DefaultStackSize=400000` in `Boulder.Launcher`. |
| **4** | **Silent Engine Bug** | `ServerTickEvent` and `TickProfiler` recorded `0` ticks whenever 0 players were connected | Decompiling `Terraria.Main.mfwh_DedServ()` proved `Update()`/`DoUpdate()` ONLY runs when `Netplay.HasFullyConnectedClients == true`; when idle, Terraria only invokes `Main.OnTickForThirdPartySoftwareOnly`. | Wired `OnThirdPartyTick` for idle ticks + `_inDoUpdate` guard to prevent double-counting when players are connected. |
| **5** | **Gameplay Bug** | Vanilla players in pure Boulder could not break or place ANY tiles out-of-the-box | Default `guest` RBAC group omits `boulder.build`, yet `OnOtapiGetData` enforced `player.HasPermission("boulder.build")` even when `Security.RequireLoginToBuild == false`. | Enforced `boulder.build` gate only when `Security.RequireLoginToBuild == true` (while spatial region protection & `TileEditEvent` remain active always). |
| **6** | **I/O / Chat Bugs** | Double world save on `/stop`; modified chat lost player identity; throwing packet middleware lacked `try/catch` | `RequestShutdown()` saved explicitly AND left `Netplay.SaveOnServerExit = true`; `OnTerrariaIncomingChat` broadcast as system author `255`; `PacketPipeline.Execute` had no exception guard. | Single exit save via `Netplay.SaveOnServerExit = true`; chat mutates `message.Text` & calls `message.Consume()`; isolated `try/catch` + slow watchdog in `PacketPipeline` & `EventBus`. |

---

## 4. Component-by-Component Honesty Matrix (Real Verified vs Wired-Pending-Client vs Stub)

| Feature / Event | Engine Hook / Wire Source | Verified Live in Pure OTAPI Process? | Verified with Graphical Vanilla Client? |
| :--- | :--- | :--- | :--- |
| Server boot & OTAPI init (`1.4.5.8`) | `Terraria.Program.LaunchGame` + `EnsureOtapiEnvironment` | **YES** (Boot #1 `37.3s` w/ worldgen, Boot #2 `4.6s` reload) | Pending |
| World creation (`-autocreate 1`) | `WorldGen.serverLoadWorld` (16 MB stack detour) | **YES** (`ValidationWorld.wld`, `4200x1200`, `2,921,768` bytes, header `326 / relogic`) | Pending |
| World load & save (`/save`, exit save) | `WorldFile.LoadWorld` / `WorldFile.SaveWorld` | **YES** (`/save` = `446 ms`, exit code `0`, SHA-256 & reload verified) | Pending |
| TCP listener & Terraria protocol framing | `Netplay.StartServer` + `MessageBuffer.GetData` | **YES** (`Packet 1 "Terraria326"` -> `Packet 3 slot 0` -> `Packet 68/6` -> `Packet 7 WorldInfo`) | Pending |
| Inbound/Outbound packet pipeline & Firewall | `Hooks.MessageBuffer.GetData`, `Hooks.NetMessage.SendBytes` | **YES** (`5` live handshake packets observed by `IntegrationProbe`) | Pending |
| Weather crash guard (1.4.5 `UpdateWeather`) | `Hooks.NetMessage.SendData` (before `Packet 7`) + per-tick | **YES** (wired & ran on `Packet 7` + every tick; previously verified vs user crash in v0.4.1 bridged mode) | Pending pure mode |
| `ServerTickEvent` + `TickProfiler` (`Avg/P50/P95/P99/Max`) | `On.Terraria.Main.DoUpdate` + `Main.OnTickForThirdPartySoftwareOnly` | **YES** (idle ticks verified live; `DoUpdate` 60 TPS path requires connected client) | Pending (`DoUpdate` active path) |
| `NpcSpawnEvent` / `NpcKilledEvent` | `Hooks.NPC.Spawn`, `Hooks.NPC.Killed` | **PARTIAL** (`NpcSpawnEvent` fired `2` real spawns live on world load; `NpcKilledEvent` wired, untested live) | Pending |
| `IWorld` (`GetTile`, `SyncTileSquare`, `SetTile`, `ClearTile`) | `Main.tile[x,y]` + `NetMessage.SendTileSquare` | **PARTIAL** (`GetTile` + `SyncTileSquare` verified live on `(2104, 276)`) | Pending visual sync check |
| `PlayerJoiningEvent` / `PlayerJoinedEvent` / `PlayerLeftEvent` | `On.Terraria.NetMessage.greetPlayer`, `On.Terraria.RemoteClient.Reset` | **WIRED, NOT EXERCISED LIVE** (handshake probe stopped at `Packet 7` before full spawn/greet) | **PENDING GRAPHICAL CLIENT** |
| `TileEditEvent` + O(1) Spatial Regions | `Hooks.MessageBuffer.GetData` (`PacketId.TileEdit = 17`, layout verified byte-for-byte against OTAPI `MessageBuffer` case 17) | **WIRED, NOT EXERCISED LIVE** (unit-tested in `SpatialRegionIndexTests`) | **PENDING GRAPHICAL CLIENT** |
| `PlayerChatEvent` + In-game `/` commands | `On.Terraria.Chat.ChatCommandProcessor.ProcessIncomingMessage` | **PARTIAL** (MonoMod detour execution verified on `.NET 10`; live player chat untested) | **PENDING GRAPHICAL CLIENT** |
| `IBoulderPlayer` gameplay actions (`Heal`, `Teleport`, `Kick`, `SendMessage`, `SSC`) | `OtapiPlayerAdapter` -> `Terraria.Player`, `NetMessage.SendData`, `ChatHelper` | **WIRED, NOT EXERCISED LIVE** (unit/mock tested only) | **PENDING GRAPHICAL CLIENT** |
| Hardmode spread / Meteor toggles | `Hooks.WorldGen.HardmodeTileUpdate`, `Hooks.WorldGen.Meteor` | **WIRED, NOT EXERCISED LIVE** | Pending |

---

## 5. Exact Automated Live Validation Output (Disposable World)

Executed via `validate_pure_boulder.ps1` against pure Boulder `v0.5.0` (`.NET 10.0.11`, `EnableTShockPluginBridge = false`, disposable world in `%TEMP%\boulder_v05_validation\save\ValidationWorld.wld`; zero user worlds touched):

```text
CorruptConfig ExitCode=2 | Invalid JSON ... (line 1, byte 29)
Doctor ExitCode=0 | Runtime: .NET 10.0.11 (X64) | HEALTHY (0 issues).
Boot #1 (WorldGen + Start) listening on TCP 17777 in 37295.1 ms!
Handshake Step 1: Sent Packet 1 ('Terraria326') -> Received bytes=5 packetId=3 slot=0
Handshake Step 2: Sent Packet 68 + Packet 6 -> Received server packet IDs: [7] (7=WorldInfo)
Probe Status (Load #1): === IntegrationProbe [d0a86341] (load #1) === | World: ValidationWorld (4200x1200) | Ticks: 171 (duplicates=0) | Packets: 5 | Players: joined=0, left=0 | Tiles: 0 | Chat: 0 | NPCs: spawn=2, kill=0
Probe Mutate Tile: [IntegrationProbe] Mutation OK: tile:synced(2104,276,active=False,type=0)
Probe Mutate Broadcast: [IntegrationProbe] Mutation OK: broadcast:sent(instance=d0a86341,load=1)
Live Hot-Reload #1: success=True msg=Hot-reloaded 'Boulder Integration Probe' v0.5.0 (#1, old ALC scheduled for GC).
Live Hot-Reload #2: success=True msg=Hot-reloaded 'Boulder Integration Probe' v0.5.0 (#2, old ALC scheduled for GC).
Probe Status (Load #3): === IntegrationProbe [d929797d] (load #3) === | World: ValidationWorld (4200x1200) | Ticks: 30 (duplicates=0) | Packets: 0 | LastMutation: 07:30:41Z broadcast:sent(instance=d0a86341,load=1)
Probe Storage: keys=[probe.last_disable_utc, probe.last_mutation, probe.load_count, probe.total_ticks_all_sessions] loadCount=3 persistedTicks=206
SaveWorld via /save: 446ms | Saving world... | World saved successfully.
Boot #1 ExitCode=0 | WorldBytes=2921768
World Header Verification: version=326 magic='relogic' sha256=2412DFE6C9C9A892007F30DEFF8CBAB7AAF74F0A8B03716C7BD230C266AA9016
Boot #2 (Reload Existing World) listening in 4648.2 ms!
Probe Status After Restart (Load #4): === IntegrationProbe [0c98ace0] (load #4) === | World: ValidationWorld (4200x1200) | Ticks: 74 (duplicates=0)
Boot #2 ExitCode=0 | WorldBytesAfterRestart=2921768
```

---

## 6. Mandatory Graphical Vanilla Client Acceptance — Explicit Blocker & Checklist

**CRITICAL HONESTY STATEMENT:** Per Section 3 and Section 9 of the v0.5.0 mandate, **TCP handshake probes and xUnit tests do NOT constitute proof of vanilla Terraria gameplay.**

### Blocker Recorded

1. **No automated GUI player:** An automated CLI agent cannot operate a graphical DirectX/XNA Terraria game window to walk, mine tiles, open inventory, drop/pick up items, and visually verify client rendering.
2. **Local Steam client version mismatch:** The locally installed Steam client at `C:\Program Files (x86)\Steam\steamapps\common\Terraria\Terraria.exe` was updated on `2026-11-24` to **`v1.4.6.1` (`curRelease = 329`)**, whereas Boulder `v0.5.0` and `TShock 6.2.1` run `OTAPI.Upcoming 3.3.14` (**`v1.4.5.8`**, `curRelease = 326`).
   - **To complete sign-off with a `1.4.5.8` vanilla client:** Launch pure Boulder on a disposable world (`Boulder.Server.dll -autocreate 1 -world "%TEMP%\BoulderTest.wld" -port 7777 -noupnp`) with `Boulder.IntegrationProbe` in `plugins/`.
   - **To complete sign-off with Steam `1.4.6.1`:** Bump `OTAPI.Upcoming` from `3.3.14` to `3.3.15` in `Boulder.Engine.Otapi.csproj` (already verified to compile cleanly on `net10.0` with `MonoMod.RuntimeDetour 25.3.6`) and rebuild.

### Required User Sign-Off Checklist (Currently PENDING)

- [ ] Launch pure Boulder (`EnableTShockPluginBridge = false`) on a disposable world
- [ ] Connect graphical vanilla Terraria client (matching version)
- [ ] Verify full handshake & world tile download without client errors
- [ ] Spawn into world & confirm `IntegrationProbe` logs `PlayerJoined` with accurate HP/coordinates
- [ ] Move around world and confirm smooth 60 TPS (`OnTerrariaDoUpdate` active path)
- [ ] Break & place tiles — confirm `IntegrationProbe` logs `TileEdit` and tiles persist
- [ ] Open inventory, move/drop/pick up items
- [ ] Send chat message & run `/probe status` and `/probe mutate heal`
- [ ] Disconnect (`PlayerLeft` logged) and reconnect cleanly
- [ ] Execute `/save` and `/stop`, restart server, reconnect, and verify placed/broken tiles persisted intact

**Until this checklist is executed and confirmed with a graphical vanilla Terraria client, Boulder `v0.5.0` remains `v0.5.0-rc1` (not formally declared fully validated).**
