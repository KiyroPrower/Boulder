# Boulder — Next-Generation Terraria 1.4.5 Server

**Boulder** is a modern, decoupled, high-performance Terraria dedicated server built in **.NET 9** directly on top of **OTAPI 3.3.14 (Terraria 1.4.5.x)** — completely replacing **both TerrariaServerAPI (TSAPI) and TShock**.

100% of vanilla Terraria 1.4.5 gameplay (bosses, AI, liquids, wiring, Shimmer, worldgen, vanilla client compatibility) works out of the box from Day 1, while eliminating the decade-old architectural bottlenecks of TShock.

---

## Why Boulder vs. TShock?

| Capability | TShock / TSAPI | Boulder v0.3.0 |
| --- | --- | --- |
| **Plugin Hot-Reload** | Impossible (requires full server restart) | **True collectible `AssemblyLoadContext` hot-reload** with shadow-copied stream loading (zero Windows file locks!) |
| **Legacy TShock 6.x Plugins** | Native only | **Optional zero-compile-dependency `TShockCompatBridge`** hosting existing `ServerPlugins/*.dll` alongside native Boulder plugins |
| **TShock Auto-Migration** | Manual | **Non-destructive `TShockMigrator`** imports `tshock/config.json`, `sscconfig.json`, `motd.txt`, and `tshock.sqlite` automatically on first boot |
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
- [.NET 9 Runtime / SDK](https://dotnet.microsoft.com/download) (or .NET 10 SDK to build/test)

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
