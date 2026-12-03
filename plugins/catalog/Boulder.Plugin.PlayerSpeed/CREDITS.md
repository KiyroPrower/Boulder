# Credits & Licensing — Boulder.Plugin.PlayerSpeed

## Original Work
- **Original Authors**: NiGuangBenPao (逆光奔跑), YuXue (羽学)
- **Original Repository**: [UnrealMultiple/TShockPlayerSpeed](https://github.com/UnrealMultiple/TShockPlayerSpeed)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/PlayerSpeed`)
- **Upstream Version**: `1.2.6.1`
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / `TerrariaApi.Server` / `LazyAPI` / `MySql.Data` to **Boulder API 2.0** (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess` + `IPluginStorage`).
- Replaced `TShock.DB` SQL table persistence with Boulder's isolated SQLite WAL storage (`IPluginStorage`: `player:<name>`) backed by an in-memory cache.
- Replaced `GetDataHandlers.PlayerUpdate`, `ServerApi.Hooks.{NpcKilled, NetGreetPlayer}` with `IPacketService.RegisterFilter` (Packet 13 `PacketId.PlayerUpdate`), `NpcKilledEvent`, `PlayerJoinedEvent`, and `PlayerLeftEvent`.
- Mutates `Main.player[idx].velocity` on the main game thread after packet processing and broadcasts `PacketId.PlayerUpdate` via `IBoulderEngineAccess.SendNetMessage`.
- Replaced `LazyAPI` config with `System.Text.Json` (`IPluginContext.LoadConfig<PlayerSpeedConfig>()`), preserving all keys and defaults from `PlayerSpeed.en-US.json`.
- Preserved `/vel` (`/playerspeed`) with all EN and short subcommands (`on|off|mess|boss|del|reset|set|s|sd|speed|gd|h|height|t|sj|time|cooldown|c|ct|count|r|range`, item `add`/`del`), added `/vel reload`, and fixed the upstream bug preventing `/vel on` when disabled and bounds-checked `/vel del`.
