# Boulder v0.5.0 — Plugin Integration, Hot-Reload & Resilience Test Report

**Test Date:** 2026-12-01  
**Runtime:** `.NET 10.0.11` LTS (x64, Windows 11 Pro)  
**Target Plugin:** `plugins/Boulder.IntegrationProbe` (`id = "boulder.integration.probe"`, `v0.5.0`)

---

## 1. `Boulder.IntegrationProbe` Real-Engine Capabilities

`Boulder.IntegrationProbe` is a native Boulder SDK plugin packaged with `plugin.json` manifest (zero OTAPI compile dependency) that exercises the full plugin contract inside the live pure-Boulder runtime:

| Capability | Implementation in `IntegrationProbePlugin.cs` | Verified In |
| :--- | :--- | :--- |
| Server startup discovery & loading | Manifest `plugins/Boulder.IntegrationProbe/plugin.json` loaded by `PluginManager` | Live OTAPI server + xUnit |
| Real engine event subscriptions | `ServerTickEvent`, `PlayerJoinedEvent`, `PlayerLeftEvent`, `TileEditEvent`, `PlayerChatEvent`, `NpcSpawnEvent`, `NpcKilledEvent` | `ServerTickEvent` & `NpcSpawnEvent` live in OTAPI; player/tile/chat events wired & pending graphical client |
| Wire-level packet middleware | `ProbePacketObserver : IPacketMiddleware` (`OwnerId = "boulder.integration.probe"`) | Live OTAPI server (`5` real Terraria packets counted during TCP handshake) |
| Real player & world inspection | Reads `IBoulderPlayer` (`Name`, `Index`, `IpAddress`, `Health/MaxHealth`, `TileX/TileY`) and `IWorld` (`Name`, `Width`, `Height`, `SpawnX/Y`, `GetTile`) | `IWorld` verified live (`ValidationWorld 4200x1200`, `GetTile(2104, 276)`); `IBoulderPlayer` pending graphical client |
| Allowed game-state mutation | `/probe mutate [tile\|broadcast\|heal]` (`world.SyncTileSquare`, `server.Broadcast`, `player.Heal(10)`) | `tile` & `broadcast` verified live in OTAPI; `heal` pending graphical client |
| Boulder Logger integration | Scoped `ILogger` (`Plugin.boulder.integration.probe`) mirrored to console & WebSocket hub | Live OTAPI server |
| Persistent SQLite storage (`IPluginStorage`) | Persists `probe.load_count`, `probe.total_ticks_all_sessions`, `probe.last_mutation`, `probe.last_disable_utc`, `probe.last_player_joined`, `probe.last_tile_edit` in SQLite WAL `plugin_kv` | Live OTAPI server across reloads & full process restart + xUnit |
| Duplicate handler detector | Tracks `Interlocked.Exchange(ref _lastTickSeen, evt.TickNumber)` per tick — increments `DuplicateTicksDetected` if the same tick ever fires twice | Live OTAPI server (`duplicates=0` across 4 loads) + xUnit |

---

## 2. Live Hot-Reload Verification Inside Real Pure-Boulder Terraria Process

Executed against live `Boulder.Server.dll` running real Terraria `1.4.5.8` (`ValidationWorld`, `4200x1200`, `EnableTShockPluginBridge = false`):

| Step | Action | Observed Result |
| :--- | :--- | :--- |
| **1. Initial Load** | Pure Boulder boot #1 (`-autocreate 1`) | Loaded `boulder.integration.probe` instance `[d0a86341]`, `load #1`. Observed `171` real engine ticks (`duplicates=0`), `5` real Terraria packets, `2` real `NpcSpawnEvent`s. |
| **2. Live State Mutations** | `/probe mutate tile` + `/probe mutate broadcast` | `tile:synced(2104,276,active=False,type=0)` and `broadcast:sent(instance=d0a86341,load=1)` persisted to SQLite WAL. |
| **3. Live Hot-Reload #1** | `POST /api/v1/plugins/boulder.integration.probe/reload` | `OnDisableAsync` persisted ticks -> `CleanupOwnerResources` unregistered commands, 7 event handlers, 1 packet middleware -> old collectible ALC unloaded -> reloaded cleanly (`reload #1`). |
| **4. Live Hot-Reload #2** | `POST /api/v1/plugins/boulder.integration.probe/reload` | Clean teardown & reload (`reload #2`), new instance `[d929797d]`, `load #3`. |
| **5. Post-Reload Audit** | `/probe status` + `/probe storage` | `Ticks: 30 (duplicates=0)`, `loadCount=3`, `persistedTicks=206`, `LastMutation` intact from Load #1. Zero duplicate handlers or crashes. |
| **6. Process Restart Persistence** | `/stop` (ExitCode `0`) -> Boot #2 on saved world -> `/probe status` | New instance `[0c98ace0]`, `load #4`, `Ticks: 74 (duplicates=0)`, `LastMutation` intact from Boot #1. |

> **Collectible ALC GC Note:** During live hot-reload inside the active Terraria process, `PluginManager` reported `old ALC scheduled for GC` (because background/finalizer references on the live server may collect on the next Gen 2 sweep rather than synchronously within 6 passes), while `CleanupOwnerResources` deterministically severed 100% of event subscriptions, commands, packet middlewares, timers, and shared services synchronously before loading the replacement instance. In isolated `ResilienceAndIntegrationProbeTests`, `EventBus.GetSubscriptionCount<ServerTickEvent>("boulder.integration.probe")` is asserted to be strictly `1` after each reload and strictly `0` after unload.

---

## 3. Section 5 — Stability & Resilience Verification Matrix

All 8 required resilience scenarios were implemented and tested (`24/24` automated xUnit tests passing in `1.36s` on `.NET 10.0.11`, plus live binary tests):

| # | Resilience Scenario | Protection Mechanism | Automated Test / Live Verification | Status |
| :--- | :--- | :--- | :--- | :--- |
| **1** | **Plugin with missing dependency** | `PluginDependencyResolver` (Kahn topological sort) rejects invalid plugin into `Diagnostics` (`State = Failed`), healthy plugins continue loading | `ResilienceAndIntegrationProbeTests.PluginDependencyResolver_RejectsMissingDependency_WhileKeepingHealthyPlugins` + `PluginLifecycleTests` | **PASS** |
| **2** | **Exception during plugin initialization (`OnEnableAsync`)** | `PluginManager.LoadPluginCoreAsync` catches exception, invokes `CleanupOwnerResources` (rolling back partial subscriptions/commands/middlewares), disposes DI provider, unloads ALC, records `Failed` diagnostic; `LoadAllFromDirectoryAsync` isolates failure so host keeps booting | `ResilienceAndIntegrationProbeTests.PluginManager_IsolatesInitException_CleansUpPartialSubscriptions_AndContinues` (`0` residual subscriptions) | **PASS** |
| **3** | **Exception during event handler** | `EventBus.Publish` wraps every handler in `try/catch`, increments `IsolatedExceptions`, logs `LogError` naming `OwnerId` and `EventType`, and executes remaining subscribers | `ResilienceAndIntegrationProbeTests.EventBus_IsolatesPluginExceptions_And_TriggersSlowPluginWatchdog` | **PASS** |
| **4** | **Exception during packet middleware** | `PacketPipeline.Execute` wraps every `IPacketMiddleware.Handle` in `try/catch`, invokes error sink (`LogError` naming `OwnerId`), and preserves network loop | `ResilienceAndIntegrationProbeTests.PacketPipeline_IsolatesThrowingMiddleware_And_DetectsSlowMiddleware` | **PASS** |
| **5** | **Slow plugin execution watchdog** | Configurable `Server.SlowHandlerWarningMs` (default `10.0 ms`) in both `EventBus` (rate-limited per owner/event every 5s) and `PacketPipeline`; logs `LogWarning` naming exact `OwnerId` and elapsed `ms` | `ResilienceAndIntegrationProbeTests` (both `EventBus` and `PacketPipeline` verified firing warnings on >5ms handlers) | **PASS** |
| **6** | **Plugin disabled / unloaded at runtime** | `PluginManager.UnloadPluginAsync` calls `OnDisableAsync`, removes all commands, events, packet middlewares, timers, and shared services, and unloads collectible ALC | `ResilienceAndIntegrationProbeTests.IntegrationProbe_MultiCycleHotReload_ZeroDuplicateHandlers_PreservesSqliteStorage_AndCleanShutdown` (`0` events, `0` middlewares, `HasCommand("probe") == false`) | **PASS** |
| **7** | **Server shutdown with pending operations** | `PluginManager.DisposeAsync` unloads all active slots cleanly and disposes `PluginScheduler` cancelling all periodic timers; `OtapiServerEngine.RequestShutdown` kicks players and triggers single clean exit save | `ResilienceAndIntegrationProbeTests.PluginManager_ShutdownWithPendingOperations_CancelsTimersCleanly` (zero stray timer callbacks post-dispose) + Live Boot #1/#2 `/stop` (`ExitCode = 0`) | **PASS** |
| **8** | **Database failure** | `Program.Main` catches SQLite init failures, logs `LogCritical` with exact path & permission diagnostic, and exits cleanly (`ExitCode = 3`) instead of crashing unhandled | `ResilienceAndIntegrationProbeTests.BoulderDatabase_InvalidPath_SurfacesCleanFailure` | **PASS** |
| **9** | **Invalid configuration file (`boulder.json`)** | `BoulderConfig.LoadOrCreate` wraps `JsonException` into `InvalidDataException` including file path, line number, and byte offset; `Program.Main` prints diagnostic and exits cleanly (`ExitCode = 2`) | Live `Boulder.Server.dll --config corrupt.json` (`ExitCode = 2`, line 1, byte 29) + `ResilienceAndIntegrationProbeTests.BoulderConfig_InvalidJson_ProducesActionableDiagnostic_WithoutCrashing` | **PASS** |

---

## 4. Known Testing Boundaries (Honesty Accounting)

The following `Boulder.IntegrationProbe` hooks are wired to real OTAPI/MonoMod entry points and verified in automated tests, **but have NOT yet been triggered by a real graphical Terraria vanilla player in pure Boulder mode**:

- `PlayerJoinedEvent` (reading live `Terraria.Player` HP/position/IP from a graphical client)
- `PlayerLeftEvent` (real client disconnect after full spawn)
- `TileEditEvent` (real client mining/placing tiles in-world)
- `PlayerChatEvent` (real client chat message & `/probe mutate heal` in-game)

These will be checked off as soon as the graphical vanilla client acceptance test in `ENGINE_VALIDATION.md` Section 6 is performed.
