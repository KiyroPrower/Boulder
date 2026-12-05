# Credits & Attribution — Back

## Original Work
- **Plugin Name:** Back
- **Original Creator(s):** Megghy, XiEn (熙恩 / 肝帝熙恩)
- **Upstream Repository:** [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/Back`)
- **Upstream Version:** `1.0.0.11`
- **License:** GPL-3.0 (per upstream `UnrealMultiple/TShockPlugin`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server / LazyAPI to pure Boulder API 2.0 Layer 1 (`BoulderPluginBase`, zero TShock/OTAPI dependencies).
- Replaced `LazyAPI` config with `System.Text.Json` via `context.LoadConfig<BackConfig>()` preserving the `CD` config key (default `20` seconds).
- Migrated `GetDataHandlers.KillMe`, `NetGreetPlayer`, and `ServerLeave` to `PlayerDeathEvent`, `PlayerJoinedEvent`, and `PlayerLeftEvent` with thread-safe `ConcurrentDictionary` tracking and full cooldown/location cleanup on disconnect.
- Updated `Teleport` to use Boulder's tile-coordinate `IBoulderPlayer.Teleport(tileX, tileY)` API and English user messages.
