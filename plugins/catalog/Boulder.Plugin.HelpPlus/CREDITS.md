# Credits & Licensing — Boulder.Plugin.HelpPlus

## Original Work
- **Original Authors**: Cai, YuXue (羽学)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/HelpPlus`)
- **Upstream Version**: `2026.9.28.0` (TShockPlugin-EN edition)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server (`TShockAPI.Commands.ChatCommands`, `PaginationTools`, `Newtonsoft.Json`) to pure Layer 1 **Boulder API 2.0** (`BoulderPluginBase`, `ICommandRegistry.GetAllCommands()`) with zero Engine API or OTAPI dependency.
- Overrides `/help` (plus `/h` and `/?` aliases) cleanly via `[Command("help", ...)]`; Boulder's `CommandRegistry` automatically restores the built-in `/help` handler on plugin unload or hot-reload.
- Deduplicates overridden command names and filters listed/inspected commands via `ICommandSender.HasPermission(cmd.Permission)`, while rendering clean plain-text output for console senders and Terraria color-tagged output for in-game players.
- Preserved all `HelpPlus.json` configuration keys (`CommandsPerPage`, `CharsPerLine`, `SortAlphabetically`, `DisplayShortHints`, `ShortCommandHints`) and all 178 English short command hints via `System.Text.Json` (`IPluginContext.LoadConfig<HelpPlusConfig>()`).
- Added `/helpplus reload` (`helpplus.admin`) for live configuration reloading and English messages.
