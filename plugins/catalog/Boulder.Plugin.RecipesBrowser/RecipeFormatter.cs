using System.Text;
using Terraria;
using Terraria.ID;
using Terraria.Map;

namespace Boulder.Plugin.RecipesBrowser;

internal readonly record struct ItemMatch(int ItemId, string Name);

internal static class RecipeFormatter
{
    private const int MaxDisplayedMatches = 10;
    private const int ItemsPerMaterialLine = 5;

    public static List<ItemMatch> FindItemsByIdOrName(string query)
    {
        if (int.TryParse(query, out int itemId))
        {
            return itemId > 0 && itemId < ItemID.Count
                ? [new ItemMatch(itemId, ResolveItemName(itemId))]
                : [];
        }

        var exact = new List<ItemMatch>();
        var partial = new List<ItemMatch>();
        for (int id = 1; id < ItemID.Count; id++)
        {
            ClassifyItemMatch(id, query, exact, partial);
        }

        return exact.Count > 0 ? exact : partial;
    }

    private static void ClassifyItemMatch(int id, string query, List<ItemMatch> exact, List<ItemMatch> partial)
    {
        string localized = Lang.GetItemNameValue(id);
        string internalName = ItemID.Search.ContainsId(id) ? ItemID.Search.GetName(id) : string.Empty;
        string displayName = string.IsNullOrWhiteSpace(localized) ? internalName : localized;
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return;
        }

        if (MatchesExact(localized, internalName, query))
        {
            exact.Add(new ItemMatch(id, displayName));
        }
        else if (MatchesPartial(localized, internalName, query))
        {
            partial.Add(new ItemMatch(id, displayName));
        }
    }

    private static bool MatchesExact(string localized, string internalName, string query) =>
        string.Equals(localized, query, StringComparison.OrdinalIgnoreCase)
        || string.Equals(internalName, query, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesPartial(string localized, string internalName, string query) =>
        localized.Contains(query, StringComparison.OrdinalIgnoreCase)
        || internalName.Contains(query, StringComparison.OrdinalIgnoreCase);

    public static string FormatMultipleMatches(string query, IReadOnlyList<ItemMatch> matches)
    {
        IEnumerable<string> preview = matches
            .Take(MaxDisplayedMatches)
            .Select(m => $"{m.Name} ({m.ItemId})");
        string suffix = matches.Count > MaxDisplayedMatches
            ? $" ... and {matches.Count - MaxDisplayedMatches} more"
            : string.Empty;
        return $"Multiple items matched '{query}': {string.Join(", ", preview)}{suffix}";
    }

    public static string? FormatRecipesByResult(Recipe[] recipes, ItemMatch target)
    {
        List<Recipe> matches = CollectRecipes(recipes, r => r.createItem is { type: > 0 } created && created.type == target.ItemId);
        if (matches.Count == 0)
        {
            return null;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Item: {ItemTag(target.ItemId)} {target.Name} ({target.ItemId})");

        for (int i = 0; i < matches.Count; i++)
        {
            sb.AppendLine($"{FormatNumberIcons(i + 1)} Recipe {i + 1}:");
            AppendRecipeDetails(sb, matches[i]);
        }

        return sb.ToString().TrimEnd();
    }

    public static string? FormatRecipesByMaterial(Recipe[] recipes, ItemMatch material)
    {
        List<Recipe> matches = CollectRecipes(recipes, r => UsesMaterial(r, material.ItemId));
        if (matches.Count == 0)
        {
            return null;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Craftable items using {ItemTag(material.ItemId)} {material.Name}:");

        for (int i = 0; i < matches.Count; i++)
        {
            Item created = matches[i].createItem;
            string name = ResolveItemName(created.type);
            string stackSuffix = created.stack > 1 ? $"x{created.stack}" : string.Empty;
            sb.Append($"{ItemTag(created.type)}{name}{stackSuffix}");

            if (i + 1 < matches.Count)
            {
                sb.Append((i + 1) % ItemsPerMaterialLine == 0 ? '\n' : ", ");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static List<Recipe> CollectRecipes(Recipe[] recipes, Func<Recipe, bool> predicate)
    {
        int limit = Recipe.numRecipes > 0 ? Math.Min(recipes.Length, Recipe.numRecipes) : recipes.Length;
        var results = new List<Recipe>();
        for (int i = 0; i < limit; i++)
        {
            Recipe? recipe = recipes[i];
            if (recipe is not null && recipe.createItem is { type: > 0 } && predicate(recipe))
            {
                results.Add(recipe);
            }
        }

        return results;
    }

    private static bool UsesMaterial(Recipe recipe, int itemId) =>
        HasRequiredItem(recipe.requiredItem, itemId) || HasAcceptedRecipeGroup(recipe.acceptedGroups, itemId);

    private static bool HasRequiredItem(Item?[]? requiredItems, int itemId)
    {
        if (requiredItems is null)
        {
            return false;
        }

        foreach (Item? required in requiredItems)
        {
            if (required is { type: > 0, stack: > 0 } && required.type == itemId)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAcceptedRecipeGroup(int[]? acceptedGroups, int itemId)
    {
        if (acceptedGroups is null)
        {
            return false;
        }

        foreach (int groupId in acceptedGroups)
        {
            if (groupId < 0)
            {
                break;
            }

            if (RecipeGroup.recipeGroups.TryGetValue(groupId, out RecipeGroup? group)
                && group.ValidItems.Contains(itemId))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendRecipeDetails(StringBuilder sb, Recipe recipe)
    {
        sb.Append("Materials: ");
        if (recipe.requiredItem is not null)
        {
            foreach (Item? required in recipe.requiredItem)
            {
                if (required is not { type: > 0, stack: > 0 })
                {
                    continue;
                }

                string itemName = ResolveItemName(required.type);
                string stackText = required.maxStack == 1 || required.stack <= 1 ? string.Empty : $"x{required.stack}";
                sb.Append($"{ItemTag(required.type)}{itemName}{stackText} ");
            }
        }

        sb.AppendLine();
        sb.Append("Crafting Station: ");
        AppendStationsAndConditions(sb, recipe);
        sb.AppendLine();
    }

    private static void AppendStationsAndConditions(StringBuilder sb, Recipe recipe)
    {
        var conditions = new List<string>();
        if (recipe.requiredTile >= 0)
        {
            conditions.Add(ResolveStationName(recipe.requiredTile));
        }

        if (recipe.needHoney)
        {
            conditions.Add("[i:1134] Honey");
        }

        if (recipe.needWater)
        {
            conditions.Add("[i:126] Water");
        }

        if (recipe.needLava)
        {
            conditions.Add("[i:4825] Lava");
        }

        if (recipe.needSnowBiome)
        {
            conditions.Add("[i:593] Snow Biome");
        }

        if (recipe.needMechdusa)
        {
            conditions.Add("[i:4956] Zenith Seed");
        }

        if (recipe.needGraveyardBiome)
        {
            conditions.Add("[i:321] Ecto Mist");
        }

        if (recipe.needTorchGodsFavor)
        {
            conditions.Add("[i:5043] Torch God's Favor");
        }

        sb.Append(conditions.Count > 0 ? string.Join(", ", conditions) : "By Hand");
    }

    private static string ResolveStationName(int tileId)
    {
        if (MapHelper.tileLookup is not null
            && Lang._mapLegendCache is not null
            && (uint)tileId < (uint)MapHelper.tileLookup.Length)
        {
            int lookupIndex = MapHelper.tileLookup[tileId];
            if ((uint)lookupIndex < (uint)Lang._mapLegendCache.Length)
            {
                string? legendName = Lang._mapLegendCache[lookupIndex]?.Value;
                if (!string.IsNullOrWhiteSpace(legendName))
                {
                    return legendName;
                }
            }
        }

        return TileID.Search.ContainsId(tileId)
            ? TileID.Search.GetName(tileId)
            : $"Tile #{tileId}";
    }

    private static string ResolveItemName(int itemId)
    {
        string localized = Lang.GetItemNameValue(itemId);
        if (!string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        return ItemID.Search.ContainsId(itemId)
            ? ItemID.Search.GetName(itemId)
            : $"Item #{itemId}";
    }

    private static string FormatNumberIcons(int number)
    {
        var sb = new StringBuilder();
        foreach (char digit in number.ToString())
        {
            if (digit is >= '0' and <= '9')
            {
                sb.Append($"[i:{2703 + (digit - '0')}]");
            }
        }

        return sb.ToString();
    }

    private static string ItemTag(int itemId) => $"[i:{itemId}]";
}
