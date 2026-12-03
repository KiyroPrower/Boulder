# Credits & Attribution — Boulder.Plugin.SmartQoL

## Original Work
- **Original Author**: SmartQoL / Casa (local custom plugin originally authored for TShock 6.2.1 / Terraria 1.4.5.x)
- **Original Version**: `2.2.0` (27 modular server-side QoL modules and 22 `/qol` subcommands)
- **Design Inspirations Cited by Original Author**:
  - **LuiAFK** — 30-stack Infinite Potion Buffs, Portable Arena Buffs, Portable Nurse Heal
  - **Fargo's Mutant Mod** — 30-stack Infinite Potion Buffs, Boss Summon Refund, Event Cancel, Portable Arena Buffs, Spawn Rate Control (Peace / Battle / Zerg), Portable Nurse Heal, Instant Hellevator Builder (Instavator)
  - **QoLCompendium** — World Tweaks (Fallen Star multiplier, meteor drop control, seasonal overrides)
  - **Quality of Terraria** — Fast & Nighttime Town NPC Arrival
  - **Reduced Grinding** — Bonus Mob Loot Roll (bad luck protection)
  - **Boss Checklist** — Boss Progression Checklist & Town NPC Census
  - **Begone, Evil!** — Corruption / Crimson / Hallow Biome Spread Control
  - **Where's My Items** — World Chest Finder with minimap/map pings

## Boulder API 2.0 Port Modifications
- Ported from TShock 6.2.1 (`TShockAPI`, `TerrariaApi.Server`, `Newtonsoft.Json`) to **Boulder API 2.0** (`BoulderPluginBase`, Layer 2 `IBoulderEngineAccess`, Layer 3 `IHookManager`, and `System.Text.Json`) with zero legacy TShock, TSAPI, LazyAPI, or Newtonsoft.Json dependencies.
- Replaced raw `On.Terraria.*` and TSAPI world hooks with managed `IHookManager.AddOnHook` detours (tracked in `/bapi hooks` and automatically disposed on plugin unload/hot-reload):
  - `Terraria.NPC.checkDead` (`ImmortalTownNpcs`)
  - `Terraria.Projectile.ExplodeTiles` (`ExplosionShield`)
  - `Terraria.WorldGen.hardUpdateWorld` & `Terraria.WorldGen.SpreadGrass` (`BiomeSpreadControl`)
  - `Terraria.WorldGen.dropMeteor`, `Terraria.WorldGen.meteor`, `Terraria.Main.checkHalloween`, `Terraria.Main.checkXMas` (`WorldTweaks`)
- Migrated all event subscriptions to native Boulder SDK events (`ServerTickEvent`, `PlayerJoinedEvent`, `PlayerLeftEvent`, `NpcHurtEvent`, `NpcDeathEvent`, `NpcSpawnEvent`, `ProjectileSpawnEvent`, `PlayerItemDropEvent`, `PlayerBuffApplyEvent`, `PlayerBuffRemoveEvent`, `PlayerDeathEvent`, `PlayerRespawnEvent`, `WorldTileBreakEvent`).
- Replaced `Main.tile` direct grid access and `TSPlayer.HasBuildPermission` with `IBoulderEngineAccess.Tiles`, `IWorld.SyncSectionToAll` / `IBoulderEngineAccess.SendTileSquare`, and `context.Regions.CanBuild(player, tileX, tileY, out _)`.
- Preserved the complete `SmartQoL.json` configuration schema and defaults via `context.LoadConfig<PluginConfig>("SmartQoL.json")` / `context.SaveConfig(...)`, all 27 QoL modules, all 22 `/qol` (`/smartqol`) subcommands, and all 5 permission nodes.
