# Credits & Attribution — Boulder.Plugin.Challenger

## Original Work
- **Plugin Name:** Challenger (挑战者模式)
- **Original Authors:** zZhi (z枳), XingYeShenHua (星夜神花), YuXue (羽学)
- **Upstream Repositories:**
  - Original repository: `https://github.com/skywhale-zhi/Challenger`
  - Upstream TShock plugin distribution: `https://github.com/UnrealMultiple/TShockPlugin`
- **License:** `GPL-3.0`

## Boulder API 2.0 Fork & Port Modifications
- **Full English Translation:** Translated all commands, broadcasts, combat text callouts, item/equipment tips, and all 160 configuration keys into English.
- **Local Hardmode Expansion:** Preserved and ported the complete local Hardmode expansion (`CNpcs/Hardmode/`), including all 10 Hardmode Boss AI suites (`QueenSlime`, `TheTwins` (`Retinazer` & `Spazmatism`), `TheDestroyer`, `SkeletronPrime`, `Plantera`, `Golem` (+ `GolemHead`), `DukeFishron`, `EmpressOfLight`, `LunaticCultist`, and `MoonLord`), plus `HardmodeGearHandler` (Solar Flare, Vortex, Nebula, Stardust armor passives & `/cf` active skills, Spore Sac, Shiny Stone, Soaring Insignia, Ankh Shield), `HardmodeWorldHandler` (Blood Moon / Solar Eclipse debuff escalation, Hardmode boss victory bounties, world progression tiering, boss damage scaling), and the `/cboss` and `/cstatus` commands.
- **Complete Boulder API 2.0 Port (Terraria 1.4.6.1 / .NET 10):**
  - Ported from TShock / TerrariaApi.Server / `Newtonsoft.Json` to **Boulder API 2.0** (`BoulderPluginBase`, Layer 2 `IBoulderEngineAccess`, `IEventBus`, `IPacketService`, and `System.Text.Json` via `IPluginContext.LoadConfig<T>()` / `SaveConfig<T>()`).
  - Zero `TShockAPI`, `TerrariaApi.Server`, `LazyAPI`, or `Newtonsoft.Json` dependencies; requires no MonoMod detours (`IHookManager` not needed).
  - Migrated all lifecycle hooks to Boulder-owned subscriptions (`ServerTickEvent`, `NpcAiUpdateEvent`, `NpcHurtEvent`, `NpcKilledEvent`, `ProjectileSpawnEvent`, `ProjectileUpdateEvent`, `ProjectileKillEvent`, `PlayerHurtEvent`, `PlayerInventoryUpdateEvent`, `TileEditEvent`, `PlayerJoinedEvent`, `PlayerLeftEvent`) plus a zero-allocation `IPacketService.RegisterFilter` parser for inbound `PacketId.PlayerHurtV2` to extract `_sourceNPCIndex` and `_sourceProjectileType`.
  - Replaced off-thread `Task.Run` tile mutation in Mining Set Vein Miner with main-thread-only execution using `IBoulderEngineAccess.Tiles` and `WorldGen.KillTile`, fixed an array indexing bug in `EaterofWorldsBody.OnKilled` (`Main.projectile` vs `Main.npc`), wired `BeetleHeal` to read live configuration, and scoped all runtime state per plugin instance for leak-free collectible hot-reload.
  - Added `/creload` and `/challenger reload` (`challenger.admin`) for live configuration reload.
- **Optional Companion Pairing:** Designed to pair cleanly alongside **`Boulder.Challenger.WerewolfDash`** (`boulder.challenger.werewolfdash`), which extends Werewolf (`NPCID.Werewolf`) combat with telegraphed lunges and counter-stagger windows on Boulder API 2.0.
