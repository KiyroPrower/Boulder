# Credits & Licensing — Boulder.Plugin.RecipesBrowser

## Original Work
- **Original Authors**: Prism (棱镜), YuXue (羽学), Cai
- **Original Repository**: [1242509682/RecipesBrowser](https://github.com/1242509682/RecipesBrowser)
- **Upstream Collection**: [UnrealMultiple/TShockPlugin](https://github.com/UnrealMultiple/TShockPlugin) (`src/RecipesBrowser`)
- **Upstream License**: GNU General Public License v3.0 (`GPL-3.0`)

## Boulder API 2.0 Fork Modifications
- Ported from TShock / OTAPI `IL.Terraria.Lang.BuildMapAtlas` to **Boulder API 2.0** using `IHookManager.AddILHook` (automatically disposed on unload/hot-reload) and `IBoulderEngineAccess.Recipes`.
- **Safe IL cursor patch**: Replaced brittle index-based `il.Instrs.RemoveAt(0)` removals with a `MonoMod.Cil.ILCursor` pattern match targeting the `ldsfld Main.dedServ` / `brfalse` / `ret` guard, and wrapped `MapHelper.Initialize()` + `Lang.BuildMapAtlas()` on the main thread with a graceful fallback to `TileID.Search.GetName`.
- Replaced `TShock.Utils.GetItemByIdOrName` and `TShock.Utils.ItemTag` with native Terraria item resolution (`Lang.GetItemNameValue` + `ItemID.Search`), multi-word item query parsing for both result (`c`) and material (`r`) modes, `RecipeGroup` matching in material mode, and Terraria 1.4.6.1 recipe condition reporting (`needTorchGodsFavor`, `needMechdusa`, `needGraveyardBiome`, etc.).
- Registers `/find` with aliases `/fd` and `/recipe` under permission `recipesbrowser.use`.
