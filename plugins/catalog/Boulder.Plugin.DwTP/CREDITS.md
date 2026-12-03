# Credits & Attribution — DwTP

## Original Work
- **Plugin Name:** DwTP
- **Original Creator(s):** YuXue (羽学)
- **Upstream Repository:** [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/DwTP`)
- **Upstream Version:** `1.0.3.1`
- **License:** GPL-3.0 (per upstream `UnrealMultiple/TShockPlugin`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server to Boulder API 2.0 (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`).
- Fixed upstream boss tracking bug where every non-boss NPC kill overwrote the recorded Treasure Bag coordinates after the first boss kill; now tracks only `NpcKilledEvent` entries with `IsBoss == true`.
- Fixed upstream nested tile-scan loops to exit immediately on the first match, verify `tile.active()` / `tile.liquid > 0`, and clamp teleport coordinates safely inside world bounds.
- Reads world tiles through `IBoulderEngineAccess.Tiles` on the main game thread, places safe Gray Brick floor tiles via `IBoulderEngineAccess.PlaceTile` + `IWorld.SyncSectionToAll(...)`, and teleports using tile-coordinate `IBoulderPlayer.Teleport(tileX, tileY)`.
- Added English aliases (`shimmer`, `temple`, `bulb`, `dungeon`, `treasure`, `treasurebag`) alongside the original short subcommands (`wg`, `sm`, `hb`, `dl`, `bag`) and full English messages.
