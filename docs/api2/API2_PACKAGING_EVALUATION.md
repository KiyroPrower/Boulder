# API 2.0 — NuGet Packaging & XML Documentation Evaluation

- **Evaluated on:** 2026-12-02 (`0.6.0-alpha.1`)
- **Decision:** **Do NOT publish public NuGet packages while API 2.0 remains `alpha`.** Keep consumption via `ProjectReference` or local `dotnet pack` until graphical client acceptance and 1–2h multiplayer soak pass and contracts freeze for `beta`.

## 1. Dry-Run `dotnet pack` Evaluation (Local `%TEMP%`, Not Published)

All four public API layers already pack cleanly with `dotnet pack -c Release` (`exit 0`):

| Package | Dry-Run Artifact | Size | Depends On |
| :--- | :--- | ---: | :--- |
| `Boulder.Protocol` | `Boulder.Protocol.0.6.0-alpha.1.nupkg` | `21.5 KB` | *(none)* |
| `Boulder.Sdk` | `Boulder.Sdk.0.6.0-alpha.1.nupkg` | `87.4 KB` | `Boulder.Protocol`, `Microsoft.Extensions.*.Abstractions` |
| `Boulder.Hooking` | `Boulder.Hooking.0.6.0-alpha.1.nupkg` | `20.6 KB` | `Boulder.Sdk`, `MonoMod.RuntimeDetour 25.3.6` |
| `Boulder.Engine.Api` | `Boulder.Engine.Api.0.6.0-alpha.1.nupkg` | `13.0 KB` | `Boulder.Sdk`, `Boulder.Hooking`, `OTAPI.Upcoming $(OtapiUpcomingVersion)` |

### Packaging Gaps To Resolve Before Beta Publication

1. **Dual-target `Boulder.Engine.Api` split:** `Boulder.Engine.Api` compiles against `$(OtapiUpcomingVersion)` (`3.3.14` for `1.4.5.8`, `3.3.15` for `1.4.6.1`). Publishing a single `Boulder.Engine.Api` package pins one OTAPI version; before beta/NuGet, either publish target-suffixed meta/engine packages (`Boulder.Engine.Api.1458` / `Boulder.Engine.Api.1461`) or document `<PackageReference Include="OTAPI.Upcoming" />` version override clearly.
2. **NuGet metadata & symbols:** Add `<PackageLicenseExpression>MIT</PackageLicenseExpression>`, `<PackageReadmeFile>`, `<RepositoryUrl>`, `<IncludeSymbols>true</IncludeSymbols>`, `<SymbolPackageFormat>snupkg</SymbolPackageFormat>`, and `<IsPackable>true</IsPackable>` explicitly on the four public packages (and `<IsPackable>false</IsPackable>` on internal host projects).
3. **Runtime asset exclusion for plugins:** Plugins must never copy host assemblies beside their plugin DLL (`Private="false" ExcludeAssets="runtime"`). A future `buildTransitive/Boulder.Sdk.targets` (or `PrivateAssets="all"` guidance in the template) can enforce this automatically for NuGet consumers.

## 2. Empirical XML Documentation Coverage (`CS1591` Audit)

Measured per project with `--no-dependencies -p:GenerateDocumentationFile=true -p:NoWarn=""`:

| Project | `<GenerateDocumentationFile>` Enabled | Documented XML Members | Missing XML Members (`CS1591`) | Primary Gap |
| :--- | :---: | ---: | ---: | :--- |
| `Boulder.Protocol` | No (`false` via `Directory.Build.props`) | `29` | `468` | `PacketId` enum members (165 entries) & `TypedPackets` positional record parameters |
| `Boulder.Sdk` | Yes (`CS1591` suppressed) | `290` | `2,010` | Event properties/constructors across 89 event classes & legacy SDK 1.0 interfaces |
| `Boulder.Hooking` | Yes (`CS1591` suppressed) | `29` | `106` | `HookManager`/`ReflectionService` concrete implementations & handle properties |
| `Boulder.Engine.Api` | Yes (`CS1591` suppressed) | `35` | `84` | `EngineVersionAdapter` & `BoulderEngineAccess` concrete implementations |

### Recommendation

- **Now (`0.6.0-alpha.1`):** Keep `GenerateDocumentationFile=true` on `Boulder.Sdk`, `Boulder.Hooking`, and `Boulder.Engine.Api` (all primary interfaces, classes, and event summaries already ship IntelliSense XML). Do **not** publish to NuGet while public contracts can still evolve from graphical client acceptance findings.
- **Before `0.6.0-beta.1`:** Enable `GenerateDocumentationFile=true` on `Boulder.Protocol`, complete XML docs on high-traffic public interfaces (`IBoulderPlayer`, `IWorld`, `IEventBus`, `IPacketService`, `IHookManager`, `IBoulderEngineAccess`, `TypedPackets`), add NuGet metadata/READMEs, and ship a `dotnet new` template pack (`Boulder.Templates`).
