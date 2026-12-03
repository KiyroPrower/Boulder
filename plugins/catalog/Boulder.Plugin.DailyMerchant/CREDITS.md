# Credits & Licensing — Boulder.Plugin.DailyMerchant

## Original Work
- **Original Author**: NotNow (不是现在)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/DailyMerchant`)
- **Upstream Version**: `1.1` (`1.1.0`)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server (`ServerApi.Hooks.GameUpdate`, `GeneralHooks.ReloadEvent`, `Newtonsoft.Json`) to **Boulder API 2.0** (`BoulderPluginBase`, `ServerTickEvent`, and Layer 2 `IBoulderEngineAccess`).
- Preserved vanilla-aligned daily Travelling Merchant triggering (`WorldGen.SpawnTravelNPC()`) and daytime Skeleton Merchant anchor spawning near world spawn (including `Main.teamBasedSpawnsSeed` / `ExtraSpawnPointManager.extraSpawnPoints` support and dungeon/Lihzahrd/liquid floor exclusions).
- Moved cached anchor state from static fields to instance fields for clean collectible hot-reload, routed tile reads through `IBoulderEngineAccess.Tiles.GetTile`, and synced spawned merchants via `IBoulderEngineAccess.SendNetMessage((int)PacketId.NpcUpdate, ...)`.
- Replaced `Newtonsoft.Json` config handling with `System.Text.Json` via `IPluginContext.LoadConfig<DailyMerchantConfig>()`, preserving `EnableDailyTravellingMerchant` and `EnableDailySkeletonMerchant` keys and defaults.
- Added `/dailymerchant reload` (`dailymerchant.admin`) command and English command/log messages.
