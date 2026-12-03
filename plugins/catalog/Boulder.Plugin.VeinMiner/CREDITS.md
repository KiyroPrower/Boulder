# Credits & Licensing — Boulder.Plugin.VeinMiner

## Original Work
- **Original Authors**: Megghy, YSpoof, Maxthegreat99, GanDiXiEn (肝帝熙恩), Cai
- **Original Repository**: [Maxthegreat99/TSHockVeinMiner](https://github.com/Maxthegreat99/TSHockVeinMiner)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/VeinMiner`)
- **Upstream Version**: `1.6.1.2`
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / `TerrariaApi.Server` / `Newtonsoft.Json` to **Boulder API 2.0** (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`).
- Replaced `GetDataHandlers.TileEdit`, `ServerApi.Hooks.ServerJoin`, and `GeneralHooks.ReloadEvent` with `WorldTileBreakEvent`, `PlayerJoinedEvent`, `PlayerLeftEvent`, and `/veinminer reload` (`veinminer.admin`).
- Replaced recursive O(N^2) `GetVein` with an iterative 8-direction DFS (`Stack<(int, int)>` + `HashSet<(int, int)>`, capped at 5000 tiles) enforcing `IRegionService.CanBuild` on every tile in the vein.
- Routed all tile reads and tile kills through `IBoulderEngineAccess.Tiles` and `IBoulderEngineAccess.KillTile` (preserving `CompactTileStorage` without touching `Main.tile`), followed by batched network syncing via `IWorld.SyncSectionToAll`.
- Preserved all `VeinMiner.json` configuration options (`Enable`, `PutIntoInventory`, `TargetTileIDs`, `IgnoreAboveTileIDs`, `ExchangeRules`) using `System.Text.Json` via `IPluginContext.LoadConfig<VeinMinerConfig>()`.
