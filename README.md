# Boulder — Next-Generation Terraria Server Platform

> **Boulder — Your Server. Your Rules. Your Ecosystem.**

**Boulder `v0.5.0`** is a plugin-first, engine-decoupled Terraria dedicated server built on **`.NET 10.0.15 LTS`** directly over **OTAPI** (`3.3.15` for **Terraria `1.4.6.1` / Protocol `329`** by default, or `3.3.14` for **Terraria `1.4.5.8` / Protocol `326`** via `-p:BoulderTerrariaTarget=1.4.5.8`).

Boulder independently replaces TSAPI and TShock with clean-room MIT **`CompactTileStorage`** + zero-allocation **`CompactTileWorldSerializer`**, formal `plugin.json` manifests, Kahn topological dependency resolution, collectible `AssemblyLoadContext` hot-reload, Dual-Layer APIs (High-Level + opt-in Low-Level), cross-plugin services, async SQLite WAL storage, O(1) spatial regions, packet firewall, microsecond `Avg/P50/P95/P99/Max` profiler + slow-handler watchdog, CLI diagnostics, and an embedded zero-dependency Web Admin UI.

> **Release Status (`v0.5.0`):**
> - Clean-room `CompactTileStorage` + `CompactTileWorldSerializer` verified (**SHA-256 bit-for-bit identical `.wld` output** across `11.97 MB` Large tile sections): **`347.64 MB` Small / `560.10 MB` Large RAM** (beating `TShock 6.2.1 ConstileationProvider` on both Small and Large) and **`178.2 ms` Small / `378.0 ms` Large saves** (`2.20×–2.57×` faster than TShock, `+0` GC collections on 5/5 Large saves).
> - **34/34 automated xUnit tests PASS** with `0` warnings / `0` errors on both `1.4.6.1` and `1.4.5.8` targets.
> - Promoted to official `v0.5.0` by project owner authorization; the 20-point manual graphical Steam Terraria `1.4.6.1` checklist remains tracked in [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md).

---

## Documentation & Engineering Reports

- [Release Notes (`RELEASE_NOTES_v0.5.0.md`)](RELEASE_NOTES_v0.5.0.md)
- [Changelog (`CHANGELOG.md`)](CHANGELOG.md)
- [Vanilla 1.4.6.1 Client Acceptance Checklist & Kit (`VANILLA_CLIENT_ACCEPTANCE.md`)](VANILLA_CLIENT_ACCEPTANCE.md)
- [5-Rep Interleaved Small & Large Benchmarks vs. TShock 6.2.1 (`PERFORMANCE_COMPARISON.md`)](PERFORMANCE_COMPARISON.md)
- [Tile Storage Root-Cause & Memory Math Reconciliation (`TILE_STORAGE_ANALYSIS.md`)](TILE_STORAGE_ANALYSIS.md)
- [Clean-Room Compact Tile Storage & Zero-Alloc Serializer (`TILE_STORAGE_IMPLEMENTATION.md`)](TILE_STORAGE_IMPLEMENTATION.md)
- [Terraria 1.4.6.1 / OTAPI 3.3.15 Compatibility (`TERRARIA_1.4.6.1_COMPATIBILITY.md`)](TERRARIA_1.4.6.1_COMPATIBILITY.md)
- [.NET 10.0.15 LTS Runtime Compatibility (`RUNTIME_COMPATIBILITY.md`)](RUNTIME_COMPATIBILITY.md)
- [Engine Validation & Audit (`ENGINE_VALIDATION.md`)](ENGINE_VALIDATION.md)
- [Plugin Integration, Hot-Reload & Resilience (`PLUGIN_INTEGRATION_TESTS.md`)](PLUGIN_INTEGRATION_TESTS.md)
- [Licenses & GPL-3.0 Legal Audit (`docs/architecture/LICENSES.md`)](docs/architecture/LICENSES.md)
- [Final Compatibility Matrix (`docs/architecture/COMPATIBILITY.md`)](docs/architecture/COMPATIBILITY.md)
- [Architecture Overview (`docs/ARCHITECTURE.md`)](docs/ARCHITECTURE.md) | [Plugin Guide (`docs/PLUGIN_GUIDE.md`)](docs/PLUGIN_GUIDE.md) | [CLI & Config (`docs/administration/CLI_AND_CONFIG.md`)](docs/administration/CLI_AND_CONFIG.md)

---

## Final Compatibility Matrix (Summary)

| Component | Target / Version | Status |
| :--- | :--- | :--- |
| **Runtime** | `.NET 10.0 LTS` (verified `.NET 10.0.15`, `SDK 10.0.404`) | Verified |
| **Terraria `1.4.6.1` (Default — Env B)** | `OTAPI.Upcoming 3.3.15` (Protocol `329`, auto x64 GNS->TCP fallback) | Engine/TCP verified; GUI sign-off pending |
| **Terraria `1.4.5.8` (Benchmark Parity — Env A)** | `OTAPI.Upcoming 3.3.14` (Protocol `326`, `-p:BoulderTerrariaTarget=1.4.5.8`) | Verified (`60` live runs vs TShock `6.2.1`) |
| **Detour Engine** | `MonoMod.RuntimeDetour 25.3.6` (`MonoMod.Core 1.3.6`) | Verified on `.NET 10` |
| **Tile Storage** | `CompactTileStorage` (`14 B/tile`, `0` GC refs) + `CompactTileWorldSerializer` | Verified (SHA-256 bit-exact `.wld`) |
| **Plugin SDK** | `Boulder.Sdk` API `1.0` (zero OTAPI dependency, zero breaking changes) | Verified (`34/34` tests pass) |
| **SQLite Storage** | `Microsoft.Data.Sqlite 9.0.4` + `SQLitePCLRaw.lib.e_sqlite3 2.1.14` (WAL) | Verified |

---

## Installation Instructions

### Prerequisites
- **[.NET 10 LTS SDK / Runtime](https://dotnet.microsoft.com/download)** (`10.0.15` or newer, `net10.0`).

### 1. Clone & Build from Source
```powershell
git clone https://github.com/KiyroPrower/Boulder.git
cd Boulder

# Build & test default target (Terraria 1.4.6.1 / OTAPI 3.3.15)
dotnet build Boulder.sln -c Release
dotnet test Boulder.sln -c Release --no-build
```

To build for **Terraria `1.4.5.8` (`OTAPI 3.3.14`)**:
```powershell
dotnet build Boulder.sln -c Release -p:BoulderTerrariaTarget=1.4.5.8
dotnet test Boulder.sln -c Release -p:BoulderTerrariaTarget=1.4.5.8 --no-build
```

### 2. Publish a Self-Contained Server Folder
```powershell
dotnet publish src/Boulder.Server/Boulder.Server.csproj -c Release -o ./boulder-server
```

### 3. Run Dedicated Server
```powershell
# Existing world
dotnet ./boulder-server/Boulder.Server.dll -world "C:\path\to\World.wld" -port 7777 -maxplayers 16

# Or auto-create a new Small (1), Medium (2), or Large (3) world
dotnet ./boulder-server/Boulder.Server.dll -autocreate 1 -world "C:\path\to\NewWorld.wld" -worldname "BoulderWorld" -port 7777

# Headless control-plane mode (Web Admin + Plugins + SQLite WAL without loading a .wld)
dotnet ./boulder-server/Boulder.Server.dll --headless
```

### 4. Run Isolated Vanilla `1.4.6.1` Client Acceptance Kit (Disposable World on Port `17777`)
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\run-vanilla-1461-acceptance.ps1
```
Then connect with Steam Terraria `1.4.6.1` to `127.0.0.1:17777` and follow [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md).

---

## Configuration Guide (`boulder.json`)

On first start, Boulder generates `boulder.json` with secure defaults and a cryptographically random `WebAdmin.ApiToken`. Validate any config without starting Terraria via `dotnet Boulder.Server.dll config validate` (or `doctor` for full environment diagnostics):

```json
{
  "Server": {
    "Name": "Boulder Terraria Server",
    "Port": 7777,
    "MaxPlayers": 16,
    "Password": "",
    "WorldPath": "",
    "PluginsDirectory": "plugins",
    "DatabasePath": "data/boulder.db",
    "CommandPrefix": "/",
    "Motd": "Welcome to %map% running on Boulder!",
    "SlowHandlerWarningMs": 10.0
  },
  "Engine": {
    "TileStorage": {
      "Provider": "compact",
      "ValidateOnStartup": true
    }
  },
  "Security": {
    "DefaultGuestGroup": "guest",
    "DefaultRegisteredGroup": "member",
    "RequireLoginToBuild": false,
    "MinPasswordLength": 6
  },
  "Firewall": {
    "Enabled": true,
    "MaxPacketsPerSecond": 600,
    "MaxTileEditsPerSecond": 200,
    "MaxProjectilesPerSecond": 200,
    "MaxPayloadBytes": 32768,
    "ViolationsBeforeKick": 12,
    "AutoKickFlooders": false
  },
  "Ssc": {
    "Enabled": false,
    "AutoSaveIntervalSeconds": 300,
    "MaxHistoryBackups": 15
  },
  "WebAdmin": {
    "Enabled": true,
    "BindHost": "127.0.0.1",
    "Port": 7878,
    "ApiToken": "<auto-generated-secret>"
  },
  "Compat": {
    "EnableTShockPluginBridge": false
  }
}
```

- **`Engine.TileStorage.Provider`**: `"compact"` (default, recommended — 14 B/tile, `-40.8%` to `-47.4%` RAM, `2.2×–2.6×` faster saves) or `"default"` (vanilla OTAPI `Tile[,]`).
- **`Engine.TileStorage.ValidateOnStartup`**: runs `CompactTileStorage.ValidateSelf()` at boot before loading tiles; automatically falls back to `"default"` on any check failure.
- **`WebAdmin`**: open `http://127.0.0.1:7878` and paste `ApiToken` for live TPS sparklines, WebSocket console, GC/profiler telemetry, player kick, and one-click plugin hot-reload.

---

## Plugin Installation & Development Guide

### Installing Plugins
1. Create a subfolder under `plugins/` (e.g., `plugins/MyPlugin/`).
2. Place the compiled plugin assembly (`MyPlugin.dll`) alongside its formal **`plugin.json`** manifest:
   ```json
   {
     "schemaVersion": "1.0",
     "id": "acme.welcome",
     "name": "Welcome Plugin",
     "version": "1.0.0",
     "apiVersion": "1.0",
     "entryAssembly": "MyPlugin.dll",
     "entryType": "Acme.WelcomePlugin",
     "authors": ["You"],
     "dependencies": [],
     "conflicts": []
   }
   ```
3. Restart or reload live without kicking players or locking DLLs on Windows:
   ```text
   /plugins list
   /plugins reload acme.welcome
   /plugins unload acme.welcome
   ```

### Writing a Minimal Plugin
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

---

## Why Boulder vs. TShock?

| Capability | TShock `6.2.1` / TSAPI | Boulder `v0.5.0` |
| --- | --- | --- |
| **Tile Memory & Save Engine** | GPL-3.0 `ConstileationProvider` (`567.61 MB` Large WS, `832.3 ms` Large save) | **MIT `CompactTileStorage` + `CompactTileWorldSerializer` (`560.10 MB` Large WS, `378.0 ms` Large save — `2.20×` faster, `+0` save GC, SHA-256 bit-exact)** |
| **Runtime & Terraria Target** | `.NET 9` (EOL), Terraria `1.4.5.8` | **`.NET 10.0.15 LTS`, dual-target `Terraria 1.4.6.1` (default) + `1.4.5.8`** |
| **Plugin Lifecycle & Hot-Reload** | Raw DLL load, restart required | **`plugin.json` manifests, Kahn dependency resolver, collectible ALC live hot-reload (zero Windows file locks)** |
| **Dual-Layer API & Services** | Global statics, tight OTAPI coupling | **OTAPI-free `Boulder.Sdk` (`IWorld`, `INpc`, `IProjectile`, `IServiceRegistry`, `IPluginStorage`) + explicit opt-in `ILowLevelAccess`** |
| **Storage, Security & Regions** | Sync SQLite/MySQL, O(N) regions | **Async SQLite WAL, PBKDF2-SHA512, versioned SSC, O(1) 32×32 `SpatialRegionIndex`, `PacketFirewallMiddleware`** |
| **Observability & Admin** | Legacy JSON REST | **60 TPS `Avg/P50/P95/P99/Max` + per-plugin/GC telemetry + embedded Web Dashboard + WebSocket console** |

---

## Known Limitations

1. **Graphical Steam Terraria `1.4.6.1` Client Sign-Off Checklist:** Automated CLI/TCP/xUnit checks validated engine boot, protocol `329` handshakes, saves, and plugins; full 20-point human visual/gameplay sign-off is tracked in [VANILLA_CLIENT_ACCEPTANCE.md](VANILLA_CLIENT_ACCEPTANCE.md).
2. **Legacy `TShockCompatBridge` Target Boundary:** Hosting legacy `TShock 6.2.1` / `TSAPI 6.2.1` plugins (`EnableTShockPluginBridge: true`) requires Environment A (`-p:BoulderTerrariaTarget=1.4.5.8`), because `TSAPI 6.2.1` throws `MissingFieldException: Terraria.RemoteClient.IsActive` on `OTAPI 3.3.15` (`Terraria 1.4.6.1`), where `IsActive` changed from a field to a property. Pure Boulder plugins work natively on both `1.4.6.1` and `1.4.5.8`.
2. **Vanilla Client Protocol Boundaries:** Server-side plugins cannot add custom client sprites, custom item/tile IDs, or custom GUI windows to unmodified vanilla Terraria clients.
3. **x64 Native `GNS_Wrapper` (Steam UDP GNS):** `OTAPI.Upcoming 3.3.15` does not ship a 64-bit `GNS_Wrapper.dll` (Steam distributes 32-bit `x86` only), so x64 servers automatically run standard Terraria TCP transport (`Netplay.UseGNS = false`).
4. **Active 10–50 Player Gameplay & Multi-Hour Soak Benchmarks:** Current benchmarks cover real TCP handshakes (`1/8/16`), world generation/loading/saving, RAM, GC, and idle loops; sustained multi-player combat/building `Main.DoUpdate()` 60 TPS load testing and multi-hour soak runs are planned post-`v0.5.0`.
5. **Cold Startup Time:** Boulder boots ~`0.7–1.1s` slower than `TShock_constileation` due to SQLite WAL init, embedded WebAdmin startup, `ValidateSelf()`, and post-load `Liquid.QuickWater` tile-handle traversal.

---

## REST & WebSocket API (`/api/v1/*`)

Authenticate with `Authorization: Bearer <WebAdmin.ApiToken>` (or `?token=<token>` for WebSockets):
- `GET  /api/v1/health` — Public server liveness check
- `GET  /api/v1/metrics` — Live TPS percentiles, memory, packet counters, per-plugin profiler timings, and `gc` (`gen0`/`gen1`/`gen2`/`totalAllocatedBytes`)
- `GET  /api/v1/players` | `POST /api/v1/players/{id}/kick`
- `GET  /api/v1/plugins` | `POST /api/v1/plugins/{id}/reload` | `POST /api/v1/plugins/{id}/unload`
- `GET  /api/v1/regions` | `GET /api/v1/bans`
- `POST /api/v1/command` — Execute console command `{ "command": "/save" }`
- `WS   /ws/console?token=...` — Bi-directional live JSON log stream + command execution
