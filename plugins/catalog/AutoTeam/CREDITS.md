# Credits & Attribution — AutoTeam

## Original Work
- **Plugin Name:** AutoTeam (AutoTeamPlus)
- **Original Creator(s):** ShiQi (十七), GanDiXiEn (肝帝熙恩)
- **Upstream Repository:** [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/AutoTeam`)
- **Upstream Version:** `2.4.9.1`
- **License:** GPL-3.0 (per upstream `UnrealMultiple/TShockPlugin`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server / LazyAPI to pure Boulder API 2.0 Layer 1 (`BoulderPluginBase`, zero TShock/OTAPI dependencies).
- Replaced `LazyAPI` config with `System.Text.Json` via `context.LoadConfig<AutoTeamConfig>()` / `context.SaveConfig(...)`, preserving the `Enable` and fixed `GroupTeam` config keys and default group mappings.
- Migrated `NetGreetPlayer` and `GetDataHandlers.PlayerTeam` to `PlayerJoinedEvent` and `PlayerTeamChangeEvent`, blocking manual team swaps when enforced unless the player has `noautoteam`.
- Supports both English and legacy Chinese team names in configuration, re-applies teams to online players when toggled on via `/autoteam` (`/at`), and provides full English user messages.
