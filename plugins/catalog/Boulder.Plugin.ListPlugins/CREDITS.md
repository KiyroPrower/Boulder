# Credits & Licensing — Boulder.Plugin.ListPlugins

## Original Work
- **Original Authors**: iheart, YuXue (羽学), GanDiXiEn (肝帝熙恩)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/ListPlugins`)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TSAPI (`ServerApi.Plugins`) to pure Layer 1 **Boulder API 2.0** (`IPluginContext.Server.GetLoadedPlugins()`) with zero Engine API or OTAPI dependency.
- Replaced dynamic reflection helper with strongly-typed `PluginMetadata` formatting and clean plain-text output for console senders.
- Uses `Random.Shared` for per-entry Terraria chat color tags (`[c/RRGGBB:Name]`) and registers `/pllist` (`/listplugins`) with permission `listplugin`.
- Supports clean collectible hot-reload via `BoulderPluginBase` lifecycle cleanup.
