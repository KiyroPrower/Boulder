# Credits & Attribution — BridgeBuilder

## Original Work
- **Plugin Name:** BridgeBuilder
- **Original Creator(s):** Soofa, GanDiXiEn (肝帝熙恩)
- **Original Upstream Repository:** [Soof4/BridgeBuilder](https://github.com/Soof4/BridgeBuilder)
- **Community Fork Repository:** [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/BridgeBuilder`)
- **Upstream Version:** `1.1.4.1`
- **License:** GPL-3.0 (per upstream `UnrealMultiple/TShockPlugin`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server / LazyAPI to Boulder API 2.0 (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`).
- Fixed upstream thread-safety bug by marshaling all tile reads, tile/wall placements, inventory decrements, and packet sends onto Terraria's main game thread via `IGameThreadDispatcher` instead of running in `Task.Run`.
- Replaced `LazyAPI` config with `System.Text.Json` via `context.LoadConfig<BridgeBuilderConfig>()`, preserving `TilesID`, `WallsID`, and `MaxTile` keys and actively enforcing configured tile/wall allowlists.
- Replaced `TShock.Regions.InArea` with `context.Regions.CanBuild(player, x, y, out _)` so region owners/members can build in their own regions while protected areas remain blocked.
- Mutates tiles safely through `IBoulderEngineAccess.PlaceTile` / `IBoulderEngineAccess.Tiles.MutateTile` (preserving `CompactTileStorage`), batches network sync once via `IWorld.SyncSectionToAll(...)`, and syncs the decremented held item via `PacketId.PlayerSlot`.
- Translated all messages and documentation to English.
