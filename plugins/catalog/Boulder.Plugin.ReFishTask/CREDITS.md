# Credits & Licensing — Boulder.Plugin.ReFishTask

## Original Work
- **Original Authors**: onusai, YuXue (羽学)
- **Original Repository**: [onusai/tshock-quest-fish-unlimited](https://github.com/onusai/tshock-quest-fish-unlimited)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/ReFishTask`)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock (`ServerApi.Hooks.NetGetData`, `ServerApi.Hooks.ServerJoin`, `Newtonsoft.Json`) to **Boulder API 2.0** using `IPacketService.RegisterFilter` on Packet 75 (`PacketId.CompleteAnglerQuest`), `PlayerJoinedEvent`, and `System.Text.Json` via `IPluginContext.LoadConfig<ReFishTaskConfig>()`.
- Defers `Main.anglerWhoFinishedToday` removal, progression-aware quest fish rolling (`SwitchQuestFish`), and `NetMessage.SendAnglerQuest(whoAmI)` onto the main game thread after vanilla packet 75 executes, ensuring the player's name is cleanly cleared immediately.
- Added `/refishtask reload` command under permission `refishtask.admin` and bounded the quest fish reroll loop to avoid infinite loops in custom world configurations.
