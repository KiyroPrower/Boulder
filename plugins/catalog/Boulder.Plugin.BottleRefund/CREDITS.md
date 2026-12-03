# Credits & Licensing — Boulder.Plugin.BottleRefund

## Original Work
- **Original Author**: NotNow (不是现在)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/BottleRefund`)
- **Upstream Version**: `1.0.0`
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / `TerrariaApi.Server` / `Newtonsoft.Json` to **Boulder API 2.0** (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`).
- Preserved the exact delayed (8s) inventory-ledger settlement algorithm (exact slot-move matching, partial chest-deposit consumption, partial drop consumption, single-unit drink classification, and ledger overflow protection).
- Replaced `GetDataHandlers.{PlayerSlot, ItemDrop, ChestItemChange}`, `ServerApi.Hooks.{ServerLeave, GameUpdate, GamePostInitialize}`, and `Main.OnTickForThirdPartySoftwareOnly` with `PlayerInventoryUpdateEvent`, `PlayerItemDropEvent`, `IPacketService.RegisterFilter` (Packet 32 `ChestItem`), `PlayerLeftEvent`, and Boulder's auto-cleaned `RunEvery` main-thread pump.
- Replaced `Newtonsoft.Json` configuration with `System.Text.Json` via `IPluginContext.LoadConfig<BottleRefundConfig>()` / `SaveConfig(...)`, preserving all 8 `BottleRefund.json` keys and defaults.
- Added `/bottlerefund reload` (`bottlerefund.admin`) for live configuration reload and potion-set refresh.
