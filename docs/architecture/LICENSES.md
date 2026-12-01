# Third-Party Dependencies & Legal License Audit (Boulder v0.5.0-rc2)

> **Disclaimer:** This document is a technical engineering inventory of Boulder's direct, transitive, and runtime-loaded dependencies as verified from NuGet package manifests (`.nuspec`) and bundled license files (`COPYING.txt`). **It is NOT legal advice.** Any public, commercial, or binary distribution of Boulder requires formal review by qualified open-source / intellectual-property legal counsel.

---

## 1. Direct and Transitive Dependency Inventory

All versions and licenses below were verified directly from resolved `.nuspec` metadata in `Boulder.sln` (`net10.0`, Release configuration).

| Package / Component | Version | Verified License | Scope in Boulder | Distribution Implication |
| :--- | :--- | :--- | :--- | :--- |
| **`OTAPI.Upcoming`** | `3.3.15` (`1.4.6.1`) / `3.3.14` (`1.4.5.8`) | **GPL-3.0** (`COPYING.txt` bundled) + patches Re-Logic TerrariaServer | Direct reference in `Boulder.Engine.Otapi` (transitively linked into `Boulder.Server`) | **Strong copyleft (GPL-3.0).** Also embeds/modifies Terraria server code (see Section 3). |
| **Boulder `CompactTileStorage`** | `0.5.0-rc2` | **Boulder First-Party Clean-Room Code** | `src/Boulder.Engine.Otapi/TileStorage/` | **100% original implementation.** Zero GPL-3.0 code copied from TShock/TSAPI `TileProvider`, `HeapTile`, or `ConstileationProvider`. Note: because it compiles into `Boulder.Engine.Otapi` and implements `Terraria.ITile` / `ModFramework.ICollection<ITile>` in the same process as `OTAPI.dll`, binary distribution alongside `OTAPI.dll` remains subject to GPL-3.0 analysis in Section 2. |
| **`GNS_Wrapper.dll` (Steam Terraria `1.4.6.1`)** | *(NOT bundled)* | Proprietary / Valve GNS wrapper | **NOT referenced or redistributed by Boulder.** Probed dynamically at runtime; Boulder falls back cleanly to standard TCP when absent. | Zero redistribution liability. |
| **`ModFramework`** | `1.1.15` | MIT (`LICENSE.txt` in upstream repo) | Transitive of `OTAPI.Upcoming` | Permissive; preserve copyright notice. |
| **`MonoMod`** | `22.7.31.1` | MIT | Transitive of `OTAPI.Upcoming` | Permissive; preserve copyright notice. |
| **`MonoMod.RuntimeDetour`** | `25.3.6` | MIT | Direct in `Boulder.Engine.Otapi` (upgrades OTAPI's `25.2.3` for `.NET 10 LTS`) | Permissive; preserve copyright notice. |
| **`MonoMod.Core`** | `1.3.6` | MIT | Transitive of `MonoMod.RuntimeDetour` | Permissive; preserve copyright notice. |
| **`MonoMod.Utils`** | `25.0.14` | MIT | Transitive of `MonoMod.RuntimeDetour` | Permissive; preserve copyright notice. |
| **`MonoMod.Backports`** | `1.1.2` | MIT | Transitive of `MonoMod.RuntimeDetour` | Permissive; preserve copyright notice. |
| **`MonoMod.ILHelpers`** | `1.1.0` | MIT | Transitive of `MonoMod.RuntimeDetour` | Permissive; preserve copyright notice. |
| **`Mono.Cecil`** | `0.11.6` | MIT | Transitive of `ModFramework` / `MonoMod` | Permissive; preserve copyright notice. |
| **`Steamworks.NET`** | `2024.8.0` | MIT | Transitive of `OTAPI.Upcoming` | Permissive; preserve copyright notice. |
| **`Newtonsoft.Json`** | `13.0.3` | MIT | Transitive of `OTAPI.Upcoming` | Permissive; preserve copyright notice. |
| **`System.IO.Packaging`** | `9.0.2` | MIT | Transitive of `OTAPI.Upcoming` | Permissive; preserve copyright notice. |
| **`NuGet.Common` / `Configuration` / `Frameworks` / `Packaging` / `Protocol` / `Versioning`** | `6.13.2` | Apache-2.0 | Transitive of `ModFramework` | Permissive; preserve Apache-2.0 license & NOTICE. (Apache-2.0 is GPL-3.0 compatible.) |
| **`Microsoft.Extensions.DependencyInjection` (+ `.Abstractions`)** | `9.0.4` | MIT | `Boulder.Sdk`, `Boulder.Core`, `Boulder.Server` | Permissive; preserve copyright notice. |
| **`Microsoft.Extensions.Logging` (+ `.Abstractions`)** | `9.0.4` | MIT | `Boulder.Sdk`, `Boulder.Core`, `Boulder.Server` | Permissive; preserve copyright notice. |
| **`Microsoft.Data.Sqlite`** | `9.0.4` | MIT | `Boulder.Storage` | Permissive; preserve copyright notice. |
| **`SQLitePCLRaw.lib.e_sqlite3`** | `2.1.14` | Apache-2.0 (native SQLite: Public Domain) | `Boulder.Storage` | Permissive; preserve Apache-2.0 license. |
| **`TShock` / `TSAPI`** *(optional external)* | `6.2.1` | **GPL-3.0-or-later** | **Not referenced at compile time.** Optionally loaded at runtime via reflection ONLY if administrator explicitly enables `Compat.EnableTShockPluginBridge` and supplies their own binaries. | Same-process runtime loading of GPL-3.0 plugins/TSAPI carries copyleft risk if distributed together; Boulder must NEVER bundle `TShockAPI.dll` or `TerrariaServer.dll` in its own releases. |
| **`xunit` / `Microsoft.NET.Test.Sdk`** | `2.9.2` / `17.12.0` | Apache-2.0 / MIT | Test-only (`tests/Boulder.Tests`), never shipped in runtime output | Build/test only. |

---

## 2. Critical Analysis: Same-Process Linking & Why `.NET` Project Separation Is NOT Legal Insulation

Earlier documentation referred to a "clean-room boundary" because `Boulder.Protocol`, `Boulder.Sdk`, `Boulder.Storage`, `Boulder.Core`, `Boulder.Web`, and native plugins do not carry a direct `<PackageReference>` to `OTAPI.Upcoming`.

**That architectural modularity MUST NOT be mistaken for legal immunity from GPL-3.0.**

Specifically:

1. **Same-process execution (`Boulder.Server`):** When `Boulder.Server` runs as a Terraria dedicated server, it loads `Boulder.Engine.Otapi.dll`, `OTAPI.dll` (GPL-3.0), `Boulder.Core.dll`, `Boulder.Protocol.dll`, `Boulder.Sdk.dll`, `Boulder.Storage.dll`, and `Boulder.Web.dll` inside **the same `.NET` CLR process and shared memory address space**.
2. **Tight semantic and data coupling:** `Boulder.Engine.Otapi` directly invokes Terraria static globals (`Terraria.Main`, `Terraria.Netplay`, `Terraria.WorldFile`, `Terraria.NetMessage`), subscribes to `OTAPI.Hooks.*`, installs `MonoMod.RuntimeDetour` patches on `On.Terraria.*`, and exchanges live memory objects (`Player`, `NPC`, `ITile`, packet buffers) with `Boulder.Core` and plugins.
3. **GPL-3.0 copyleft scope on distributed binaries:** Under the Free Software Foundation's established interpretation of GPL-3.0 (and common OSS compliance practice), dynamic linking of a GPL-3.0 library (`OTAPI.dll`) within the same process generally causes **the combined distributed application (`Boulder.Server` and all assemblies shipped and linked to form that executable work)** to be treated as a single combined work subject to GPL-3.0 terms upon distribution.
4. **No blanket exemption for non-OTAPI projects:** Separating `Boulder.Core`, `Boulder.Sdk`, `Boulder.Protocol`, `Boulder.Storage`, and `Boulder.Web` into distinct `.csproj` files improves testability, maintainability, and future engine replaceability — **it does NOT by itself exempt those libraries from GPL-3.0 obligations when they are distributed together with `Boulder.Engine.Otapi` and `OTAPI.dll` as a single server product.**
5. **Plugin ecosystem implications:** Third-party plugins compiled solely against `Boulder.Sdk` and `Boulder.Protocol` (zero direct OTAPI references) still execute inside the same process when loaded into a running `Boulder.Server` backed by `OTAPI.dll`. Whether independently distributed third-party plugins targeting a clean-room `Boulder.Sdk` contract constitute derivative works of `OTAPI.Upcoming` under GPL-3.0 is a nuanced legal question that depends on jurisdiction, API generality, and distribution method.

---

## 3. Additional Proprietary IP Consideration (`OTAPI.dll` / Re-Logic Terraria)

`OTAPI.Upcoming` is not merely a standalone GPL-3.0 library: its NuGet package distributes binary-patched assemblies derived from Re-Logic's proprietary `TerrariaServer.exe` (`Terraria 1.4.5.8`), along with embedded dependencies (`Ionic.Zip.CF.dll`, `ReLogic.dll`, etc.).

- **Consequence:** Distributing a pre-packaged release ZIP containing `OTAPI.dll` involves **both** GPL-3.0 obligations (for OTAPI's patches/modifications) **and** Re-Logic's proprietary copyright / Terraria EULA considerations.
- Many Terraria server projects mitigate redistribution risk by shipping source or build scripts that fetch `OTAPI.Upcoming` during user build/install rather than redistributing `TerrariaServer` assets commercially, or by clarifying compliance with Re-Logic's modding policies.

---

## 4. Practical Distribution Obligations (When Shipping `Boulder.Server` with `OTAPI.Upcoming`)

If Boulder binaries linked with `Boulder.Engine.Otapi` and `OTAPI.Upcoming` are distributed to third parties, the distributor should expect to comply with **full GPL-3.0 obligations** for the combined work unless counsel advises otherwise:

1. **License compatibility of Boulder's own code:** Boulder's combined distributed server binary must be licensed under **GPL-3.0** (or a GPL-3.0-compatible permissive license such as MIT / Apache-2.0 whose combined binary distribution is offered under GPL-3.0).
2. **Corresponding Source:** Provide complete corresponding source code (including build scripts and interface definitions) for the distributed combined work under GPL-3.0 Section 6.
3. **Preserve all license & notice files:** Ship `COPYING.txt` (GPL-3.0 full text for OTAPI), MIT copyright notices (`MonoMod*`, `ModFramework`, `Mono.Cecil`, `Newtonsoft.Json`, `Steamworks.NET`, `Microsoft.*`), and Apache-2.0 notices (`NuGet.*`, `SQLitePCLRaw.lib.e_sqlite3`).
4. **No incompatible additional restrictions:** Do not apply proprietary license restrictions, anti-relinking terms, or DRM over the GPL-3.0 combined binary.
5. **Do NOT bundle TShock/TSAPI:** Never include `TShockAPI.dll` or `TerrariaServer.dll` in Boulder distributions; keep `TShockCompatBridge` strictly opt-in using user-supplied files.

---

## 5. Open Points Requiring Qualified Legal Counsel Review

Before publishing public releases, binaries, or commercial hosting offerings based on Boulder, obtain qualified legal advice on:

1. **Choice of outbound license for Boulder's own source code** (e.g., dual-structure MIT/Apache-2.0 for standalone `Boulder.Sdk`/`Boulder.Protocol` + GPL-3.0 for `Boulder.Engine.Otapi` and combined `Boulder.Server` distributions, vs unified GPL-3.0).
2. **Permissibility of redistributing `OTAPI.dll`** (containing patched Re-Logic `TerrariaServer` IL) in GitHub Releases or installers under Re-Logic's EULA and copyright terms.
3. **GPL-3.0 applicability to third-party plugins** compiled exclusively against `Boulder.Sdk` (and distributed separately from Boulder) when loaded into an OTAPI-backed process at runtime, including whether a GPL-3.0 classpath/plugin linking exception is even legally effective when `OTAPI.Upcoming` itself carries no such exception.
4. **Long-term legal insulation option:** If permissive/proprietary engine licensing is ever required, the ONLY legally clean architectural path is replacing `Boulder.Engine.Otapi` with an independent clean-room server engine that shares zero process/code lineage with GPL-3.0 `OTAPI` or proprietary `TerrariaServer` binaries.
