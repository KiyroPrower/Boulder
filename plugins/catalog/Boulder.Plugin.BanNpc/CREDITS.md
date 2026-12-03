# Credits & Attribution — BanNpc

## Original Work
- **Plugin Name:** BanNpc
- **Original Creator(s):** Patrikk, GK
- **Upstream Repository:** [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/BanNpc`)
- **Upstream Version:** `1.0.0.8`
- **License:** GPL-3.0 (per upstream `UnrealMultiple/TShockPlugin`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server / LazyAPI to Boulder API 2.0 (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`).
- Replaced `LazyAPI` config with `System.Text.Json` via `context.LoadConfig<BanNpcConfig>()` / `context.SaveConfig(...)`, preserving the `BanNpcs` property name.
- Blocked banned NPCs pre-instantiation via `NpcSpawnAttemptEvent`, with post-spawn despawn fallback on `NpcSpawnEvent` and transform/active protection via `NpcAiUpdateEvent` (checking both `type` and `netID`).
- Replaced `TShock.Utils.GetNPCByIdOrName` with native Terraria `Lang.GetNPCNameValue` / `NPCID` lookup supporting both positive and negative netIDs, multi-word names, and headless ID fallback.
- Added `/bm clear` subcommand and full English messages.
