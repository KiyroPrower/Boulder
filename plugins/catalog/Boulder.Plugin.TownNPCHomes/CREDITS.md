# Credits & Licensing — Boulder.Plugin.TownNPCHomes

## Original Work
- **Original Authors**: Prism (棱镜), YuXue (羽学)
- **Original Source**: [bbstr.net/r/72](https://www.bbstr.net/r/72/)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/TownNPCHomes`, locally rewritten v1.2.0.0)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock (`GetDataHandlers.NPCHome`) to **Boulder API 2.0** using `IPacketService.RegisterFilter` on Packet 60 (`PacketId.UpdateNpcHome`) and `/npchome` under permission `townnpchomes.use`.
- Preserves the exact v1.2.0.0 floor stand math (`tileX * 16f + 8f - npc.width * 0.5f`, `tileY * 16f - npc.height - 0.1f`), resets `npc.velocity` and `npc.netOffset` to `Vector2.Zero`, marks `npc.netUpdate = true`, and broadcasts `PacketId.NpcUpdate` via `IBoulderEngineAccess`.
- Marshals post-assignment teleportation onto the main game thread after vanilla `WorldGen.moveRoom` validates the room, and supports both classic town NPCs (`townNPC`) and town pets/slimes (`isLikeATownNPC`).
