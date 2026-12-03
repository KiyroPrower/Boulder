# Credits & Attribution — EssentialsPlus

## Original Work
- **Plugin Name:** EssentialsPlus
- **Original Creator(s):** WhiteX, Average, Cjx, GanDiXiEn (肝帝熙恩), Cai
- **Original Upstream:** [QuiCM/EssentialsPlus](https://github.com/QuiCM/EssentialsPlus)
- **Maintained Upstream Mirror:** [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/EssentialsPlus`)
- **Upstream Version:** `1.1.0.1`
- **License:** GPL-3.0 (per upstream `QuiCM/EssentialsPlus` and `UnrealMultiple/TShockPlugin`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / `TerrariaApi.Server` / `LazyAPI` / `Newtonsoft.Json` / `Microsoft.Data.Sqlite` / `MySql.Data.MySqlClient` to native **Boulder API 2.0** (`BoulderPluginBase`, `IBoulderEngineAccess`, `IPluginStorage`, and `System.Text.Json`) with zero external database or serialization NuGet packages.
- Standardized all user-facing messages, help text, and configuration keys in English and stripped Chinese-specific command aliases.
- Replaced SQLite/MySQL tables (`Homes`, `Mutes`, `TpAllows`) with Boulder's isolated async SQLite WAL key-value store (`IPluginStorage`) backed by thread-safe in-memory caches (`homes:<worldId>:<playerKey>`, `mutes`, `tpallow:<playerKey>`).
- Migrated all hooks to Boulder API 2.0 events and timers: `PlayerCommandEvent`, `PlayerChatEvent`, `PlayerDeathEvent`, `PlayerTeleportEvent`, `TileEditEvent`, `PlayerJoinedEvent`, `PlayerLeftEvent`, `RunEvery`, and `RunAfter`.
- Updated Terraria 1.4.6.1 (`OTAPI 3.3.15`) engine integration to use `Item.type` (instead of removed `Item.netID`), `IGuardedTileAccess` (preserving `CompactTileStorage`), and `PacketId.TimeSet` / `PacketId.Teleport`.
- Fixed the upstream permission typo where `Permissions.HomeSet` pointed to `"essentials.home.delete"`: `/sethome` now uses `"essentials.home.set"` as its canonical permission while also honoring legacy `"essentials.home.delete"` grants for seamless permission migration.
- Added `/efind` as an alias for `/find` (and expanded `/find` with `-buff` and `-prefix` alongside `-command`, `-item`, `-npc`, `-tile`, and `-wall`): if `Boulder.Plugin.RecipesBrowser` is loaded alongside `EssentialsPlus`, use `/efind` to invoke EssentialsPlus lookup cleanly without conflicting with RecipesBrowser's `/find`.
- Added `/essentialsplus reload` (`/eplus reload`) under `essentials.admin` for runtime config and storage cache reload, and `/cancel` / `/timecmd cancel` for cancelling scheduled `/timecmd` tasks.
- Note on `/kickall -nosave`: the `-nosave` switch is preserved for syntax compatibility; Boulder manages Server-Side Character snapshots through its core `SscService`.
