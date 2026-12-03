# Terraria & Runtime Compatibility Matrix

Compatibility with official Terraria versions is an explicit engineering contract of Boulder. All versions listed below have been compiled and verified against actual binaries rather than assumed.

| Component | Verified Version | Notes |
| --- | --- | --- |
| **Boulder Platform** | `0.5.0` | Official release — modular decoupled runtime (`Boulder.Sdk` API `1.0`) + clean-room `CompactTileStorage` & zero-alloc `CompactTileWorldSerializer` — see [`RELEASE_NOTES_v0.5.0.md`](../../RELEASE_NOTES_v0.5.0.md) & [`TILE_STORAGE_IMPLEMENTATION.md`](../../TILE_STORAGE_IMPLEMENTATION.md) |
| **Terraria Protocol** | `v1.4.6.1` (Protocol `329`) | Single-target build via `OTAPI.Upcoming 3.3.15`; matches current Steam vanilla `Terraria.exe` `1.4.6.1` (see [`TERRARIA_1.4.6.1_COMPATIBILITY.md`](../../TERRARIA_1.4.6.1_COMPATIBILITY.md)) |
| **OTAPI & MonoMod** | `OTAPI.Upcoming 3.3.15` + `MonoMod.RuntimeDetour 25.3.6` | Explicit `MonoMod.RuntimeDetour 25.3.6` (`MonoMod.Core 1.3.6`) enables official `.NET 10.0 LTS` support; automatic `Netplay.UseGNS` fallback on x64 when `GNS_Wrapper.dll` is absent |
| **Tile Storage Engine** | `CompactTileStorage` (default, 14 B/tile, 0 GC refs) + `CompactTileWorldSerializer` (`0 B` save handle allocs) / `DefaultTileStorage` | Clean-room interchangeable `IWorldTileStorage` (`Engine.TileStorage.Provider = "compact" \| "default"`), MIT-licensed, zero GPL-3.0 code |
| **Server & Plugin Target Framework** | `.NET 10.0 LTS` (`Microsoft.NETCore.App 10.0.15`, SDK `10.0.404`) | Updated to latest `.NET 10.0.15` LTS patch (Dec 2026) — empirically verified in [`RUNTIME_COMPATIBILITY.md`](../../RUNTIME_COMPATIBILITY.md) |
| **Launcher Target Framework** | `.NET 10.0 LTS` (`Boulder.exe`) | Prefers bundled `./dotnet`, then user-local `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe` (`10.0.15`), then `PATH` `dotnet`, setting `DOTNET_DefaultStackSize=400000` (4 MB) |
| **Test Suite Runtime** | `.NET 10.0 LTS` (`xUnit 2.9.2`) | Core/Protocol/Sdk/Storage/Web/Plugins + `CompactTileStorage` parity/fuzz/microbench + byte-for-byte Save/Load & allocation forensics + network RLE parity + Resilience & hot-reload (verified on `OTAPI 3.3.15` / Terraria `1.4.6.1`) |
| **SQLite Driver** | `Microsoft.Data.Sqlite 9.0.4` + `SQLitePCLRaw.lib.e_sqlite3 2.1.14` | WAL journaling, patched against `GHSA-2m69-gcr7-jv3q` |
| **Plugin Runtime** | Pure Boulder Native (`Boulder.Sdk` API `1.0` & `2.0`) | Zero TSAPI / zero TShock plugin bridge; collectible `AssemblyLoadContext` hot-reload with deterministic unload |

## Vanilla Client Limitations (Honest Boundaries)

Boulder preserves 100% compatibility with unmodified vanilla Terraria `1.4.6.1` clients. Server-side plugins can control gameplay, packets, world tiles, NPCs, projectiles, buffs, commands, regions, SSC, and chat, but **cannot**:
- Register brand-new item IDs, tile IDs, sprites, custom shaders, or custom UI windows unknown to the vanilla client.
- Override purely client-computed formulas unless an official protocol packet (`Packet 7`, `Packet 53`, `Packet 104`, `Packet 66`, etc.) provides an authorized lever.

Features requiring new client assets or custom UI protocols belong to modded clients (e.g., tModLoader) or a future optional client extension.
