# Credits & Licensing — Boulder.Plugin.HerbBloom

## Original Work
- **Original Author**: NotNow (不是现在)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/HerbBloom`)
- **Upstream Version**: `1.0.0`
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server (`ServerApi.Hooks.GameUpdate`, `Main.OnTickForThirdPartySoftwareOnly`, background scanner `Thread`, `Newtonsoft.Json`) to **Boulder API 2.0** (`BoulderPluginBase`, `ServerTickEvent`, and Layer 2 `IBoulderEngineAccess`).
- Replaced the background scanner thread with budgeted, incremental main-thread scanning on `ServerTickEvent` to guarantee thread-safe access to `CompactTileStorage` (`IBoulderEngineAccess.Tiles.GetTile`) without ever replacing `Main.tile` and with zero leaked threads on hot-reload.
- Preserved player-proximity scanning, rolling full-world column sweeps, Shiverthorn-style `MatureHerbs` -> `BloomingHerbs` conversion, un-bloom prevention, optional immature herb acceleration, and rate-limited 1x1 `IBoulderEngineAccess.SendTileSquare` broadcasts.
- Replaced `Newtonsoft.Json` config handling with `System.Text.Json` via `IPluginContext.LoadConfig<HerbBloomConfig>()`, preserving all `HerbBloom.json` keys, defaults, and clamping rules.
- Added `/herbbloom reload` (`herbbloom.admin`) command and English command/log messages.
