# Credits & Licensing — Boulder.Plugin.AdditionalPylons

## Original Work
- **Original Authors**: Stealownz, GanDiXiEn (肝帝熙恩)
- **Original Repository**: [Adventure-Terraria-Server-Project/AdditionalPylons-Plugin](https://github.com/Adventure-Terraria-Server-Project/AdditionalPylons-Plugin)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/AdditionalPylons`)
- **Upstream Version**: `1.2.1`
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / `TerrariaApi.Server` / `LazyAPI` to **Boulder API 2.0** (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess` + Layer 3 `IHookManager`).
- Replaced raw `On.Terraria.GameContent.TeleportPylonsSystem.*` hooks with managed `IHookManager.AddOnHook` detours (automatically disposed on plugin unload and hot-reload) covering `DoesPylonHaveEnoughNPCsAroundIt`, `DoesPylonAcceptTeleportation`, and `HandleTeleportRequest` for Terraria 1.4.6.1.
- Replaced `GetDataHandlers.{PlaceTileEntity, SendTileRect, PlayerUpdate}` and `ServerApi.Hooks.ServerLeave` with `IPacketService.RegisterFilter` (Packets 20, 87, and 13), `PlayerMoveEvent`, and `PlayerLeftEvent`.
- Renamed the bypass permission to `additionalpylons.bypass` and added `/additionalpylons reload` (`additionalpylons.admin`).
- Replaced `LazyAPI` config with `System.Text.Json` via `IPluginContext.LoadConfig<AdditionalPylonsConfig>()` / `SaveConfig(...)`, preserving all 13 configuration keys and defaults (including Underworld and Shimmer pylons).
