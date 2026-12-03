# Credits & Licensing — Boulder.Plugin.PermaBuff

## Original Work
- **Original Author**: ShaoSiMing (少司命)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/PermaBuff`)
- **Upstream Version**: `1.0.8.1`
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / `TerrariaApi.Server` / `MySql.Data` / `Newtonsoft.Json` to **Boulder API 2.0** (`BoulderPluginBase` + `IPluginStorage`).
- Replaced `TShock.DB` SQL table management with Boulder's isolated SQLite WAL key-value store (`IPluginStorage`: `player:<name>` storing `List<int>`), backed by a thread-safe in-memory cache loaded on enable.
- Replaced `ServerApi.Hooks.GameUpdate` tick counter with `IPluginContext.RunEvery(TimeSpan.FromSeconds(RefreshIntervalSeconds), ...)` calling `IBoulderPlayer.AddBuff(buffId, 18000)`.
- Replaced `ServerApi.Hooks.{NetGreetPlayer, ServerLeave}` with `PlayerJoinedEvent` and `PlayerLeftEvent` (pre-populating online players on hot-reload).
- Preserved all commands (`/permabuff` / `/pbuff`, `/gpermabuff` / `/gpbuff`, `/clearbuffs` / `/cbuff [all]`), added `/permabuff reload` (`permabuff.admin`), and preserved `PermaBuff.json` options (`RestrictedBuffs`, `RefreshIntervalSeconds`) using `System.Text.Json`.
