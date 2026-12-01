# ADR-005: Boulder API 2.0 — Three-Layer Extensible Architecture

- **Status:** Accepted
- **Date:** 2026-12-01
- **Supersedes / Extends:** [ADR-004](ADR-004-high-and-low-level-api.md)

## Context

`Boulder.Sdk` v1.0 (`ADR-004`) established a clean OTAPI-free high-level SDK and an untyped `ILowLevelAccess` bridge (`object?`). While effective for basic administrative plugins, advanced Terraria server modifications (custom combat formulas, custom NPC AI, typed packet interception, runtime method detours, IL patching, multi-version engine adaptation) require full typed access to real Terraria engine structures and MonoMod hooking without sacrificing:

1. **100% backward compatibility** for existing `Boulder.Sdk` v1.0 plugins.
2. **Collectible `AssemblyLoadContext` hot-reload** with zero leaked detours, timers, events, or shared services.
3. **`CompactTileStorage` world memory integrity** (`~11.88 MB` live small world vs `269 MiB` naive dense allocation).
4. **Dual-target compatibility** across Terraria `1.4.5.8` (`OTAPI 3.3.14`) and `1.4.6.1` (`OTAPI 3.3.15`) on `.NET 10.0.15 LTS`.
5. **Near-zero idle tick overhead** when high-frequency hooks are unused.

## Decision

Adopt a clean **Three-Layer API Architecture** with strict unidirectional dependencies:

```text
Layer 1: Boulder.Sdk (+ Boulder.Protocol)
  - ZERO OTAPI dependency, ZERO MonoMod dependency.
  - Stable High-Level API: Players, World, NPCs, Items, Projectiles, Gameplay Rules,
    80+ categorized Events with mutation/conflict context, Typed Networking,
    GameThreadDispatcher & Immutable Snapshots, Extensibility Providers,
    Version Capabilities, and Hook Diagnostics contracts.

Layer 3: Boulder.Hooking (references Boulder.Sdk + MonoMod.RuntimeDetour 25.3.6)
  - ZERO OTAPI dependency (works against Terraria methods AND arbitrary .NET methods).
  - Managed Method Hooks (Prefix/Postfix/On with arg & return modification and cancellation),
    Runtime Detours (DetourConfig priority & Before/After chaining),
    IL Hooks (ILContext diagnostics & failure isolation),
    Reflection Service (type/member discovery, dynamic invoke, audited non-public access),
    Conflict/Duplicate Registry, Telemetry, and automatic per-plugin disposal on unload.

Layer 2: Boulder.Engine.Api (references Boulder.Sdk + Boulder.Hooking + OTAPI.Upcoming $(OtapiUpcomingVersion))
  - Direct strongly-typed access to real Terraria engine structures
    (Terraria.Main, Player[], NPC[], Projectile[], Item[], Chest[], Recipe[], Liquid[],
     RemoteClient[], MessageBuffer[], WorldGen, NetMessage, Netplay, Wiring, ID, IO, GameContent).
  - IGuardedTileAccess protects CompactTileStorage from direct Main.tile replacement/corruption.
  - EngineVersionAdapter & EngineCapabilityRegistry abstract verified 1.4.5.8 vs 1.4.6.1 diffs.
```

### Key Architectural Guarantees

1. **Shared Host ALC Resolution (`PluginLoadContext`):**
   `PluginLoadContext` delegates `Boulder.Sdk`, `Boulder.Protocol`, `Boulder.Engine.Api`, `Boulder.Hooking`, `OTAPI`, `OTAPI.Runtime`, `ModFramework`, `MonoMod.*`, and `Mono.Cecil*` to the default host ALC so advanced plugins share exact runtime type identity with the server while remaining collectible on hot-unload.
2. **Deterministic Resource Cleanup on Hot-Unload:**
   `PluginManager.CleanupOwnerResources(ownerId)` invokes registered `IOwnerResourceCleaner` implementations (including `HookManager`, `GameplayRulesEngine`, `ExtensibilityRegistry`, `PacketService`, and `GameThreadDispatcher`) before `alc.Unload()`, ensuring zero dangling detours, timers, or ALC roots.
3. **Lazy High-Frequency Engine Hooking:**
   High-frequency Terraria methods (`NPC.AI`, `Projectile.AI`, `Player.Update`, `NPC.TargetClosest`, `Liquid.Update`) are hooked via `On.Terraria.*` **only when at least one plugin subscribes** to the corresponding event or rule provider, and automatically detached when the last subscriber unloads (`0 ns` idle overhead).
4. **CompactTileStorage Protection:**
   `IBoulderEngineAccess` never exposes a public setter for `Terraria.Main.tile`. All tile mutations flow through `IGuardedTileAccess` or standard `Main.tile[x, y]` (`CompactTileStorage` indexer), and `VerifyStorageIntegrity()` detects and logs any unauthorized `Main.tile` swap.
5. **Security Honesty:**
   Boulder plugins execute in-process as full-trust .NET assemblies; no CLR sandbox is claimed. Potentially destructive hooks (e.g., `WorldFile`, `NetMessage.SendBytes`, `CompactTileStorage`) are explicitly flagged in `/bapi hooks` diagnostics and documented alongside vanilla Terraria client protocol limits.

## Consequences

- **Positive:**
  - Beginners only reference `Boulder.Sdk` (zero OTAPI coupling, maximum stability across Terraria patches).
  - Power users add `Boulder.Engine.Api` and/or `Boulder.Hooking` for unrestricted Terraria engine access, MonoMod detours, and IL patching with full lifecycle safety and `/bapi` observability.
  - Existing v1.0 plugins continue running untouched.
- **Trade-offs:**
  - Two additional focused projects (`Boulder.Hooking`, `Boulder.Engine.Api`) in `Boulder.sln`, cleanly separated to prevent circular references and preserve zero-OTAPI purity in `Boulder.Core` and `Boulder.Sdk`.
