# Credits & Licensing — Boulder.Plugin.RandomFishingLoot

## Original Work
- **Original Author**: Yuchun (愚蠢)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/RandomFishingLoot`)
- **Upstream Version**: `2.5.0.1`
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)
- **English Localization**: Based on the English localization from `TShockPlugin-EN` (`src/RandomFishingLoot`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / `TerrariaApi.Server` / `ModFramework.HookEvents` to **Boulder API 2.0** (`BoulderPluginBase`, Layer 2 `IBoulderEngineAccess`, and Layer 3 `IHookManager`).
- Replaced `ModFramework.HookEvents.Terraria.Projectile.{FishingCheck_RollItemDrop, FishingCheck_RollEnemySpawns, AI_061_FishingBobber_GiveItemToPlayer}` with managed `IHookManager.AddOnHook` detours (tracked in `/bapi hooks` and automatically disposed on plugin unload and hot-reload).
- Replaced `GetDataHandlers.NewProjectile` binary `ai[1]` packet patching with Boulder's `PacketReceivedEvent` (`ModifiedPayload`) and `SpanPacketReader`, updated for the Terraria 1.4.6.1 (`OTAPI 3.3.15`) Packet 27 `ProjectileKey` wire layout.
- Replaced `GetDataHandlers.ProjectileKill` and `ServerApi.Hooks.ServerLeave` with `ProjectileKillEvent`, `PacketId.ProjectileDestroy` cleanup, and `PlayerLeftEvent`.
- Preserved the complete `RandomFishingLoot.json` schema (`Version`, `Notes`, `Enabled`, `Mode`, `AnnounceToPlayer`, `AllowQuestFish`, `AllowCrates`, `BlockedItemIds`, `RandomNpc`, `AlwaysAvailable`, `Stages`), all 10 progression stages, named `ItemID`/`NPCID`/`ProjectileID` resolution, vanilla crate & quest fish preservation, and `/fishrand [reload|r|sample|preview [n]|stages|stage <id>]` command suite using pure `System.Text.Json`.
