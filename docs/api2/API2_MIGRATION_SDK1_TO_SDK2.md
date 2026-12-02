# Migrating a plugin from SDK 1.0 to API 2.0

API 2.0 is additive: SDK 1.0 plugins keep loading. This guide lists what to change when you adopt the new surface, and the contracts that were corrected during validation. See `API_2_0_GUIDE.md` for the full API.

## 1. Project file

Reference the same `Boulder.Sdk` package/project. New layers are opt-in:

- `Boulder.Engine.Api`: direct engine access (`IBoulderEngineAccess`, `IGuardedTileAccess`).
- `Boulder.Hooking`: runtime detours and IL hooks (`IHookManager`).

Packages are **not** published to NuGet yet; reference by project or by a local `dotnet pack` output.

## 2. Events

| SDK 1.0 | API 2.0 |
| :--- | :--- |
| Subscribe with `IEventBus.Subscribe<T>` | Same. Check `HasSubscribers` before costly work. |
| Hand-parse packets | `IPacketService.RegisterHandler<TPacket>` (typed) or `RegisterFilter` (raw). See `API2_PACKET_API.md`. |

## 3. Corrected contracts (breaking only if you relied on the old no-op)

- `ItemCraftEvent`: marked `[Obsolete(error)]`. Vanilla clients craft locally; the server cannot observe it. Use inventory events.
- `ProjectileDamageEvent`: `TargetIsPlayer` removed (it was never populated).
- `PlayerDeathEvent`: no death reason is exposed (the client packet does not carry a trusted one).
- Pickup events are notifications only; cancelling them has no effect.
- `NpcSpawnEvent.Cancel()` now really prevents the NPC.
- `ServerInitializingEvent` fires after plugins load, so a plugin can receive it.
- Outbound `PacketSendingEvent.ModifiedPayload` now takes effect (the original send is cancelled and a modified copy is sent).
- Events driven by client packets may not fire under the TShock bridge: see `API2_TSHOCK_BRIDGE_COMPATIBILITY.md`.

## 4. Hooks

`HookOptions.Before/After` take plugin ids. Prefer `AddOnHook`/IL for hot methods (managed prefix/postfix cost 10–15x more, see `API2_PERFORMANCE.md`). Exceptions thrown by a hook keep their type. Everything you register is removed when your plugin unloads.

## 5. Unload / hot reload

Do not keep static references to plugin types, timers or threads. The host verifies collection of the load context; the examples in `API2_HOOKING_VALIDATION.md` show the tested pattern.
