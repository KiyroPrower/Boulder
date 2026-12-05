# Boulder

**Boulder** is a plugin-first, engine-decoupled Terraria dedicated server built on **`.NET 10 LTS`** directly over **OTAPI `3.3.15`** for **Terraria `1.4.6.1` (Protocol `329`)**.

It replaces TSAPI and TShock with clean-room MIT `CompactTileStorage` + zero-allocation `CompactTileWorldSerializer`, formal `plugin.json` manifests, collectible `AssemblyLoadContext` hot-reload, Dual-Layer APIs (High-Level `Boulder.Sdk` + opt-in Engine/Hooking), async SQLite WAL storage, O(1) spatial regions, packet firewall, built-in Essentials/Help/QoL suites, and an embedded Web Admin UI.

---

## Downloads

- **Server Releases:** [GitHub Releases](https://github.com/KiyroPrower/Boulder/releases) (`Boulder-v*-Terraria-1.4.6.1-net10.zip`, includes `lib/`, `WelcomePlugin`, and `Boulder.Server.exe`)
- **Downloadable Plugin Catalog:** [Plugin Catalog (`plugins/CATALOG.md`)](plugins/CATALOG.md) · [Checksums (`plugins/downloads/SHA256SUMS.txt`)](plugins/downloads/SHA256SUMS.txt)

---

## Installation

### Prerequisites
- **[.NET 10 LTS SDK / Runtime](https://dotnet.microsoft.com/download)** (`net10.0`)

### Option A — From a Release Archive
1. Download the latest archive from [GitHub Releases](https://github.com/KiyroPrower/Boulder/releases) and extract it.
2. Directory layout:
   - `Boulder.Server.exe` / `Boulder.Server.dll` — server entrypoint
   - `lib/` — managed engine & runtime dependencies
   - `plugins/` — hot-reloadable plugins (`<PluginName>/<PluginName>.dll` + `plugin.json`)
   - `configs/` — per-plugin configuration files (`configs/<pluginId>/`)
   - `data/` — SQLite WAL database (`boulder.db`)
3. Start the server or run diagnostics:
   ```powershell
   .\Boulder.Server.exe doctor
   .\Boulder.Server.exe -autocreate 1 -world ".\worlds\World.wld" -worldname "BoulderWorld" -port 7777
   ```

### Option B — Build from Source
```powershell
git clone https://github.com/KiyroPrower/Boulder.git
cd Boulder

dotnet build Boulder.sln -c Release
dotnet test Boulder.sln -c Release --no-build
dotnet publish src/Boulder.Server/Boulder.Server.csproj -c Release -o ./boulder-server
```

---

## Configuration (`boulder.json`)

On first start, Boulder generates `boulder.json` (and automatically adds new top-level sections to existing configs on upgrade). Validate any config offline with `Boulder.Server.exe config validate` or `Boulder.Server.exe doctor`.

| Section | Purpose |
| :--- | :--- |
| `Server` | Name, port, max players, world path, plugins/db directories, MOTD, command prefix |
| `Engine.TileStorage` | `"compact"` (`14 B/tile`, recommended) or `"default"` (vanilla `Tile[,]`), plus startup validation |
| `Security` | Default guest/member RBAC groups, build-login requirement, min password length |
| `Firewall` | Packet/tile/projectile rate limits, max payload bytes, auto-kick flooders |
| `Gameplay` | Global `DisableEvilBiomeSpread`, `DisableMeteorDrops`, `SpawnRateMultiplier`, `MaxSpawnsMultiplier` |
| `Ssc` | Server-Side Characters toggle, autosave interval, and backup history |
| `WebAdmin` | Embedded dashboard (`http://127.0.0.1:7878`), bind host, port, auto-generated `ApiToken` |
| `Help` | Paginated `/help` settings (`CommandsPerPage`, `CharsPerLine`, short command hints) |
| `Essentials` | Built-in Essentials settings (`Disabled Commands in Pvp`, `MuteCheckIP`, `Back Position History`) |
| `QoL` | Built-in 27-module QoL suite organized into `Combat`, `LootAndBuffs`, `World`, `NpcsAndSpawns`, `Tools` |

For full CLI flags, commands, and Web Admin REST/WebSocket endpoints, see [CLI & Config (`docs/administration/CLI_AND_CONFIG.md`)](docs/administration/CLI_AND_CONFIG.md).

---

## Wiki & References

- [Architecture Overview (`docs/ARCHITECTURE.md`)](docs/ARCHITECTURE.md)
- [Plugin Development Guide (`docs/PLUGIN_GUIDE.md`)](docs/PLUGIN_GUIDE.md)
- [Boulder API 2.0 Guide (`docs/api2/API_2_0_GUIDE.md`)](docs/api2/API_2_0_GUIDE.md) & [Quickstart (`docs/api2/API2_QUICKSTART.md`)](docs/api2/API2_QUICKSTART.md)
- [CLI & Configuration (`docs/administration/CLI_AND_CONFIG.md`)](docs/administration/CLI_AND_CONFIG.md)
- [Compatibility Matrix (`docs/architecture/COMPATIBILITY.md`)](docs/architecture/COMPATIBILITY.md)
- [Licenses & Attribution (`docs/architecture/LICENSES.md`)](docs/architecture/LICENSES.md)
- [Changelog (`CHANGELOG.md`)](CHANGELOG.md)

---

## Ported & Official Plugins

Standard `Help`, `Essentials`, and `QoL` (`SmartQoL`) suites are built directly into Boulder core. Optional & ported plugins live in the [Plugin Catalog (`plugins/CATALOG.md`)](plugins/CATALOG.md):

- **First-Party (`Boulder Team`):** `WelcomePlugin` *(bundled)*, `HappinessRemoval` *(optional)*, `Catbox` *(optional gameplay expansion)*
- **Bosses & Difficulty:** `Challenger`, `EnemyPrefixes`, `InterlopersMadness`
- **Gameplay & Combat:** `BottleRefund`, `CriticalHit`, `FullHealthRespawn`, `PermaBuff`, `PlayerSpeed`, `RandomFishingLoot`, `ReFishTask`
- **Quality of Life:** `AutoTeam`, `GhostView`, `HerbBloom`, `RecipesBrowser`, `VeinMiner`
- **World & Building:** `AdditionalPylons`, `BanNpc`, `BridgeBuilder`, `DailyMerchant`, `Sandstorm`, `TownNPCHomes`
- **Teleportation & Homes:** `Back`, `BedSet`, `DwTP`, `MapTp`
- **Admin, Social & Utilities:** `ItemDecoration`, `ListPlugins`, `ShowArmors`

---

## Creating Plugins in Boulder

1. Create a `.NET 10` class library referencing `Boulder.Sdk` (and optionally `Boulder.Protocol`) with `<Private>false</Private>` and `<ExcludeAssets>runtime</ExcludeAssets>` so host assemblies are not copied beside your plugin.
2. Add a `plugin.json` manifest next to your `.dll` inside `plugins/<YourPlugin>/`:
   ```json
   {
     "id": "acme.welcome",
     "name": "Welcome Plugin",
     "version": "1.0.0",
     "description": "Greets joining players and adds /ping.",
     "author": "You",
     "entryAssembly": "MyPlugin.dll",
     "apiVersion": "2.0",
     "dependencies": []
   }
   ```
3. Implement `BoulderPluginBase`:
   ```csharp
   using Boulder.Sdk;
   using Boulder.Sdk.Commands;
   using Boulder.Sdk.Events;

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
4. Reload live without restarting the server via `/plugins reload acme.welcome` (configs are stored automatically in `configs/acme.welcome/`).

See [Plugin Guide (`docs/PLUGIN_GUIDE.md`)](docs/PLUGIN_GUIDE.md) and [API 2.0 Guide (`docs/api2/API_2_0_GUIDE.md`)](docs/api2/API_2_0_GUIDE.md) for events, storage, regions, and Layer 2/3 engine hooks.
