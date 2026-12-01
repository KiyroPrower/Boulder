# Boulder — Next-Generation Terraria Server Platform

> **Boulder — Your Server. Your Rules. Your Ecosystem.**

**Boulder v0.5.0-rc1** is a plugin-first, decoupled Terraria dedicated server built on **.NET 10 LTS** directly over **OTAPI 3.3.14 (Terraria 1.4.5.8 / Protocol 326)** — independently replacing TSAPI and TShock with formal plugin manifests, topological dependency resolution, collectible ALC hot-reload, Dual-Layer APIs (High-Level + explicit Low-Level), cross-plugin services, isolated SQLite WAL storage, O(1) spatial regions, packet firewall, microsecond `Avg/P50/P95/P99/Max` profiler + slow-handler watchdog, CLI diagnostics, and an embedded zero-dependency Web Admin UI.

> **Validation Status:** Pure-Boulder OTAPI boot, world generation/load/save, TCP Terraria protocol handshake, `Boulder.IntegrationProbe` real-engine execution + live hot-reload, resilience isolation, and head-to-head benchmarks vs TShock 6.2.1 are verified. **Final `v0.5.0` sign-off awaits graphical vanilla Terraria client gameplay testing** (see [ENGINE_VALIDATION.md](ENGINE_VALIDATION.md)).

---

## v0.5.0 Engine Validation Reports & Documentation

- [Engine Validation & Audit (`ENGINE_VALIDATION.md`)](ENGINE_VALIDATION.md)
- [.NET 10 LTS Runtime Compatibility (`RUNTIME_COMPATIBILITY.md`)](RUNTIME_COMPATIBILITY.md)
- [Plugin Integration, Hot-Reload & Resilience (`PLUGIN_INTEGRATION_TESTS.md`)](PLUGIN_INTEGRATION_TESTS.md)
- [Real Head-to-Head Benchmarks vs TShock 6.2.1 (`PERFORMANCE_COMPARISON.md`)](PERFORMANCE_COMPARISON.md)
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

| Capability | TShock / TSAPI | Boulder v0.4.0 |
| --- | --- | --- |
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
| **Admin UI & API** | Legacy JSON REST only | **Zero-AspNetCore-dependency live Web Dashboard + Bearer REST API + real-time WebSocket console** (runs on pure `.NET 9`) |
| **Testability** | Coupled to `Terraria.Main` globals | **`Boulder.Protocol`, `Boulder.Sdk`, `Boulder.Storage`, `Boulder.Core`, `Boulder.Web` have ZERO OTAPI dependency** |

---

## Repository Layout

```text
Boulder/
├── src/
│   ├── Boulder.Protocol/       # Zero-alloc Terraria 1.4.5 binary reader/writer & PacketPipeline
│   ├── Boulder.Sdk/            # Clean, OTAPI-free Plugin SDK (DI, [Command], IEventBus, Models)
│   ├── Boulder.Storage/        # 100% async SQLite WAL database & repositories (Accounts, Groups, Bans, Regions, SSC)
│   ├── Boulder.Core/           # Hot-reload PluginManager, O(1) SpatialRegionIndex, RBAC, Firewall, 60 TPS Profiler
│   ├── Boulder.Web/            # Embedded Kestrel Live Web Admin UI + REST API + WebSocket console
│   ├── Boulder.Engine.Otapi/   # Direct OTAPI 3.3.14 runtime adapter (Zero TSAPI, Zero TShock)
│   └── Boulder.Server/         # Executable server host (OTAPI mode + --headless / --self-check)
├── plugins/
│   ├── Boulder.SamplePlugin/      # Reference hot-reloadable plugin
│   └── Boulder.HappinessRemoval/  # Vanilla 1.4.5 NPC Happiness removal via dialogue-scoped WorldInfo + Lovestruck
├── tests/
│   └── Boulder.Tests/             # xUnit suite (Protocol, RBAC, Regions, WAL SSC, ALC Hot-Reload, HappinessRemoval, Web API)
└── docs/
    ├── ARCHITECTURE.md            # Deep architectural overview
    └── PLUGIN_GUIDE.md            # Developer guide (DI, packets, config, scheduler, hot-reload)
```

---

## Quick Start

### Requirements
- [.NET 10 LTS Runtime / SDK](https://dotnet.microsoft.com/download) (`net10.0`, supported through November 2028)

### Build & Test
```powershell
dotnet build -c Release
dotnet test
```

### Run Terraria 1.4.5 Dedicated Server (Direct OTAPI)
```powershell
dotnet run --project src/Boulder.Server -c Release -- -world "C:\path\to\World.wld" -port 7777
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
