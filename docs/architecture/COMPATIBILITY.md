# Terraria & Runtime Compatibility Matrix

Compatibility with official Terraria versions is an explicit engineering contract of Boulder. All versions listed below have been compiled and verified against actual binaries rather than assumed.

| Component | Verified Version | Notes |
| --- | --- | --- |
| **Boulder Platform** | `0.5.0-rc1` | Modular decoupled runtime (`Boulder.Sdk` API `1.0`) — see [`ENGINE_VALIDATION.md`](../../ENGINE_VALIDATION.md) |
| **Terraria Protocol** | `v1.4.5.8` (Protocol `326`) | Matches `TShock 6.2.1` / `TSAPI 6.2.1`. (`OTAPI.Upcoming 3.3.15` targets `v1.4.6.1` / Protocol `329`.) |
| **OTAPI & MonoMod** | `OTAPI.Upcoming 3.3.14` (`+ca9c239`) + `MonoMod.RuntimeDetour 25.3.6` | Explicit `MonoMod.RuntimeDetour 25.3.6` (`MonoMod.Core 1.3.6`) enables official `.NET 10.0 LTS` support |
| **Server & Plugin Target Framework** | `.NET 10.0 LTS` (`Microsoft.NETCore.App 10.0.11`) | Migrated off EOL `.NET 9` — empirically verified in [`RUNTIME_COMPATIBILITY.md`](../../RUNTIME_COMPATIBILITY.md) |
| **Launcher Target Framework** | `.NET 10.0 LTS` (`Boulder.exe`) | Selects `.NET 10` runtime and sets `DOTNET_DefaultStackSize=400000` (4 MB) |
| **Test Suite Runtime** | `.NET 10.0 LTS` (`xUnit 2.9.2`, 24 tests) | Core/Protocol/Sdk/Storage/Web/Plugins + Resilience & `IntegrationProbe` hot-reload |
| **SQLite Driver** | `Microsoft.Data.Sqlite 9.0.4` + `SQLitePCLRaw.lib.e_sqlite3 2.1.14` | WAL journaling, patched against `GHSA-2m69-gcr7-jv3q` |
| **Optional TShock Compat Bridge** | `TShock 6.2.1` / `TSAPI 6.2.1` (API `2.1`) | Opt-in dynamic reflection host (zero compile-time reference); v0.5.0 focused on pure Boulder mode |

## Vanilla Client Limitations (Honest Boundaries)

Boulder preserves 100% compatibility with unmodified vanilla Terraria 1.4.5.x clients. Server-side plugins can control gameplay, packets, world tiles, NPCs, projectiles, buffs, commands, regions, SSC, and chat, but **cannot**:
- Register brand-new item IDs, tile IDs, sprites, custom shaders, or custom UI windows unknown to the vanilla client.
- Override purely client-computed formulas unless an official protocol packet (`Packet 7`, `Packet 53`, `Packet 104`, `Packet 66`, etc.) provides an authorized lever.

Features requiring new client assets or custom UI protocols belong to modded clients (e.g., tModLoader) or a future optional client extension.
