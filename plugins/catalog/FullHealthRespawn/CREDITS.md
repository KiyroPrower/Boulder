# Credits & Attribution — FullHealthRespawn

## Original Work
- **Plugin Name:** FullHealthRespawn
- **Original Creator(s):** NotNow (不是现在)
- **Upstream Repository:** [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/FullHealthRespawn`)
- **Upstream Version:** `1.2.1`
- **License:** GPL-3.0 (per upstream `UnrealMultiple/TShockPlugin`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server to Boulder API 2.0 (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`).
- Subscribed to `PlayerJoinedEvent`, `PlayerRespawnEvent`, and `PlayerSpawnEvent` instead of TShock hooks and per-tick `GameUpdate` queue polling.
- Restores `Main.player[idx].statLife` to `statLifeMax2` on the main game thread and synchronizes both `PacketId.PlayerHealOther` and `PacketId.PlayerHp` (working cleanly in both SSC and non-SSC modes), with `IBoulderPlayer.Heal` fallback in headless environments.
- Added delayed settle ticks via `context.RunAfter` so vanilla respawn health resets cannot overwrite the restored life total.
- Translated all documentation and logs to English.
