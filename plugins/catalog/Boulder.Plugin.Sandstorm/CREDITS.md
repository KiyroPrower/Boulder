# Credits & Licensing — Boulder.Plugin.Sandstorm

## Original Work
- **Original Authors**: onusai, YuXue (羽学)
- **Original Repository**: [onusai/tshock-onus-utility](https://github.com/onusai/tshock-onus-utility)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/Sandstorm`)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock (`Newtonsoft.Json`, `GeneralHooks.ReloadEvent`) to **Boulder API 2.0** using `System.Text.Json`, `IPluginContext.LoadConfig<SandstormConfig>()` / `SaveConfig`, and main-thread marshalling via `IGameThreadDispatcher`.
- Preserves JSON configuration keys (`Usage`, `CommandEnabled`, `BroadcastEnabled`, `BroadcastColorRGB`, `StartWindSpeedTarget`, `StopWindSpeedTarget`) and adds `/sandstorm reload` under permission `sandstorm.admin`.
- **Terraria 1.4.6.1 weather safety fix**: Automatically normalizes legacy mph wind targets (`|value| > 0.8`, such as `35` / `20` from older TShock configs) into Terraria's native `[-0.8, 0.8]` wind range (`value / 50f`), preventing vanilla 1.4.6.1 `Main.UpdateWeather` client crashes while ensuring `Main.windSpeedCurrent` meets `Sandstorm.HasSufficientWind()` (`>= 0.6f`) when starting a sandstorm.
- Broadcasts `PacketId.WorldInfo` on both start and stop so clients immediately reflect the sandstorm state change.
