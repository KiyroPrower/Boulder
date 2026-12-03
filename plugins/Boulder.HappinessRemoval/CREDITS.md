# Credits & Attribution — Boulder.HappinessRemoval

## Original Work
- **Plugin Name:** HappinessRemoval (`Boulder.HappinessRemoval`)
- **Original Creator(s):** Boulder Team
- **Upstream Repository:** [KiyroPrower/Boulder](https://github.com/KiyroPrower/Boulder) (`plugins/Boulder.HappinessRemoval`)
- **Version:** `1.0.0`
- **License:** First-party Boulder plugin (see `docs/architecture/LICENSES.md` for Boulder distribution and GPL-3.0 compatibility terms)

## Boulder API 2.0 Implementation & Release Status
- **Catalog Release Status:** First-party **OPTIONAL** plugin — explicitly **excluded and removed from default Boulder server releases**; offered optionally in the downloadable Plugin Catalog (`plugins/CATALOG.md`).
- Pure Boulder API 2.0 Layer 1 + Protocol implementation (`BoulderPluginBase`, `Boulder.Sdk`, `Boulder.Protocol`, zero OTAPI or TShock dependencies).
- Removes NPC Happiness penalties on vanilla Terraria `1.4.6.1` clients using dialogue-scoped per-player `PacketId.WorldInfo` overrides (`remixWorld` + `tenthAnniversaryWorld` sent on NPC talk via `IPacketMiddleware` and restored immediately on close, disconnect, or plugin disable) plus optional `BuffID.Lovestruck` (`119`) discount refreshes (`0.90x` prices).
- Registers `/happiness` (aliases `/happy`, `/hapiness`) with `status`, `mode <dialogue|lovestruck|off>`, `discount <on|off>`, and `reload` subcommands (manifest permission `boulder.happiness.manage`).
