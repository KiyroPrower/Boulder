# Credits & Attribution — Boulder.Plugin.InterlopersMadness

## Original Work
- **Plugin Name:** InterlopersMadness
- **Original Creator:** Casa (local custom plugin originally written for TShock 6.2.1)
- **Original Version:** `1.2.1`

## Boulder API 2.0 Port Modifications
- Ported from TShock / TerrariaApi.Server (`TerrariaPlugin`, `ServerApi.Hooks.*`, `GetDataHandlers.*`, `GeneralHooks.ReloadEvent`) to **Boulder API 2.0** (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`) targeting **Terraria 1.4.6.1 (OTAPI 3.3.15)**.
- Zero `TShockAPI`, `TerrariaApi.Server`, `LazyAPI`, or `Newtonsoft.Json` dependencies; configuration uses `System.Text.Json` via `IPluginContext.LoadConfig<MadnessConfig>()` preserving the full `InterlopersMadness.json` schema and defaults across all 9 features.
- Preserved all 9 gameplay & analytics features: `BiomeCurses`, `CactusThorns`, `IceTouch`, `ChlorophyteSpores`, `BossTracker`, `EnemyAuras`, `WraithDodge`, `WanderingEyeSplit`, and `WerewolfDash`.
- Migrated all runtime hooks to Boulder's owned subscriptions and services: `ServerTickEvent`, `PlayerLeftEvent`, `TileEditEvent`, `NpcHurtEvent`, `NpcLootEvent`, `NpcSpawnEvent`, `NpcKilledEvent`, `PlayerHurtEvent`, `PlayerDeathEvent`, and a zero-allocation `IPacketService.RegisterFilter` observer for inbound `PacketId.PlayerHealOther` (packet 66) to track cross-player healing during boss fights.
- Uses `IBoulderEngineAccess.Tiles` (preserving `CompactTileStorage` integrity), `IBoulderEngineAccess.VersionAdapter.SendPlayerHurt` / `SpawnProjectile` (Terraria 1.4.6.1 signatures), `IBoulderEngineAccess.SendNetMessage`, and `Item.type` (replacing removed `Item.netID`).
- Runtime boss fight JSON reports are written asynchronously to `Path.Combine(context.DataDirectory, "BossFights")` using an instance-scoped `JsonSerializerOptions` for clean collectible hot-reload.
- Preserved `/madness <reload|status>` (`interlopersmadness.reload`) and `/bossstats [live|list|<fight#>] [player]` (`interlopersmadness.bossstats`), plus wildcard-safe `interlopersmadness.immune` checks.
