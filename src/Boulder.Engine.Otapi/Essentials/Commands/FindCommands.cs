using System.Reflection;
using Boulder.Engine.Otapi.Essentials.Utilities;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using ReLogic.Reflection;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.Essentials.Commands;

internal sealed class FindCommands
{
    private static readonly Lazy<IReadOnlyDictionary<int, string>> PrefixNamesById = new(BuildPrefixNameMap);

    private readonly BoulderEssentialsService _plugin;

    internal FindCommands(BoulderEssentialsService plugin) => _plugin = plugin;

    [Command(
        "find",
        Aliases = ["efind"],
        Permission = EssentialsPermissions.Find,
        Description = "Finds commands, items, NPCs, tiles, walls, buffs, or prefixes by name.",
        Usage = "/find <-command|-item|-npc|-tile|-wall|-buff|-prefix> <search...> [page]")]
    public void Find(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        if (context is null || !TryParseArguments(ctx, out string switchName, out string query, out int page))
        {
            return;
        }

        if (!TryExecuteSearch(context, switchName, query, out List<string> results, out PageDisplayOptions options))
        {
            SendUsage(ctx);
            return;
        }

        EssentialsTextHelper.SendPage(ctx, page, results, options);
    }

    private static bool TryExecuteSearch(
        EssentialsHostContext context,
        string switchName,
        string query,
        out List<string> results,
        out PageDisplayOptions options)
    {
        switch (switchName)
        {
            case "command" or "c":
                results = SearchCommands(context, query);
                options = new PageDisplayOptions("Found Commands", $"/find -command {query}", "No commands were found.");
                return true;

            case "item" or "i":
                results = SearchIdRange(1, ItemID.Count, id => ResolveLocalizedOrSearch(Lang.GetItemNameValue(id), id, ItemID.Search), query);
                options = new PageDisplayOptions("Found Items", $"/find -item {query}", "No items were found.");
                return true;

            case "npc" or "n":
                results = SearchNpcs(query);
                options = new PageDisplayOptions("Found NPCs", $"/find -npc {query}", "No NPCs were found.");
                return true;

            case "tile" or "t":
                results = SearchIdRange(0, TileID.Count, id => ResolveSearchOnly(id, TileID.Search), query);
                options = new PageDisplayOptions("Found Tiles", $"/find -tile {query}", "No tiles were found.");
                return true;

            case "wall" or "w":
                results = SearchIdRange(1, WallID.Count, id => ResolveSearchOnly(id, WallID.Search), query);
                options = new PageDisplayOptions("Found Walls", $"/find -wall {query}", "No walls were found.");
                return true;

            case "buff" or "b":
                results = SearchIdRange(1, BuffID.Count, id => ResolveLocalizedOrSearch(Lang.GetBuffName(id), id, BuffID.Search), query);
                options = new PageDisplayOptions("Found Buffs", $"/find -buff {query}", "No buffs were found.");
                return true;

            case "prefix" or "p":
                results = SearchIdRange(1, PrefixID.Count, ResolvePrefixName, query);
                options = new PageDisplayOptions("Found Prefixes", $"/find -prefix {query}", "No prefixes were found.");
                return true;

            default:
                results = [];
                options = default;
                return false;
        }
    }

    private static bool TryParseArguments(
        CommandContext ctx,
        out string switchName,
        out string query,
        out int page)
    {
        switchName = string.Empty;
        query = string.Empty;
        page = 1;

        if (ctx.Args.Count < 2 || !ctx.Args[0].StartsWith('-') || ctx.Args[0].Length < 2)
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /find <-switch> <name...> [page]");
            SendUsage(ctx);
            return false;
        }

        switchName = ctx.Args[0][1..].ToLowerInvariant();
        int queryEnd = ctx.Args.Count;
        if (ctx.Args.Count >= 3 && int.TryParse(ctx.Args[^1], out int parsedPage))
        {
            if (parsedPage <= 0)
            {
                ctx.ReplyError($"Invalid page '{ctx.Args[^1]}'!");
                return false;
            }

            page = parsedPage;
            queryEnd = ctx.Args.Count - 1;
        }

        query = string.Join(' ', ctx.Args.Skip(1).Take(queryEnd - 1)).Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /find <-switch> <name...> [page]");
            SendUsage(ctx);
            return false;
        }

        return true;
    }

    private static void SendUsage(CommandContext ctx)
    {
        ctx.ReplySuccess("Valid /find switches (alias: /efind):");
        ctx.ReplyInfo("-command (-c): Finds a command.");
        ctx.ReplyInfo("-item (-i): Finds an item.");
        ctx.ReplyInfo("-npc (-n): Finds an NPC.");
        ctx.ReplyInfo("-tile (-t): Finds a tile.");
        ctx.ReplyInfo("-wall (-w): Finds a wall.");
        ctx.ReplyInfo("-buff (-b): Finds a buff.");
        ctx.ReplyInfo("-prefix (-p): Finds an item prefix.");
    }

    private static List<string> SearchCommands(EssentialsHostContext context, string query)
    {
        var results = new List<string>();
        foreach (RegisteredCommandInfo cmd in context.Commands.GetAllCommands().OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            bool nameMatch = cmd.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || cmd.Aliases.Any(a => a.Contains(query, StringComparison.OrdinalIgnoreCase));
            if (!nameMatch)
            {
                continue;
            }

            string perm = string.IsNullOrEmpty(cmd.Permission) ? "none" : cmd.Permission;
            results.Add($"{cmd.Name} (Permission: {perm})");
        }

        return results;
    }

    private static List<string> SearchNpcs(string query)
    {
        List<string> results = SearchIdRange(-65, 0, id => Lang.GetNPCNameValue(id), query);
        results.AddRange(SearchIdRange(1, NPCID.Count, id => ResolveLocalizedOrSearch(Lang.GetNPCNameValue(id), id, NPCID.Search), query));
        return results;
    }

    private static List<string> SearchIdRange(
        int startInclusive,
        int endExclusive,
        Func<int, string> resolveName,
        string query)
    {
        var results = new List<string>();
        for (int id = startInclusive; id < endExclusive; id++)
        {
            string name = resolveName(id);
            if (!string.IsNullOrEmpty(name) && name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                results.Add($"{name} (ID: {id})");
            }
        }

        return results;
    }

    private static string ResolveLocalizedOrSearch(string localized, int id, IdDictionary search) =>
        !string.IsNullOrWhiteSpace(localized) ? localized : ResolveSearchOnly(id, search);

    private static string ResolveSearchOnly(int id, IdDictionary search) =>
        search.ContainsId(id) ? EssentialsTextHelper.SplitPascalCase(search.GetName(id)) : string.Empty;

    private static string ResolvePrefixName(int id)
    {
        if (Lang.prefix is not null && id >= 0 && id < Lang.prefix.Length)
        {
            string? localized = Lang.prefix[id]?.Value;
            if (!string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }
        }

        return PrefixNamesById.Value.TryGetValue(id, out string? fallback)
            ? fallback
            : string.Empty;
    }

    private static IReadOnlyDictionary<int, string> BuildPrefixNameMap()
    {
        var map = new Dictionary<int, string>();
        foreach (FieldInfo field in typeof(PrefixID).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType != typeof(int) ||
                string.Equals(field.Name, nameof(PrefixID.Count), StringComparison.Ordinal))
            {
                continue;
            }

            if (field.GetValue(null) is int id && id > 0 && !map.ContainsKey(id))
            {
                map[id] = EssentialsTextHelper.SplitPascalCase(field.Name);
            }
        }

        return map;
    }
}
