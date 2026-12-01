# ADR-001: Engine-Decoupled Core with Direct OTAPI Runtime Adapter

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

Building a clean-room Terraria 1.4.5 server from scratch requires re-implementing 140+ binary packets, 680+ NPC AIs, liquid physics, wiring, Shimmer, Hardmode conversion, and WorldGen before the server is playable. Conversely, building on top of TSAPI/TShock inherits global static coupling, synchronous storage, and non-reloadable plugins.

## Decision

1. Isolate all engine-specific Terraria calls strictly inside `Boulder.Engine.Otapi`, referencing `OTAPI.Upcoming 3.3.14` directly (**zero TSAPI and zero TShock compile-time dependency**).
2. Keep `Boulder.Protocol`, `Boulder.Sdk`, `Boulder.Storage`, `Boulder.Core`, and `Boulder.Web` 100% OTAPI-free and unit-testable without Terraria globals.
3. Expose stable domain interfaces (`IBoulderServer`, `IBoulderPlayer`, `IWorld`, `ITile`, `INpc`, `IProjectile`) so Terraria updates require changes only inside `Boulder.Engine.Otapi`.

## Consequences

- **Positive:** 100% vanilla Terraria 1.4.5.8 gameplay works immediately on Day 1 while eliminating TShock's architectural bottlenecks.
- **Trade-off:** `Boulder.Engine.Otapi` pins `.NET 9.0` until upstream `MonoMod.RuntimeDetour` adds `.NET 10.0` runtime support.
