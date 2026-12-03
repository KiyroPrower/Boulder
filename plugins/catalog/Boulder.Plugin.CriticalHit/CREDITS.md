# Credits & Licensing — Boulder.Plugin.CriticalHit

## Original Work
- **Original Authors**: White, Stone Free, GanDiXiEn (肝帝熙恩)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/CriticalHit`)
- **Upstream Version**: `1.3.0.0` (TShockPlugin-EN rewrite)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / TerrariaApi.Server (`ServerApi.Hooks.NpcStrike`, `GeneralHooks.ReloadEvent`, `Newtonsoft.Json`) to **Boulder API 2.0** (`BoulderPluginBase`, `NpcHurtEvent`, and Layer 2 `IBoulderEngineAccess`).
- Preserved the v1.3.0.0 weapon classification (`Melee`, `Explosive`, `Ranged`, `Magic`) using `ItemID.Sets.Explosives` and the attacker's held item (`Main.player[idx].HeldItem`).
- Broadcasts colored floating combat text on the main game thread via `IBoulderEngineAccess.SendNetMessage` (`PacketId.CreateCombatTextExtended` / `MessageID.CombatTextString`).
- Replaced `Newtonsoft.Json` config handling with `System.Text.Json` via `IPluginContext.LoadConfig<CriticalHitConfig>()` / `SaveConfig(...)`, preserving all `CriticalConfig.json` keys (`Enable`, `OnlyShowOnCrit`, `CritMessages`) and English default messages.
- Added `/criticalhit reload` command (`criticalhit.admin`) for live configuration reloading and English command/log messages.
