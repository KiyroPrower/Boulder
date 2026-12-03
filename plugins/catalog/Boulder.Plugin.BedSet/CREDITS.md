# Credits & Attribution — BedSet

## Original Work
- **Plugin Name:** BedSet
- **Original Creator(s):** cmgy (also listed as `pang2333` in upstream README)
- **Upstream Repository:** [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/BedSet`)
- **Upstream Version:** `1.0.0.8`
- **License:** GPL-3.0 (per upstream `UnrealMultiple/TShockPlugin`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server / LazyAPI to pure Boulder API 2.0 Layer 1 (`BoulderPluginBase`, zero TShock/OTAPI dependencies).
- Replaced `LazyAPI` config file storage with Boulder's isolated async `IPluginStorage` (`context.Storage`) backed by a thread-safe in-memory cache for zero-blocking spawn handling.
- Migrated `GetDataHandlers.PlayerSpawn` and `TimingUtils.Delayed` to `PlayerSpawnEvent` + `context.RunAfter` calling `IBoulderPlayer.Teleport(tileX, tileY)` with tile coordinates and connection/alive checks.
- Added `/shome clear` convenience subcommand and full English messages.
