# Terraria & Runtime Compatibility Matrix

Compatibility with official Terraria versions is an explicit engineering contract of Boulder. All versions listed below have been compiled and verified against actual binaries rather than assumed.

| Component | Verified Version | Notes |
| --- | --- | --- |
| **Boulder Platform** | `0.4.0` | Modular decoupled runtime (`Boulder.Sdk` API `1.0`) |
| **Terraria Protocol** | `v1.4.5.8` (Protocol `326`) | Verified with vanilla dedicated server load (`Jarona.wld`, 8400×2400 Hardmode) |
| **OTAPI** | `OTAPI.Upcoming 3.3.14` (`+ca9c239`) | `ModFramework 1.1.15`, `MonoMod.RuntimeDetour 25.2.3` |
| **Server Target Framework** | `.NET 9.0` (`Microsoft.NETCore.App 9.0`) | Required because `MonoMod.RuntimeDetour 25.2.3` explicitly targets `.NET 9.0` (blocks `.NET 10.0` at runtime) |
| **Launcher Target Framework** | `.NET 8.0` (`Boulder.exe`) | Delegates to bundled `./dotnet/dotnet.exe` (`9.0.0`) cleanly |
| **Test Suite Runtime** | `.NET 10.0` (`xUnit 2.9.2`) | Core/Protocol/Sdk/Storage/Web/Plugins have zero OTAPI/MonoMod coupling and run cleanly on `.NET 9` and `.NET 10` |
| **SQLite Driver** | `Microsoft.Data.Sqlite 9.0.4` + `SQLitePCLRaw.lib.e_sqlite3 2.1.14` | Patched against `GHSA-2m69-gcr7-jv3q` |
| **Optional TShock Compat Bridge** | `TShock 6.2.1` / `TSAPI 6.2.1` (API `2.1`) | Dynamic reflection host (zero compile-time reference); verified with 33 live plugins |

## Vanilla Client Limitations (Honest Boundaries)

Boulder preserves 100% compatibility with unmodified vanilla Terraria 1.4.5.x clients. Server-side plugins can control gameplay, packets, world tiles, NPCs, projectiles, buffs, commands, regions, SSC, and chat, but **cannot**:
- Register brand-new item IDs, tile IDs, sprites, custom shaders, or custom UI windows unknown to the vanilla client.
- Override purely client-computed formulas unless an official protocol packet (`Packet 7`, `Packet 53`, `Packet 104`, `Packet 66`, etc.) provides an authorized lever.

Features requiring new client assets or custom UI protocols belong to modded clients (e.g., tModLoader) or a future optional client extension.
