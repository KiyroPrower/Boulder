# Third-Party Dependencies & License Audit

Before adopting any dependency or referencing external projects (`TShock`, `TSAPI`, `OTAPI`, `Orion`), licenses were verified from upstream repositories and NuGet package manifests.

| Dependency / Reference | License | Usage in Boulder | Distribution Implications |
| --- | --- | --- | --- |
| `OTAPI.Upcoming 3.3.14` | **GPL-3.0** (`COPYING.txt`) | Linked ONLY by `Boulder.Engine.Otapi` and `Boulder.Server` | Any distributed binary linking `OTAPI.Upcoming` must comply with GPL-3.0 copyleft obligations. |
| `ModFramework 1.1.15` / `MonoMod` | MIT | Transitive dependency of `OTAPI.Upcoming` | Permissive. |
| `Microsoft.Extensions.* 9.0.4` | MIT | DI and logging abstractions in `Boulder.Sdk` / `Boulder.Core` | Permissive. |
| `Microsoft.Data.Sqlite 9.0.4` | MIT | Async SQLite WAL storage in `Boulder.Storage` | Permissive. |
| `SQLitePCLRaw.lib.e_sqlite3 2.1.14` | Apache-2.0 (SQLite: Public Domain) | Native SQLite binary in `Boulder.Storage` | Permissive. |
| `TShock 6.2.1` / `TSAPI 6.2.1` | GPL-3.0-or-later | **NOT referenced at compile time.** Zero TShock source code copied. Optional `TShockCompatBridge` loads user-provided binaries dynamically only when explicitly enabled. | Keeps Boulder architecturally and legally independent from TShock. |
| `Pryaxis/orion-core` | GPL-3.0-or-later | Studied as architectural reference only; zero code reused. | None. |

## Clean-Room Boundary

`Boulder.Protocol`, `Boulder.Sdk`, `Boulder.Storage`, `Boulder.Core`, `Boulder.Web`, and official plugins have **zero GPL dependencies**. Only the interchangeable runtime adapter `Boulder.Engine.Otapi` links `OTAPI.Upcoming`.
