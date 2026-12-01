# Boulder API 2.0 — Empirical Engine & SDK Audit

- **Date:** 2026-12-01
- **Branch:** `feat/api-2.0`
- **Targets Audited:**
  - Terraria `1.4.5.8` (Release `326`) via `OTAPI.Upcoming 3.3.14`
  - Terraria `1.4.6.1` (Release `329`) via `OTAPI.Upcoming 3.3.15`
  - `MonoMod.RuntimeDetour 25.3.6` / `MonoMod.Core 1.3.6` on `.NET 10.0.15 LTS`
  - `TSAPI 6.2.1` and `TShock 6.2.1` (public surface audit only; zero GPL-3.0 code copied)
  - Existing `Boulder.Sdk` v1.0 (`22` source files, `4` official/sample plugins)

---

> **Corrections after the engine wiring.** Section 3 was written before implementation and overstates it. What exists is described in [`docs/api2/API_2_0_GUIDE.md`](../api2/API_2_0_GUIDE.md), which takes precedence:
> - There is no `IPacketFilter` type (filters are the `PacketFilterCallback` delegate) and no typed packet builders. Inbound replacements must keep the packet length.
> - Not every event is engine-backed in the same way: some cannot cancel or modify, and `ItemCraftEvent` is never raised.
> - "0 ns idle overhead" means high-frequency detours are not attached without a subscriber; it was not benchmarked. The packet path always runs.
> - The TShock/TSAPI column comes from a public-surface review. Statements that TShock **lacks** a capability were not verified against its source: treat them as unverified. TSAPI plugins can use `On.Terraria.*`, `IL.Terraria.*`, MonoMod, and all of `Terraria.*`.

## 1. Existing `Boulder.Sdk` v1.0 Surface & Backward-Compatibility Impact Analysis

### 1.1 Public Contracts Audited (Zero OTAPI Dependency)

| Area | Existing Public Types | Used by Existing Plugins | Compatibility Strategy |
| :--- | :--- | :--- | :--- |
| Core Host | `IBoulderServer`, `IBoulderPlayer`, `ICommandSender`, `WorldSummary` | `WelcomePlugin`, `SamplePlugin`, `HappinessRemoval`, `IntegrationProbe` | Preserve every existing member unchanged; add API 2.0 capabilities strictly via additive default interface members or companion interfaces. |
| Plugin Lifecycle | `IBoulderPlugin`, `BoulderPluginBase`, `IPluginContext`, `PluginMetadata`, `PluginManifest`, `PluginLifecycleState`, `PluginDiagnostic` | All 4 plugins | Keep `IBoulderPlugin` & `BoulderPluginBase` binary-compatible; extend `IPluginContext` with additive default members and `PluginManifest` with optional capability fields. |
| Events | `BoulderEvent`, `CancellableBoulderEvent`, `EventPriority`, `IEventBus`, `ServerEvents` (`9` event classes) | `WelcomePlugin`, `SamplePlugin`, `HappinessRemoval`, `IntegrationProbe` | Keep all 9 v1.0 events and `EventBus.Subscribe/Publish` unchanged; implement `ICancellableEvent` on `CancellableBoulderEvent`; add `EventExecutionContext` to `BoulderEvent` and 70+ engine-backed API 2.0 events. |
| Engine Abstractions | `IWorld`, `INpc`, `IProjectile`, `ILowLevelAccess`, `TileSnapshot` | `IntegrationProbe`, `SamplePlugin` | Keep v1.0 members intact; extend via additive default methods and new managers (`IItemManager`, `IProjectileManager`, `IGameplayRulesEngine`). |
| Services & Commands | `IPermissionService`, `IPluginStorage`, `IRegionService`, `IServiceRegistry`, `ICommandRegistry`, `CommandAttribute`, `CommandContext` | `WelcomePlugin`, `SamplePlugin`, `HappinessRemoval` | Preserve unchanged; register `/bapi` diagnostics module under `boulder.core`. |
| Models | `RegionModel`, `RgbaColor`, `ServerMetricsSnapshot`, `SscCharacterSnapshot`, `LegacyPluginInfo` | All 4 plugins & `Boulder.Core` | Unchanged. |

**Impact Result:** **0 breaking changes** to `Boulder.Sdk` v1.0. All 4 existing plugins (`Boulder.HappinessRemoval`, `Boulder.WelcomePlugin`, `Boulder.SamplePlugin`, `Boulder.IntegrationProbe`) compile and pass without any source edits.

---

## 2. Empirical OTAPI & Terraria Engine Audit (`3.3.14` vs `3.3.15`)

Verified directly against compiled `OTAPI.dll` and `OTAPI.Runtime.dll` via `System.Reflection.MetadataLoadContext` on `.NET 10.0.15`.

### 2.1 Available Runtime Hook Surface

| Assembly | Verified Surface | Notes |
| :--- | :--- | :--- |
| `OTAPI.dll` | `25` explicit `OTAPI.Hooks.*` events (`MessageBuffer.GetData`, `MessageBuffer.ClientUUIDReceived`, `MessageBuffer.NameCollision`, `NetMessage.SendData`, `NetMessage.SendBytes`, `NetMessage.PlayerAnnounce`, `NetMessage.CreatePacketWriter`, `Netplay.CreateTcpListener`, `Main.CommandProcess`, `Main.StatusTextChange`, `NPC.Spawn`, `NPC.Killed`, `NPC.DropLoot`, `NPC.BossBag`, `NPC.MechSpawn`, `NPC.Transforming`, `NPC.Create`, `WorldGen.Meteor`, `WorldGen.HardmodeTilePlace`, `WorldGen.HardmodeTileUpdate`, `Wiring.AnnouncementBox`, `Wiring.MechSpawn`, `Chest.QuickStack`, `Collision.PressurePlate`, `AchievementInitializer.Load`) | Direct low-overhead C# events injected by ModFramework at build time. |
| `OTAPI.Runtime.dll` | `2,052` `On.Terraria.*` classes and `2,052` `IL.Terraria.*` classes (`On.Terraria.Main`: 1,667 events, `Player`: 843, `NPC`: 838, `Projectile`: 739, `WorldGen`: 1,569, `Item`: 235, `WorldFile`: 118, `Netplay`: 115, `Wiring`: 97, `Recipe`: 80, `NetMessage`: 79, `Chest`: 51, `RemoteClient`: 40, `Liquid`: 25, `MessageBuffer`: 9) | Backed by `MonoMod.RuntimeDetour`. High-frequency detours (`NPC.AI`, `Projectile.AI`, `Player.Update`) MUST be attached lazily only when a plugin subscribes so idle tick overhead stays `0 ns`. |
| `MonoMod.RuntimeDetour 25.3.6` | `Hook(MethodBase, Delegate, DetourConfig?, bool)`, `ILHook(MethodBase, ILContext.Manipulator, DetourConfig?, bool)`, `DetourConfig(string id, int? priority, IEnumerable<string>? before, IEnumerable<string>? after)` | Note: `HookConfig` does not exist in `25.3.6`; `DetourConfig` is the real API. Fully functional on `.NET 10.0.15` (`MonoMod.Core 1.3.6`). |
| Real Terraria Namespaces | `130` exported namespaces (`Terraria`, `Terraria.ID`, `Terraria.IO`, `Terraria.DataStructures`, `Terraria.GameContent.*`, `Terraria.Chat`, `Terraria.Audio`, `Terraria.Enums`, etc.) | **Verified correction:** `Terraria.NPCShop` does **not** exist in vanilla Terraria/OTAPI (it is a tModLoader type). Vanilla shops live in `Terraria.Chest.SetupShop(int)` and `Terraria.Main.shop`. |

### 2.2 Verified Breaking Engine Differences: Terraria `1.4.5.8` (`3.3.14`) vs `1.4.6.1` (`3.3.15`)

| Engine Type / Member | `1.4.5.8` (`OTAPI 3.3.14`) | `1.4.6.1` (`OTAPI 3.3.15`) | API 2.0 Mitigation |
| :--- | :--- | :--- | :--- |
| `Terraria.Main.curRelease` | `326` | `329` | Surfaced in `EngineVersionInfo` & `IEngineCapabilityRegistry`. |
| `Terraria.ID.MessageID` | Max `162` | Adds `ServerInfo=163`, `PlayerPlatformInfo=164`, `CustomServerAck=165` | Added to `Boulder.Protocol.PacketId` + capabilities `Packet163ServerInfo` / `Packet165CustomServerAck`. |
| `Terraria.RemoteClient.IsActive` & `.Socket` | Public **fields** (`IsActive`, `Socket`, `PendingTermination`) | Public **properties** (`IsActive`, `Socket`, `Status`, `Activate()`, `RequestTermination()`) | Wrapped via `EngineVersionAdapter` + capability flags `RemoteClientIsActiveProperty` / `RemoteClientIsActiveField`. |
| `Terraria.Netplay.UseGNS` | Absent (`UPnPNAT` fields present) | Present (`UseGNS`, `DirectMode`, `GNSListener`, `_pendingConnections`) | Capability `GnsTransport`; TCP fallback preserved automatically. |
| `Terraria.NetMessage.SendPlayerHurt` | `9` parameters | `10` parameters (extra `bool`) | Bridged transparently in `EngineVersionAdapter`. |
| `Terraria.Player.slotsMinions` & `CheckMana` | `float slotsMinions`; `CheckMana(int, bool, bool)` | Removed `slotsMinions`; `CheckMana(int, bool)`; added `UserData`, `DespawnMinionsOverCap(int)` | Bridged in Layer 1 `IBoulderPlayer` / `EngineVersionAdapter`. |
| `Terraria.Projectile.minionSlots` & `NewProjectile` | `float minionSlots`; `NewProjectile(..., NewProjectileModifier modifer)` | `int minionSlots`; `NewProjectile(..., NewProjectileModifier modifier)` | Bridged in `IProjectileManager` / `EngineVersionAdapter`. |
| `Terraria.Item` | `width`/`height` fields; older `DefaultTo*` arities | Inherits `Entity` bounds; simplified `DefaultTo*` arities | Bridged in `IItemManager`. |
| `Terraria.Chest` | `static HashSet<int> _chestInUse` | Instance `bool inUseByPlayer` + `_animatingChests` | Bridged in `IWorld` chest APIs. |
| `Terraria.Tile` & `Terraria.ITile` | Identical | Identical | `CompactTileStorage` and `CompactTileWorldSerializer` work identically on both targets. |

---

## 3. Empirical Comparative Audit: Boulder API 2.0 vs TShock / TSAPI / OTAPI

> All observations below are derived strictly from public assembly inspection and technical documentation; **zero GPL-3.0 code from TShock or TSAPI is used in Boulder**.

| Capability | TShock `6.2.1` / TSAPI `6.2.1` | Raw `OTAPI` (`3.3.14`/`3.3.15`) | Boulder API 2.0 (`Sdk` + `Engine.Api` + `Hooking`) |
| :--- | :--- | :--- | :--- |
| **Event hooks** | `38` TSAPI `HandlerCollection<T>` hooks + TShock `AccountHooks`, `GeneralHooks`, `PlayerHooks`, `RegionHooks`. Handled flag (`bool Handled`) without mutation provenance or conflict audit. | `25` `OTAPI.Hooks.*` events + `2,052` `On.Terraria.*` detour classes (unmanaged). | `80+` categorized engine-backed events (Player, World, NPC, Projectile, Item, Network, Server) with `ICancellableEvent`, `EventExecutionContext`, mutation provenance, conflict diagnostics, deterministic priorities, and lazy high-frequency hooking (`0 ns` idle overhead). |
| **Packet interception** | `ServerApi.Hooks.NetGetData` / `NetSendData` / `NetSendBytes` + TShock `GetDataHandlers` (mutable stream, no middleware pipeline or typed builder layer). | `Hooks.MessageBuffer.GetData`, `NetMessage.SendData`, `NetMessage.SendBytes` (raw buffers). | Zero-allocation `PacketPipeline` middleware (`ReadOnlySpan<byte>`), `IPacketService` with typed packet structs/parsers/builders (`Boulder.Protocol`), payload replacement with vanilla protocol bounds validation, inbound & outbound inspection/cancellation. |
| **Direct engine access** | Always coupled directly to `OTAPI` / `Terraria.*` globals (no separation between stable high-level API and raw engine; plugins can freely overwrite `Main.tile`). | Full direct access to all `Terraria.*` static/instance members (unprotected). | Opt-in Layer 2 (`Boulder.Engine.Api` / `IBoulderEngineAccess`) providing direct typed access to `Terraria.Main`, `Player[]`, `NPC[]`, `Projectile[]`, `Item[]`, `Chest[]`, `Recipe[]`, `WorldGen`, `NetMessage`, `Wiring`, `Liquid`, while **guarding `CompactTileStorage` integrity** via `IGuardedTileAccess`. |
| **Method detours** | Relies on plugins directly using `On.Terraria.*` or raw MonoMod with zero tracking, conflict detection, or unload cleanup. | Provides `On.Terraria.*` hooks via `MonoMod.RuntimeDetour`, unmanaged. | Managed Layer 3 (`Boulder.Hooking` / `IHookManager`): `AddPrefix`, `AddPostfix`, `AddOnHook`, `DetourConfig` priority & `Before`/`After` ordering, argument/return mutation, cancellation, conflict & duplicate detection, per-hook timing telemetry, and automatic `Dispose()` on hot-unload. |
| **IL hooks** | Unmanaged direct `IL.Terraria.*` only; failures crash or leak across reloads. | Provides `IL.Terraria.*`, unmanaged. | Managed `IHookManager.AddILHook` wrapping `MonoMod.RuntimeDetour.ILHook` with structured failure capture, multi-IL-hook conflict warnings, and automatic disposal on unload. |
| **Custom middleware** | No formal packet/event middleware abstraction. | None. | First-class `IPacketMiddleware` pipeline, `IPacketFilter`, `IExtensibilityRegistry` (custom event/entity/AI/command/world/item/gameplay rule providers with explicit priority & controlled replacement). |
| **Plugin services** | Static singletons or hard assembly references between plugins. | None. | Built-in `IServiceRegistry` (`ExposeService<T>` / `GetPluginService<T>`) + `IExtensibilityRegistry` with automatic cleanup on unload and collectible ALC hot-reload. |
| **Runtime diagnostics** | Basic `/plugins` list; no hook conflict inspector or per-handler latency profiler. | None. | `/bapi status`, `/bapi hooks`, `/bapi hooks conflicts`, `/bapi hooks inspect <method>`, `/bapi plugins <id>`, `/bapi performance`, `/bapi capabilities` + `TickProfiler` slow-handler & exception telemetry. |
| **Thread dispatcher** | No formal main-thread dispatcher or immutable background snapshot API (plugins frequently mutate `Terraria.Main` from async threads). | None (`Main.QueueMainThreadAction` is client-oriented and untyped). | `IGameThreadDispatcher` (`IsMainThread`, `AssertMainThread`, `RunOnMainThread`, `InvokeOnMainThreadAsync<T>`, background workers, plugin-scoped `CancellationToken`) + `IStateSnapshotProvider` immutable snapshots (`WorldStateSnapshot`, `PlayerStateSnapshot`, `NpcStateSnapshot`, `ProjectileStateSnapshot`). |
| **Version capabilities** | Single-target builds tied to one OTAPI version (no `1.4.6.1` / `.NET 10` dual-target capability matrix). | Compile-time tied to exact package version (`3.3.14` or `3.3.15`). | Runtime `IEngineCapabilityRegistry`, `EngineVersionInfo`, `EngineVersionAdapter`, and `[PluginCompatibility]` / `plugin.json` validation preventing silent loads against missing capabilities across `1.4.5.8` and `1.4.6.1`. |

### 3.1 Key TShock Capabilities Addressed Cleanly in Boulder API 2.0

1. **`GetDataHandlers` typed packet hooks** -> Replaced by `Boulder.Protocol` typed packet parsers/builders + `IPacketService.RegisterHandler<TPacket>` with protocol bounds checks and outbound support.
2. **`PlayerHooks` / `NpcStrike` / `NpcAIUpdate` / `ProjectileAIUpdate`** -> Replaced by categorized, cancellable/modifiable API 2.0 events plus high-level `IGameplayRulesEngine` (`ICombatRuleProvider`, `INpcAiProvider`, `ILootRuleProvider`, `ISpawnRuleProvider`, `IWorldInteractionRuleProvider`) so plugins do not need raw detours for common gameplay modding.
3. **`TSPlayer` direct helpers (buffs, heal, damage, kill, give item, teleport, PvP, team)** -> Added as backward-compatible extensions on `IBoulderPlayer` and `IWorld` / `IItemManager` / `IProjectileManager`.
4. **Direct `Terraria.*` manipulation** -> Provided cleanly via opt-in `Boulder.Engine.Api` (`IBoulderEngineAccess`) without leaking `OTAPI` into Layer 1 `Boulder.Sdk` plugins.
