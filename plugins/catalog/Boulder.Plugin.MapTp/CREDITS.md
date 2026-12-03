# Credits & Licensing — Boulder.Plugin.MapTp

## Original Work
- **Original Authors**: Nova4334, GanDiXiEn (肝帝熙恩)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/MapTp`)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock (`GetDataHandlers.ReadNetModule`) to **Boulder API 2.0** using `IPacketService.RegisterFilter` on Packet 82 (`PacketId.LoadNetModule`), resolving the `NetPingModule` ID dynamically via `NetManager.Instance.GetId<NetPingModule>()` and parsing the little-endian `Vector2` tile coordinates without heap allocations.
- **Fixed upstream solid-block check bug**: The original TShock implementation mistakenly checked `!(pos.X == Tile.Type_Solid && pos.Y == Tile.Type_Solid)` (comparing coordinates against the constant `0`) instead of inspecting the tile grid. This Boulder port bounds-checks `(tileX, tileY)` through `IBoulderEngineAccess.Tiles` and verifies `tile.active() && Main.tileSolid[tile.type]` on the main game thread before teleporting via `player.Teleport(tileX, tileY)`.
- Preserves permission semantics: `maptp` allows teleportation into any in-bounds tile (including solid blocks), while `maptp.noclip` allows teleportation only to non-solid tiles.
