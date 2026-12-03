# Credits & Licensing — Boulder.Plugin.ShowArmors

## Original Work
- **Original Authors**: Ak, GanDiXiEn (肝帝熙恩)
- **Original Repository**: [yf836760/ShowArmors](https://github.com/yf836760/ShowArmors)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/ShowArmors`)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock (`TSPlayer.TPlayer`) to **Boulder API 2.0** using `IBoulderEngineAccess.Players[idx]` marshalled safely onto Terraria's main game thread via `IGameThreadDispatcher.InvokeOnMainThreadAsync`.
- Registers `/showarmors` with aliases `/show` and `/zb` under permission `showarmors`.
- Formats equipped armor (`armor[0..2]`), accessories (`armor[3..9]`), and held item (`inventory[selectedItem]`) using `[i/p<prefix>:<netID>]` tags with bounds-checked `Lang.prefix` resolution.
- Cleaned up duplicate "Holding" text when inspecting another player and handled empty held slots gracefully.
