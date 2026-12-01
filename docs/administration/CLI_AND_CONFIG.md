# Boulder Administration CLI & Configuration

## CLI Commands

Run directly with `Boulder.exe` (or `dotnet Boulder.Server.dll`):

```powershell
Boulder.exe start -world "C:\path\to\World.wld"   # Start Terraria 1.4.5 dedicated server
Boulder.exe --headless                             # Run control plane + Web Admin without a world
Boulder.exe doctor                                 # Automated runtime, DB, config & plugin diagnostics
Boulder.exe config validate                        # Validate boulder.json syntax and clamped ranges
Boulder.exe plugins list                           # Inspect manifests, dependency graph & validation errors
Boulder.exe migrate --dry-run [tshockDir]          # Read-only TShock migration report (zero writes)
Boulder.exe version                                # Print Boulder, API, and .NET versions
```

## In-Game / Console / Web UI Commands

| Command | Description |
| --- | --- |
| `/boulder` | Shows version, world, TPS, memory, packet firewall stats, and native/bridged plugin counts. |
| `/boulder reload` | Hot-reloads `boulder.json` (firewall + gameplay tweaks) at runtime. |
| `/tps` | Real-time 60 TPS health with avg / P95 / max tick latency. |
| `/profiler [reset]` | Per-plugin and per-subsystem microsecond latency breakdown. |
| `/bplugins list\|diag\|info <id>\|legacy` | Inspect loaded plugins, lifecycle state, dependencies, and any isolated failures. |
| `/bplugins reload <id>` | Zero-restart collectible ALC hot-reload. |
| `/bplugins unload <id>` | Clean unload with automatic resource and service cleanup. |
| `/bregion <list\|define\|delete\|allow\|flag>` | O(1) spatial chunk-indexed region management. |
| `/ssc <versions\|rollback>` | Transactional Server-Side Character history & rollback. |
| `/happiness [status\|mode\|discount\|reload]` | Controls vanilla NPC Happiness removal plugin. |
| `/welcome` | Official WelcomePlugin greeting & persistent join counter. |

## Configuration (`boulder.json`)

- `Server`: `Name`, `Port`, `MaxPlayers`, `Password`, `WorldPath`, `PluginsDirectory`, `DatabasePath`, `CommandPrefix`, `Motd`.
- `Security`: `DefaultGuestGroup`, `DefaultRegisteredGroup`, `RequireLoginToBuild`, `MinPasswordLength`.
- `Firewall`: `Enabled`, `MaxPacketsPerSecond`, `MaxTileEditsPerSecond`, `MaxProjectilesPerSecond`, `MaxPayloadBytes`, `ViolationsBeforeKick`, `AutoKickFlooders`.
- `Gameplay`: `DisableEvilBiomeSpread`, `DisableMeteorDrops`, `SpawnRateMultiplier`, `MaxSpawnsMultiplier`.
- `Ssc`: `Enabled`, `AutoSaveIntervalSeconds`, `MaxHistoryBackups`.
- `WebAdmin`: `Enabled`, `BindHost`, `Port`, `ApiToken` (auto-generated cryptographically random Bearer token).
- `Compat`: `EnableTShockPluginBridge`, `LegacyPluginsDirectory`, `TsapiAssemblyPath`, `MigratedFromTShock`.
