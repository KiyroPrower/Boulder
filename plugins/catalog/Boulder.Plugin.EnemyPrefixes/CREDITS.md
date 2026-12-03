# Credits & Attribution — Boulder.Plugin.EnemyPrefixes

## Original Work
- **Plugin Name:** EnemyPrefixes
- **Original Creator:** Casa (local custom plugin originally written for TShock 6.2.1)
- **Original Version:** `1.0.1`

## Boulder API 2.0 Port Modifications
- Ported from TShock / TerrariaApi.Server (`TerrariaPlugin`, `ServerApi.Hooks.*`, `GetDataHandlers.PlayerDamage`, `GeneralHooks.ReloadEvent`) to **Boulder API 2.0** (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`) targeting **Terraria 1.4.6.1 (OTAPI 3.3.15)**.
- Zero `TShockAPI`, `TerrariaApi.Server`, or `Newtonsoft.Json` dependencies; configuration uses `System.Text.Json` via `IPluginContext.LoadConfig<PrefixConfig>()` preserving the full `EnemyPrefixes.json` schema, all 10 default excluded NPCs, and all 18 default prefixes.
- Migrated lifecycle events to Boulder's owned subscriptions: `NpcSpawnEvent`, `NpcKilledEvent`, `ServerTickEvent`, `PlayerHurtEvent`, `PlayerLeftEvent`, and `IPacketService.RegisterFilter` (zero-allocation extraction of `PlayerDeathReason._sourceNPCIndex` from inbound `PacketId.PlayerHurtV2` to pair with `PlayerHurtEvent`).
- Syncs prefixed NPC names (`npc.GivenName`) via `IBoulderEngineAccess.SendNetMessage((int)PacketId.UpdateNpcName, ...)` (packet 56), applies on-hit debuffs via `IBoulderPlayer.AddBuff(...)`, scales movement with `Collision.TileCollision`, and evaluates nearby player biomes via `IBoulderEngineAccess.Players` (`Player.Zone*`).
- Preserved `/enemyprefixes reload | list | stats` with `enemyprefixes.reload` and `enemyprefixes.admin` permission checks, instance-scoped state for clean collectible hot-reload, and thread-safe stats snapshots.
