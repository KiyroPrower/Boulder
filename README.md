# Boulder — Next-Generation Terraria Server Platform

> **Boulder — Your Server. Your Rules. Your Ecosystem.**

**Boulder v0.5.0-rc2** is a plugin-first, decoupled Terraria dedicated server built on **.NET 10.0.15 LTS** directly over **OTAPI 3.3.15 (Terraria 1.4.6.1 / Protocol 329)** (with clean dual-target MSBuild support for **OTAPI 3.3.14 / Terraria 1.4.5.8** via `-p:BoulderTerrariaTarget=1.4.5.8`) — independently replacing TSAPI and TShock with clean-room `CompactTileStorage` (14 B/tile, 0 GC refs, `-40.8%` Small / `-46.0%` Large RAM reduction), formal plugin manifests, topological dependency resolution, collectible ALC hot-reload, Dual-Layer APIs (High-Level + explicit Low-Level), cross-plugin services, isolated SQLite WAL storage, O(1) spatial regions, packet firewall, microsecond `Avg/P50/P95/P99/Max` profiler + slow-handler watchdog, CLI diagnostics, and an embedded zero-dependency Web Admin UI.

> **Validation Status (`v0.5.0-rc2`):** Clean-room `CompactTileStorage` (`350.85 MB` Small / `575.05 MB` Large, within `0.8–2.2%` of TShock `ConstileationProvider`), `.NET 10.0.15 LTS` upgrade, Terraria `1.4.6.1` (`OTAPI 3.3.15` + x64 GNS fallback) live boot/save/handshake/plugin validation, 31/31 automated tests, and 5-repetition interleaved + Large-world head-to-head benchmarks are verified. **Final stable `v0.5.0` sign-off awaits manual graphical Steam Terraria `1.4.6.1` client gameplay testing** via the turnkey acceptance kit (`scripts/run-vanilla-1461-acceptance.ps1` + [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md)).

---

## v0.5.0-rc2 Engineering Reports & Documentation

- [Tile Storage Root-Cause Analysis (`TILE_STORAGE_ANALYSIS.md`)](TILE_STORAGE_ANALYSIS.md)
- [Clean-Room Compact Tile Storage Implementation (`TILE_STORAGE_IMPLEMENTATION.md`)](TILE_STORAGE_IMPLEMENTATION.md)
- [Terraria 1.4.6.1 / OTAPI 3.3.15 Compatibility (`TERRARIA_1.4.6.1_COMPATIBILITY.md`)](TERRARIA_1.4.6.1_COMPATIBILITY.md)
- [Vanilla 1.4.6.1 Client Acceptance Checklist & Kit (`VANILLA_CLIENT_ACCEPTANCE.md`)](VANILLA_CLIENT_ACCEPTANCE.md)
- [5-Rep Interleaved & Large-World Benchmarks vs TShock 6.2.1 (`PERFORMANCE_COMPARISON.md`)](PERFORMANCE_COMPARISON.md)
- [.NET 10.0.15 LTS Runtime Compatibility (`RUNTIME_COMPATIBILITY.md`)](RUNTIME_COMPATIBILITY.md)
- [Engine Validation & Audit (`ENGINE_VALIDATION.md`)](ENGINE_VALIDATION.md)
- [Plugin Integration, Hot-Reload & Resilience (`PLUGIN_INTEGRATION_TESTS.md`)](PLUGIN_INTEGRATION_TESTS.md)
- [Licenses & GPL-3.0 Legal Audit](docs/architecture/LICENSES.md)
- [Compatibility Matrix](docs/architecture/COMPATIBILITY.md)
- [Architecture Overview](docs/ARCHITECTURE.md)
- [ADR-001: Engine-Decoupled Core + OTAPI](docs/architecture/ADRs/ADR-001-otapi-engine-abstraction.md)
- [ADR-002: Plugin-First, Manifest Lifecycle & Collectible ALC](docs/architecture/ADRs/ADR-002-plugin-first-and-collectible-alc.md)
- [ADR-003: Non-Blocking Async SQLite WAL & Isolated Storage](docs/architecture/ADRs/ADR-003-storage-and-async-wal.md)
- [ADR-004: Dual-Layer API (High-Level + Low-Level)](docs/architecture/ADRs/ADR-004-high-and-low-level-api.md)
- [Plugin Development Guide](docs/PLUGIN_GUIDE.md)
- [Administration CLI & Configuration](docs/administration/CLI_AND_CONFIG.md)

---

## Why Boulder vs. TShock?

| Capability | TShock / TSAPI | Boulder v0.5.0-rc2 |
| --- | --- | --- |
| **Tile Memory Engine** | GPL-3.0 `ConstileationProvider` / `HeapTile` | **Clean-room MIT `CompactTileStorage` (14 B/tile contiguous struct array, 0 GC refs, lazy right-sized: `350.85 MB` Small / `575.05 MB` Large — `-40.8%` to `-46.0%` RAM vs vanilla OTAPI)** |
| **Runtime & Terraria Support** | `.NET 9` (EOL), `1.4.5.8` only | **`.NET 10.0.15 LTS` (`net10.0`), dual-target `Terraria 1.4.6.1` (`OTAPI 3.3.15`, default) + `1.4.5.8` (`OTAPI 3.3.14`)** |
| **Plugin Lifecycle & Manifests** | Raw DLL load, no dependency graph or conflict checks | **Formal lifecycle (`Discovered -> Validated -> DependenciesResolved -> Loaded -> Initialized -> Enabled -> Disabled -> Unloaded`), `plugin.json` v1.0 manifests, Kahn topological sort, cycle/conflict/API checks** |
| **Plugin Hot-Reload** | Impossible (requires full server restart) | **Collectible `AssemblyLoadContext` hot-reload** with shadow-copied stream loading (zero Windows file locks) and automatic resource/service/timer cleanup |
| **Dual-Layer API & Cross-Plugin Services** | Global statics, no service registry | **High-Level (`IWorld`, `INpc`, `IProjectile`, `IBoulderPlayer`, `IPluginStorage`, `IServiceRegistry`) + explicit opt-in Low-Level (`ILowLevelAccess`, inbound/outbound `PacketPipeline`)** |
| **Admin CLI & Safe Migration** | Manual edits | **`Boulder.exe doctor`, `config validate`, `plugins list`, `migrate --dry-run` (read-only), optional `TShockCompatBridge`** |
| **Plugin Architecture** | Static singletons, manual hook cleanup, no DI | **Isolated DI, `[Command]`, typed `LoadConfig<T>()`, auto-cleaned `RunEvery`/`RunAfter` scheduler, priority `IEventBus`** |
| **Packet Handling** | `MemoryStream` + `BinaryReader` allocations | **Zero-allocation inbound + outbound `PacketPipeline`**, `SendRawPacket`, `SendNpcBuff`, and per-player `SendWorldInfoOverride` |
| **Anti-Flood / Security** | Ad-hoc checks scattered across handlers | **Built-in `PacketFirewallMiddleware`** (sliding-window rate limits, tile/projectile spam guards, oversized drop, auto-kick) |
| **Region Lookups** | O(N) linear scan over every region on every tile edit | **O(1) 32×32 chunk-indexed `SpatialRegionIndex`** with overlapping priority resolution & custom flags |
| **Storage & Persistence** | Blocking synchronous SQLite/MySQL on main thread | **100% Async SQLite WAL** (`journal_mode=WAL`) with serialized write transactions and concurrent reads |
| **Permissions (RBAC)** | Flat lists, awkward inheritance | **Layered inheritance + wildcards (`boulder.admin.*`) + explicit negations (`-boulder.admin.stop`)** |
| **Password Security** | Legacy BCrypt/old hashes | **PBKDF2-SHA512** (120,000 iterations, cryptographic salt, constant-time compare) |
| **Server-Side Characters (SSC)** | Fragile overwrites, no built-in versioning | **Atomic transactional snapshots** with rolling backup history & instant `/ssc rollback <user> <ver>` |
| **Observability** | None built-in | **Microsecond 60 TPS & per-plugin/subsystem profiler** (`/tps`, `/profiler`) |
| **Admin UI & API** | Legacy JSON REST only | **Zero-AspNetCore-dependency live Web Dashboard + Bearer REST API + real-time WebSocket console** (runs on pure `.NET 10`) |
| **Testability** | Coupled to `Terraria.Main` globals | **`Boulder.Protocol`, `Boulder.Sdk`, `Boulder.Storage`, `Boulder.Core`, `Boulder.Web` have ZERO OTAPI dependency** |

---

## Repository Layout

```text
Boulder/
├── src/
│   ├── Boulder.Protocol/       # Zero-alloc Terraria binary reader/writer & PacketPipeline
│   ├── Boulder.Sdk/            # Clean, OTAPI-free Plugin SDK (DI, [Command], IEventBus, Models)
│   ├── Boulder.Storage/        # 100% async SQLite WAL database & repositories (Accounts, Groups, Bans, Regions, SSC)
│   ├── Boulder.Core/           # Hot-reload PluginManager, O(1) SpatialRegionIndex, RBAC, Firewall, 60 TPS Profiler
│   ├── Boulder.Web/            # Embedded Live Web Admin UI + REST API + WebSocket console
│   ├── Boulder.Engine.Otapi/   # Direct OTAPI 3.3.15/3.3.14 adapter + Clean-room CompactTileStorage (Zero TSAPI/TShock)
│   ├── Boulder.Launcher/       # Smart .NET 10 LTS bootstrapper (4 MB stack size, user-local/bundled runtime detection)
│   └── Boulder.Server/         # Executable server host (OTAPI mode + CLI + --headless / --self-check)
├── plugins/
│   ├── Boulder.SamplePlugin/      # Reference hot-reloadable plugin
│   ├── Boulder.IntegrationProbe/  # Real-engine live verification & /probe tiletest plugin
│   └── Boulder.HappinessRemoval/  # Vanilla NPC Happiness removal via dialogue-scoped WorldInfo + Lovestruck
├── scripts/
│   └── run-vanilla-1461-acceptance.ps1  # Turnkey isolated Terraria 1.4.6.1 vanilla client acceptance harness
├── tests/
│   └── Boulder.Tests/             # xUnit suite (31 tests: CompactTileStorage, Protocol, RBAC, Regions, WAL SSC, ALC Hot-Reload, Resilience)
└── docs/
    ├── ARCHITECTURE.md            # Deep architectural overview
    └── PLUGIN_GUIDE.md            # Developer guide (DI, packets, config, scheduler, hot-reload)
```

---

## Quick Start

### Requirements
- [.NET 10 LTS Runtime / SDK](https://dotnet.microsoft.com/download) (`net10.0`, tested on `.NET 10.0.15` / `SDK 10.0.404`, supported through November 2028)

### Build & Test (Default: Terraria `1.4.6.1` / `OTAPI 3.3.15`)
```powershell
dotnet build -c Release
dotnet test -c Release --no-build
```

### Build & Test for Terraria `1.4.5.8` (`OTAPI 3.3.14` / Environment A)
```powershell
dotnet build -c Release -p:BoulderTerrariaTarget=1.4.5.8
dotnet test -c Release -p:BoulderTerrariaTarget=1.4.5.8 --no-build
```

### Run Terraria `1.4.6.1` Dedicated Server (Direct OTAPI + `CompactTileStorage`)
```powershell
dotnet run --project src/Boulder.Server -c Release -- -world "C:\path\to\World.wld" -port 7777
```

### Run Turnkey Disposable Vanilla `1.4.6.1` Client Acceptance Kit
```powershell
powershell -ExecutionPolicy Bypass -File scripts\run-vanilla-1461-acceptance.ps1
```

### Run Headless Control-Plane Mode (Web Dashboard + Plugins + SQLite WAL without a `.wld` file)
```powershell
dotnet run --project src/Boulder.Server -c Release -- --headless
```

On first launch, Boulder generates `boulder.json` (including a cryptographically random `WebAdmin.ApiToken`) and `data/boulder.db` (SQLite WAL) with default RBAC groups (`guest`, `member`, `moderator`, `admin`, `owner`).

Open **`http://127.0.0.1:7878`** in your browser and paste your `ApiToken` to access the live TPS sparkline, WebSocket console, player list, 60 TPS profiler, and one-click Plugin Hot-Reload UI.

---

## Writing a Hot-Reloadable Plugin

Reference `Boulder.Sdk` and `Boulder.Protocol` with `<Private>false</Private>`:

```csharp
public sealed class MyPlugin : BoulderPluginBase
{
    public override PluginMetadata Metadata { get; } = new(
        "acme.welcome", "Welcome Plugin", new Version(1, 0, 0), "You");

    public override ValueTask OnEnableAsync(IPluginContext ctx, CancellationToken ct = default)
    {
        ctx.RegisterCommands(this);
        ctx.Subscribe<PlayerJoinedEvent>(e => e.Player.SendSuccess($"Welcome, {e.Player.Name}!"));
        return ValueTask.CompletedTask;
    }

    [Command("ping", Description = "Responds with pong.")]
    public void Ping(CommandContext ctx) => ctx.ReplySuccess("Pong!");
}
```

Drop the compiled `.dll` into `plugins/` and reload live at any time with:
```text
/plugins reload acme.welcome
```
No file locking, no server restart, no kicked players.

---

## REST & WebSocket API (`/api/v1/*`)

Authenticate with header `Authorization: Bearer <WebAdmin.ApiToken>` (or `?token=<token>` for WebSockets):

- `GET  /api/v1/health` — Public server liveness check
- `GET  /api/v1/metrics` — Live 60 TPS stats, memory, packet counters, and per-plugin profiler timings
- `GET  /api/v1/players` — Online players list
- `POST /api/v1/players/{id}/kick` — Kick player `{ "reason": "..." }`
- `GET  /api/v1/plugins` — Loaded plugins & reload counts
- `POST /api/v1/plugins/{id}/reload` — Hot-reload plugin in place via collectible ALC
- `POST /api/v1/plugins/{id}/unload` — Unload plugin and release memory
- `GET  /api/v1/regions` — Spatial regions
- `GET  /api/v1/bans` — Active bans
- `POST /api/v1/command` — Execute console command `{ "command": "/status" }`
- `WS   /ws/console?token=...` — Bi-directional live JSON log stream + command execution
