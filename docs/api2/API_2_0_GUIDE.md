# Boulder API 2.0 Guide

API 2.0 is additive: plugins written for SDK 1.0 load unchanged. A 2.x plugin declares `"apiVersion": "2.0"` in `plugin.json`.

Targets: Terraria 1.4.6.1 (default) and 1.4.5.8 (`-p:BoulderTerrariaTarget=1.4.5.8`).

## 1. Layers

| Layer | Reference | Use it for | How to get it |
| :--- | :--- | :--- | :--- |
| High level | `Boulder.Sdk`, `Boulder.Protocol` | Events, gameplay rules, world/entity managers, packets | `IPluginContext` |
| Engine | `Boulder.Engine.Api` + `OTAPI.Upcoming` | The real `Terraria.*` objects | `context.Services.GetRequiredService<IBoulderEngineAccess>()` |
| Hooking | `Boulder.Hooking` | Prefix, postfix, detour, IL patch, reflection | `context.Services.GetRequiredService<IHookManager>()` / `IReflectionService` |

Reference host assemblies with `Private="false" ExcludeAssets="runtime"`. The server supplies them; a copy next to your plugin must not exist. See `templates/BoulderPlugin` and `plugins/examples`.

A plugin built against OTAPI is compiled for one Terraria target. Declare it with `supportedTerrariaVersions` when it only works on one.

## 2. Compatibility declarations

In `plugin.json` (checked before the assembly is loaded):

```json
{
  "apiVersion": "2.0",
  "supportedTerrariaVersions": ["1.4.6.1"],
  "requiredCapabilities": ["hooking.monomod-detour"]
}
```

Or `[PluginCompatibility(...)]` on the plugin class (checked before the plugin is instantiated). An unmet requirement makes the load fail with the reason. Run `/bapi capabilities` for the list. Methods your hooks need should be looked up at enable time and throw when missing, as `Boulder.Example.AdvancedHook` does.

## 3. Packet pipeline order

Inbound, per packet:

1. Firewall and `IPacketMiddleware` (SDK 1.0 pipeline; can only observe or cancel).
2. `PacketReceivedEvent` (`ModifiedPayload` must keep the same length).
3. `IPacketService` filters and typed handlers, ascending priority.
4. Region protection and the SDK 1.0 `TileEditEvent`.
5. Gameplay rules, then semantic API 2.0 events (player, world, item, ...).
6. Vanilla processing.

A packet cancelled at one stage does not reach later stages. Cancellations at stages 1 to 3 raise `PacketRejectedEvent`.

Outbound: middleware, `PacketSendingEvent` (any length), typed handlers and filters (same length), `PacketSentEvent`. Changes are made on a private copy of the send buffer.

If decoding a packet for a semantic event throws, the packet passes through to vanilla, the error is logged, and `ServerErrorEvent` is raised.

### Typed packets

`IPacketService.RegisterHandler<T>` supports: `TileEditPacket`, `PlayerSlotPacket`, `PlayerHealPacket`, `PvpTogglePacket`, `PlayerTeamPacket`, `LiquidSetPacket`, `PlayerAddBuffPacket`, `TilePointPacket` (31, 46, 59), `PlaceObjectPacket`, and `ConnectRequestPacket` (read-only). Other packets: `RegisterFilter` for raw bytes, `SpanPacketReader`/`SpanPacketWriter` to parse and build.

```csharp
context.PacketService!.RegisterHandler<PlayerHealPacket>(Metadata.Id, PacketId.EffectHeal, packet =>
{
    if (packet.Packet.Amount > 500)
    {
        packet.ReplacePacket(packet.Packet with { Amount = 500 });
    }
});
```

## 4. Events

### Ordering, cancellation, and conflicts

- Handlers run by `EventPriority`, lowest numeric value first, then registration order. The last writer of a field wins.
- `Context.StopPropagation()` skips later handlers except `Monitor`.
- Every change made through an event property is recorded in `Mutations` with the plugin id. Two plugins writing the same field adds an entry to `Conflicts` (see `/bapi events`).
- Events are synchronous. Do not `await` inside a handler and expect to change the outcome. Handlers that take too long are reported.
- **Thread:** the game loop, unless the table says otherwise.
- **Timing:** "before" means cancelling prevents the operation. "observed" means it already happened.

Engine hooks are attached only while something subscribes (or a rule/provider needs them). `/bapi status` lists the attached ones.

### Player events (source: inbound packets)

| Event | Source | Cancel | Effective changes |
| :--- | :--- | :--- | :--- |
| `ConnectionAttemptEvent` | socket accept | closes the socket | none |
| `ProtocolValidationEvent`, `PlayerConnectingEvent` | packet 1 | boots the client | none |
| `PlayerJoiningEvent` (1.0), `PlayerJoinedEvent` (1.0), `PlayerConnectedEvent` | `greetPlayer` | `Joining` kicks | none |
| `PlayerInitializedEvent` | after `greetPlayer` (server sent packet 129) | n/a | none |
| `PlayerSpawnEvent` | packet 12 | drops the packet (a first spawn then stalls the join) | `SpawnX`, `SpawnY` |
| `PlayerRespawnEvent` | packet 12, revive | n/a | `SpawnX`, `SpawnY` |
| `PlayerDisconnectingEvent`, `PlayerDisconnectedEvent`, `PlayerLeftEvent` (1.0) | client slot reset | n/a | none |
| `PlayerMoveEvent` | packet 13, position changed | drops it and teleports the client back | none |
| `PlayerTeleportEvent` | packet 65 | drops it and resyncs position | `TargetX`, `TargetY` |
| `PlayerItemUseEvent`, `ItemUseEvent` | packet 13, use button pressed | server does not see the use; the client still animates it | none |
| `PlayerInventoryUpdateEvent` | packet 5 | drops it and resends the slot (see section 8) | `ItemType`, `Stack`, `Prefix` (server mirror) |
| `PlayerEquipmentChangeEvent` | packet 5, armor/dye/misc slot changed | same as above | none |
| `PlayerItemDropEvent`, `ItemDropEvent` | packet 21, new item | drop refused and the stack is handed back | `ItemType`, `Stack`, `Prefix` |
| `PlayerItemPickupEvent`, `ItemPickupEvent` | packet 21 or 151 | n/a (notification) | none |
| `ItemConsumeEvent` | packet 5, stack decreased | resends the slot | none. Also fires when a stack is moved or split |
| `ItemPrefixChangeEvent` | packet 5, same item, new prefix | resends the slot | `NewPrefix` |
| `PlayerHurtEvent` | packet 117 | drops the packet | `Damage`, `IsCritical` (see section 8) |
| `PlayerDeathEvent` | packet 118 | server does not apply or relay it; the client stays dead locally | `Damage` |
| `PlayerHealEvent` | packet 35 | drops the packet | `Amount` |
| `PlayerBuffApplyEvent` | packet 55 (PvP) or 50 (own list) | drops the packet | `BuffType`; `DurationTicks` only for packet 55 |
| `PlayerBuffRemoveEvent` | packet 50 | drops the whole list update | none |
| `PlayerPvpToggleEvent` | packet 30 | resyncs PvP state | `Enabled` |
| `PlayerTeamChangeEvent` | packets 45, 157 | resyncs the team | `NewTeam` |
| `PlayerInteractionEvent` | packets 19, 46, 47, 59 (`door`, `sign-read`, `sign-edit`, `switch`) | drops it | none |
| `PlayerChatEvent` (1.0) | chat command processor | consumes the message | `Message` |
| `PlayerCommandEvent` | command handled by Boulder | command not run | `RawCommand` |
| `PlayerInventoryChangeEvent` (1.0) | packet 5 | n/a | none |

The first `PlayerSpawnEvent` of a join arrives before the session exists: `Player` is temporary and not authenticated.

### World events

| Event | Source and timing | Cancel | Effective changes |
| :--- | :--- | :--- | :--- |
| `WorldLoadingEvent` | before load, load thread | n/a (notification) | none |
| `WorldLoadedEvent` | after load, load thread | n/a | none |
| `WorldSavingEvent`, `WorldSavedEvent` | `WorldFile.SaveWorld`; the thread that saves | skips the save | none |
| `WorldGenerationEvent` | `WorldGen.GenerateWorld`, generation thread | n/a (notification) | none |
| `WorldGenerationStepEvent` | each `GenPass`, generation thread | skips the pass (can produce a broken world) | none |
| `WorldTileUpdateEvent` | packet 17, before | resends the area | `TileData` |
| `WorldTilePlaceEvent` | packets 17, 79, before | resends the area | `TileType`, `Style` |
| `WorldTileBreakEvent` | packet 17, before | resends the area | none |
| `WorldWallUpdateEvent` | packet 17, before | resends the area | `WallType` on placement |
| `WorldLiquidUpdateEvent` | packet 48, before | resends the area | `Amount`, `LiquidType` |
| `TileEditEvent` (1.0) | packet 17, before | resends the area | none |
| `WorldChestOpenEvent` | packet 31, before | drops it | none |
| `WorldChestCloseEvent` | packet 33, before | n/a | none |
| `WorldTimeUpdateEvent` | day/night transition only, after | reverts the transition | `Time`, `IsDayTime` |
| `WorldWeatherUpdateEvent` | rain or wind change, polled each tick | reverts | `IsRaining`, `WindSpeedTarget` |
| `WorldInvasionEvent` | `Main.StartInvasion`, before | no invasion | `InvasionType`, `InvasionSize` |
| `WorldEventStartEvent` | `hardmode`, `meteor`, `boss:<id>`, `summon:<code>`: before. `bloodMoon`, `eclipse`, `pumpkinMoon`, `frostMoon`, `slimeRain`, `invasion`, `lanternNight`: polled, one tick after | prevents or reverts | none |
| `WorldEventEndEvent` | polled, after | n/a | none |

Tile events describe **player** edits. Tiles changed by the engine (liquids, growth, explosions) raise no tile event; hook the method you care about.

### NPC, projectile, and item events (source: engine methods)

| Event | Source and timing | Cancel | Effective changes |
| :--- | :--- | :--- | :--- |
| `NpcSpawnAttemptEvent` | `NPC.NewNPC`, before | no NPC (returns `Main.maxNPCs`) | `NpcType`, `X`, `Y` (pixels) |
| `NpcSpawnEvent` (1.0) | OTAPI spawn hook | cancels | none |
| `NpcAiUpdateEvent` | `NPC.AI`, before | skips vanilla AI | none |
| `NpcTargetChangeEvent` | `NPC.TargetClosest`, after | restores the old target | `NewTargetIndex` |
| `NpcHurtEvent` | `NPC.StrikeNPC`, before | no damage | `Damage`, `KnockBack`, `IsCritical` |
| `NpcHealEvent` | `NPC.HealEffect`, before the visual | n/a (notification) | none |
| `NpcDespawnEvent` | `NPC.CheckActive`, after | n/a | none |
| `NpcDeathEvent`, `NpcKilledEvent` (1.0) | OTAPI killed hook | n/a | none |
| `NpcLootEvent` | loot drop, before | no drop | `ItemType`, `Stack`, `Prefix` |
| `NpcDropEvent` | loot drop and boss bag, before | no drop | `ItemType`, `Stack` |
| `NpcInteractionEvent` | packets 40, 70, 71 | drops it | none |
| `ProjectileSpawnEvent` | client spawns (packet 27) and server spawns (`NewProjectile`), before | no projectile; a client copy is destroyed | `ProjectileType`, `Damage`, `KnockBack`, `VelocityX/Y`. For client spawns, damage and knockback only when the packet carries them, and the owner keeps its own copy |
| `ProjectileUpdateEvent` | `Projectile.AI`, before | skips AI | none |
| `ProjectileCollisionEvent` | velocity changed in `HandleMovement` on a tile-colliding projectile, after | restores the previous velocity | none |
| `ProjectileDamageEvent` | projectile hitting an **NPC** through `StrikeNPC` | no damage | `Damage` |
| `ProjectileKillEvent` | `Projectile.Kill`, before | server keeps it | none |
| `ItemCreateEvent` | `Item.NewItem`, before | no item | `ItemType`, `Stack`, `Prefix` |
| `ItemTransformEvent` | shimmer, after | restores the original item | `NewItemType` |
| `ItemCraftEvent` | **never raised** (`[Obsolete(error: true)]`) | | A vanilla client crafts locally and tells the server only about slot changes |

### Network and server events

| Event | Notes |
| :--- | :--- |
| `ConnectionEstablishedEvent`, `ConnectionClosedEvent` | slot assigned / released |
| `PacketReceivedEvent` | cancel drops; `ModifiedPayload` same length |
| `PacketSendingEvent` | cancel drops; `ModifiedPayload` any length. Runs once per recipient |
| `PacketSentEvent`, `PacketRejectedEvent`, `PacketRateLimitedEvent` | observation only |
| `ServerInitializingEvent`, `ServerInitializedEvent` | host startup, after plugins load and before the game loop |
| `ServerStartingEvent`, `ServerStartedEvent` | before launch; first tick |
| `ServerTickEvent` (1.0) | every tick |
| `ServerStoppingEvent`, `ServerStoppedEvent` | shutdown |
| `ServerErrorEvent` | errors Boulder isolated; may come from any thread |

## 5. Gameplay rules

Register through `context.GameplayRules`. Providers run by ascending `Priority`; a throwing provider is logged and skipped. Rules run before the matching event, so event handlers see the rule result.

| Provider | Applied at | Kinds |
| :--- | :--- | :--- |
| `ICombatRuleProvider` | `StrikeNPC` and packet 117 | `pve`, `npc`, `pvp`, `player` |
| `INpcAiProvider` | `NPC.AI`. Mutations are applied after vanilla AI; `SkipVanillaAi` replaces it | |
| `ILootRuleProvider` | loot drops, including `BonusDrops`. Runs once **per dropped stack** | |
| `ISpawnRuleProvider` | `NPC.NewNPC` | |
| `IWorldInteractionRuleProvider` | packets 17, 79, 48, 30, 61 and hardmode start | `mine`, `build`, `pvp`, `progression` |
| `IPlayerPhysicsRuleProvider`, `IRecipeRuleProvider` | **not enforced by the engine.** A vanilla client simulates movement and crafting. A plugin may call `Evaluate...` itself |

`replaceExistingForSameTargets: true` on an AI provider removes **all** earlier AI providers and logs who was replaced.

### Extensibility providers

`context.Extensibility.RegisterProvider<T>` is consumed by the host for: `ICommandProvider` (commands; it does its own permission checks), `IWorldProcessor` (after world load), `IItemProcessor` (`Items.SpawnItem`), `IEntityBehaviorProvider` (after NPC and projectile AI), and `ICustomEventProvider` (initialized with the event bus). Any other contract is a plain registry for plugin-to-plugin use.

## 6. Threading

- Mutate Terraria only on the game loop. `context.Dispatcher.RunOnMainThread` / `InvokeOnMainThreadAsync`.
- `IBoulderEngineAccess` mutating helpers throw off the game loop. **Raw arrays are not guarded.**
- World and entity adapter mutations run immediately on the game loop and are queued from other threads. Methods that return an index (`SpawnItem`, `SpawnProjectile`) return -1 when queued: call them on the game loop. `SpawnNpc` calls the engine directly and must be called on the game loop.
- Reading from background threads: `context.Snapshots`. `GetWorldSnapshot()` returns an empty snapshot until the first refresh after your first call. `CaptureFullSnapshotAsync()` is always current. Do not block the game loop on it.
- `context.UnloadToken` is cancelled when your plugin unloads.
- With no players online, vanilla does not run `NPC.AI` or `Projectile.AI`.

## 7. Hooks and diagnostics

```csharp
IHookManager hooks = context.Services.GetRequiredService<IHookManager>();
MethodInfo target = typeof(Terraria.NPC).GetMethod("SpawnNPC", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)
    ?? throw new MissingMethodException("Terraria.NPC.SpawnNPC()");
hooks.AddPrefix(Metadata.Id, target, invocation => invocation.Cancel());
```

`AddPrefix`, `AddPostfix`, `AddBeforeAfter`, `AddOnHook` (your delegate receives `orig`), `AddILHook`. Higher `HookOptions.Priority` runs outermost. Hooks are removed when the owner unloads. Prefer an event or a gameplay rule when one exists.

Commands (permission `boulder.admin.bapi`): `/bapi status`, `/bapi hooks`, `/bapi hooks conflicts`, `/bapi hooks inspect <method>`, `/bapi hooks enable|disable <id>`, `/bapi plugins [id]`, `/bapi performance`, `/bapi capabilities`, `/bapi events`.

`/bapi` sees hooks registered through `IHookManager` only. A plugin that uses `On.Terraria.*` or MonoMod directly is invisible to it and is not cleaned up.

## 8. Limits

**There is no sandbox.** A plugin is native .NET code inside the server process. It can read files and tokens, open sockets, and corrupt the world. Hooks and IL patches can change any engine behavior. Install only plugins you trust. `AssemblyLoadContext` provides unloading, not security. `IGuardedTileAccess` protects against accidents, not against a plugin that replaces `Main.tile`.

**The vanilla client is the authority over its own character** unless server-side characters are active:

- Damage a player takes from NPCs and the world is calculated on that client. Server changes affect the server copy and what others see. **PvP damage and NPC damage are enforceable.**
- Inventory resyncs, `ClearBuff`, and `SetVelocity` may be ignored by the owning client.
- Crafting, movement physics, and recipes cannot be enforced.
- The server cannot create new sprites, items, UI, or protocol messages a vanilla client does not know.

## 9. Not included

- NuGet packages for the SDK layers: plugins use project references.
- Source generators and Roslyn analyzers.
- A client-side test with the real Terraria game (see section 10).

## 10. Validation

```powershell
dotnet test tests/Boulder.Tests/Boulder.Tests.csproj -c Release
foreach ($t in '1.4.6.1','1.4.5.8') {
    foreach ($s in 'events','hooks','examples') {
        powershell -File scripts/run-api2-lab.ps1 -Suite $s -Target $t
    }
}
```

The lab publishes an isolated server into `%TEMP%`, generates a disposable small world, runs real engine methods and a scripted TCP peer, and saves JSON results under `docs/api2/results/`. Detailed reports:

- [API2_QUICKSTART.md](API2_QUICKSTART.md) — 5-minute plugin creation, build, and hot-reload guide.
- [API2_EVENT_COMPATIBILITY.md](API2_EVENT_COMPATIBILITY.md) — 71 `VERIFIED`, 17 `CLIENT_LIMITED`, 1 `UNSUPPORTED` across both Terraria targets (`1.4.5.8` and `1.4.6.1`).
- [API2_HOOKING_VALIDATION.md](API2_HOOKING_VALIDATION.md) — 32/32 detour, IL hook, conflict, hot-reload, and ALC collection checks per target.
- [API2_PLUGIN_EXAMPLES.md](API2_PLUGIN_EXAMPLES.md) — 33/33 real-engine behaviour checks across all six example plugins per target.
- [API2_PACKET_API.md](API2_PACKET_API.md) — inbound/outbound packet pipeline, typed codecs, and fuzz/truncation checks.
- [API2_TSHOCK_BRIDGE_COMPATIBILITY.md](API2_TSHOCK_BRIDGE_COMPATIBILITY.md) — TSAPI/TShock bridge compatibility on `1.4.5.8`.
- [API2_PERFORMANCE.md](API2_PERFORMANCE.md) — 15-round host and real-engine microbenchmarks (note: managed prefix/postfix hooks cost 10–15x a detour; prefer `AddOnHook` or IL on hot methods).
- [API2_PACKAGING_EVALUATION.md](API2_PACKAGING_EVALUATION.md) — NuGet dry-run packaging & XML documentation audit (deferred while alpha).
- [API2_CLIENT_ACCEPTANCE.md](API2_CLIENT_ACCEPTANCE.md), [API2_MULTIPLAYER_SOAK.md](API2_MULTIPLAYER_SOAK.md) & [API2_RELEASE_READINESS.md](API2_RELEASE_READINESS.md) — manual graphical client acceptance and 1–2h multiplayer soak kits (**not yet run**; API remains alpha).
