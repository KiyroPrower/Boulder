# ADR-004: Dual-Layer API (High-Level Safe API + Explicit Low-Level Engine Access)

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

Overly restrictive high-level APIs force advanced plugin authors into fragile reflection hacks, while exposing raw Terraria static globals directly causes tight coupling and breaks upgrades.

## Decision

Provide two clearly separated layers in `Boulder.Sdk`:
1. **High-Level API (`IPluginContext`):** Strongly typed `IBoulderServer`, `IBoulderPlayer`, `IWorld`, `ITile`, `INpc`, `IProjectile`, `IEventBus` (priority + cancellable + custom plugin events), `ICommandRegistry`, `IServiceRegistry` (cross-plugin APIs), `IPluginStorage`, `LoadConfig<T>()`, and auto-cleaned `RunEvery`/`RunAfter` schedulers.
2. **Low-Level API (`ILowLevelAccess` + `PacketPipeline`):** Explicit opt-in access to inbound/outbound raw `ReadOnlySpan<byte>` Terraria packets (`IPacketMiddleware`), raw packet injection (`SendRawPacket`), per-player `WorldInfo` overrides, and raw native engine handles (`NativeGame`, `NativePlayer`, `NativeNpc`) clearly separated and documented as version-sensitive.

## Consequences

- **Positive:** 95% of plugins stay completely insulated from Terraria version churn while advanced plugins retain full creative freedom without fighting the framework.
