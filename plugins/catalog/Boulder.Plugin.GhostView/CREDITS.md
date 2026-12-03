# Credits & Licensing — Boulder.Plugin.GhostView

## Original Work
- **Original Author**: Eustia
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/GhostView`)
- **Upstream Version**: `1.0.0.1`
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / `TerrariaApi.Server` to **Boulder API 2.0** (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`).
- Replaced `TShock.ServerSideCharacterConfig.Settings.Enabled` with `Main.ServerSideCharacter`, logging a clear warning and idling cleanly whenever Server-Side Characters are disabled.
- Replaced `TShock.Config.Settings.RespawnSeconds` / `RespawnBossSeconds` with a dedicated `config.json` (`GhostViewConfig`) managed via `IPluginContext.LoadConfig<GhostViewConfig>()` / `SaveConfig(...)`, plus `/ghostview reload` (`ghostview.admin`).
- Replaced `Main.DelayedProcesses` coroutines with Boulder's auto-cleaned main-thread `RunEvery` scheduler and unified countdown tracking so remaining times stay consistent across death, disconnect, reconnect, and hot-reload.
- Replaced `GetDataHandlers.{KillMe, PlayerSpawn}` and `ServerApi.Hooks.{NetGreetPlayer, ServerLeave}` with `PlayerDeathEvent`, `PlayerSpawnEvent`, `PlayerJoinedEvent`, and `PlayerLeftEvent`, syncing player state via `IBoulderEngineAccess.SendNetMessage` (`PlayerUpdate`, `PlayerHp`, `PlayerBuff`).
