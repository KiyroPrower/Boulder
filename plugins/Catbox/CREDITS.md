# Credits & Attribution — Catbox

## Original Work
- **Plugin Name:** Catbox (`Catbox`)
- **Original Creator(s):** Boulder Team
- **Upstream Repository:** [KiyroPrower/Boulder](https://github.com/KiyroPrower/Boulder) (`plugins/Catbox`)
- **Version:** `1.0.0`
- **License:** First-party Boulder plugin (see `docs/architecture/LICENSES.md` for Boulder distribution and GPL-3.0 compatibility terms)

## Boulder API 2.0 Implementation & Release Status
- **Catalog Release Status:** First-party **OPTIONAL** gameplay expansion co-authored by **Boulder Team** — **not** bundled in default Boulder server releases; available in the downloadable Plugin Catalog (`plugins/CATALOG.md`).
- Built natively on Boulder API 2.0 Layer 2 (`BoulderPluginBase`, `INpcAiProvider`, `ICombatRuleProvider`, `IBoulderEngineAccess`) and exposes `IWerewolfDashService`.
- Emits vanilla-client-compatible dash shadow afterimage trails via `IPacketService.BroadcastRawPacket` (`PacketId.LoadNetModule` / `NetParticlesModule`: `BlackLightningSmall`, `ShadowbeamHostile`, crimson-tinted `StormlightningWindup` in Lunar Frenzy), `PacketId.PoofOfSmoke` launch puffs, and zero-damage `ProjectileID.BlowupSmoke` (`594`) trail puffs spawned through `IEngineVersionAdapter.SpawnProjectile`.
- Adds a telegraphed windup/lunge/dash/recovery state machine to Werewolves (`NPCID.Werewolf = 104`) with counter-stagger windows during windup (`1.25x` counter damage, stagger at `>= 60` damage), mid-dash poise (`0.85x` damage taken), Lunar Frenzy scaling (Full Moon, Blood Moon, or `< 50%` HP), and `BuffID.Bleeding` / `BuffID.Rabies` dash contact debuffs.
- Registers `/catbox` (aliases `/wdash`, `/werewolfdash`) with `status`, `toggle`, `reload`, and `spawn` subcommands (`boulder.challenger.admin` required for administrative subcommands).
