# Credits & Licensing — Boulder.Plugin.ItemDecoration

## Original Work
- **Original Authors**: FrankV22, Soofa, ShaoSiMing (少司命)
- **Original Repositories**: `itsFrankV22/ItemsDeco-Plugin` + `FloatingText-Chat`
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/ItemDecoration`)
- **Upstream Version**: `3.0.2.1`
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / `TerrariaApi.Server` / `LazyAPI` to **Boulder API 2.0** (`BoulderPluginBase` + Layer 2 `IBoulderEngineAccess`).
- Replaced raw `On.OTAPI.Hooks.MessageBuffer.InvokeGetData` hook with `IPacketService.RegisterFilter` inspecting inbound Packet 13 (`PacketId.PlayerUpdate`) before vanilla updates `Main.player[who].selectedItem`.
- Replaced `LazyAPI.Extensions.SendCombatText` with `IBoulderEngineAccess.SendNetMessage((int)PacketId.CreateCombatTextExtended, ...)` and kept `ParticleOrchestrator.BroadcastParticleSpawn` on the main game thread.
- Replaced `PlayerHooks.PlayerChat` manual re-broadcast with `PlayerChatEvent` message rewriting (`e.Message`).
- Preserved all configuration keys and defaults from `ItemDecoration.en-US.json` via `System.Text.Json` (`IPluginContext.LoadConfig<ItemDecorationConfig>()`) and added `/itemdeco reload` (`itemdecoration.admin`).
