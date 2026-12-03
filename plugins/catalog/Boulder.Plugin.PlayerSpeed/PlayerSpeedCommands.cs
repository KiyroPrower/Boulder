using System.Globalization;
using System.Text;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Models;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.PlayerSpeed;

internal static class PlayerSpeedCommands
{
    private static readonly RgbaColor HelpHeaderColor = new(250, 235, 215);
    private static readonly RgbaColor HighlightYellow = new(244, 255, 150);
    private static readonly RgbaColor BroadcastYellow = new(255, 244, 150);

    private static readonly HashSet<string> DirectParameterKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "sd", "speed",
        "gd", "h", "height",
        "t", "sj", "time", "cooldown",
        "c", "ct", "count",
        "r", "range",
        "add"
    };

    internal static async Task ExecuteAsync(
        PlayerSpeedPlugin plugin,
        IPluginContext context,
        CommandContext ctx)
    {
        ICommandSender sender = ctx.Sender;
        bool isAdmin = sender.IsConsole || sender.HasPermission(PlayerSpeedPlugin.PermissionAdmin);
        if (!isAdmin && !sender.HasPermission(PlayerSpeedPlugin.PermissionUse))
        {
            ctx.ReplyError("[PlayerSpeed] You do not have permission to use /vel.");
            return;
        }

        if (ctx.Args.Count == 0)
        {
            SendHelp(plugin.Config, ctx, isAdmin);
            return;
        }

        if (!isAdmin)
        {
            SendHelp(plugin.Config, ctx, isAdmin: false);
            return;
        }

        await DispatchAdminSubcommandAsync(plugin, context, ctx).ConfigureAwait(false);
    }

    private static async Task DispatchAdminSubcommandAsync(
        PlayerSpeedPlugin plugin,
        IPluginContext context,
        CommandContext ctx)
    {
        string sub = ctx.Args[0].ToLowerInvariant();
        PlayerSpeedConfig cfg = plugin.Config;

        switch (sub)
        {
            case "on":
                cfg.Enabled = true;
                context.SaveConfig(cfg);
                ctx.ReplyInfo($"Player [{ctx.Sender.Name}] has [c/92C5EC:enabled] the speed boost.");
                return;

            case "off":
                cfg.Enabled = false;
                context.SaveConfig(cfg);
                ctx.ReplyInfo($"Player [{ctx.Sender.Name}] has [c/92C5EC:disabled] the speed boost.");
                return;

            case "mess":
                cfg.Mess = !cfg.Mess;
                context.SaveConfig(cfg);
                ctx.ReplySuccess(cfg.Mess
                    ? $"Player [{ctx.Sender.Name}] has [c/92C5EC:enabled] speed announcements."
                    : $"Player [{ctx.Sender.Name}] has [c/92C5EC:disabled] speed announcements.");
                return;

            case "boss":
                cfg.KilledBoss = !cfg.KilledBoss;
                context.SaveConfig(cfg);
                ctx.ReplySuccess(cfg.KilledBoss
                    ? $"Player [{ctx.Sender.Name}] has [c/92C5EC:enabled] auto boss progression mode."
                    : $"Player [{ctx.Sender.Name}] has [c/92C5EC:disabled] auto boss progression mode.");
                return;

            case "del":
                await HandleDeletePlayerAsync(plugin, context, ctx).ConfigureAwait(false);
                return;

            case "reset":
                await HandleResetAsync(plugin, context, ctx).ConfigureAwait(false);
                return;

            case "reload":
                plugin.ReloadFromCommand(context, ctx);
                return;

            case "set":
            case "s":
                HandleSetSubcommand(context, cfg, ctx, startIndex: 1);
                return;

            default:
                if (DirectParameterKeys.Contains(sub))
                {
                    HandleSetSubcommand(context, cfg, ctx, startIndex: 0);
                    return;
                }

                SendHelp(cfg, ctx, isAdmin: true);
                return;
        }
    }

    private static async Task HandleDeletePlayerAsync(
        PlayerSpeedPlugin plugin,
        IPluginContext context,
        CommandContext ctx)
    {
        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Usage: /vel del <PlayerName>");
            return;
        }

        string targetName = ctx.JoinArgs(1);
        await plugin.Store.DeleteAsync(context.Storage, targetName, ctx.CancellationToken).ConfigureAwait(false);
        ctx.ReplySuccess($"[c/E8585B:Deleted] data for {targetName}!");
    }

    private static async Task HandleResetAsync(
        PlayerSpeedPlugin plugin,
        IPluginContext context,
        CommandContext ctx)
    {
        PlayerSpeedConfig cfg = plugin.Config;
        if (cfg.KilledBoss && cfg.BossList is { Count: > 0 })
        {
            foreach (BossTierConfig tier in cfg.BossList)
            {
                tier.Enabled = false;
            }

            context.SaveConfig(cfg);
            ctx.ReplyInfo("Cleared all player data and reset boss progression mode.");
        }
        else
        {
            ctx.ReplyInfo("Cleared all player data.");
        }

        await plugin.Store.ClearAllAsync(context.Storage, ctx.CancellationToken).ConfigureAwait(false);
    }

    private static void HandleSetSubcommand(
        IPluginContext context,
        PlayerSpeedConfig cfg,
        CommandContext ctx,
        int startIndex)
    {
        if (ctx.Args.Count - startIndex < 2)
        {
            ctx.Reply(
                "Parameters: Speed([c/F24F62:sd]) Height([c/48DCB8:h]) Interval([c/4898DC:r]) Cooldown([c/FE7F53:t])\n" +
                "Uses([c/DBF34E:c]) Add Jump Item([c/59E32B:add]) Remove Jump Item([c/F14F63:del])\n" +
                "Format: [c/48DCB8:/vel s sd 20 add \"Panic Necklace\"...]\n" +
                "Make sure each parameter is followed by a valid number or item name, in any combination.",
                HighlightYellow);
            return;
        }

        List<(string Key, string Value)> pairs = ParsePairs(ctx.Args, startIndex);
        ApplySettings(context, cfg, ctx, pairs);
    }

    private static List<(string Key, string Value)> ParsePairs(IReadOnlyList<string> args, int startIndex)
    {
        var pairs = new List<(string Key, string Value)>();
        for (int i = startIndex; i + 1 < args.Count; i += 2)
        {
            pairs.Add((args[i].ToLowerInvariant(), args[i + 1]));
        }

        return pairs;
    }

    private static void ApplySettings(
        IPluginContext context,
        PlayerSpeedConfig cfg,
        CommandContext ctx,
        List<(string Key, string Value)> pairs)
    {
        var updatedItems = new List<int>(cfg.JumpHasArmorItem);
        var summary = new StringBuilder("Modified dash settings: ");

        foreach ((string key, string rawValue) in pairs)
        {
            if (!TryApplySingleSetting(cfg, updatedItems, ctx, key, rawValue, out string label))
            {
                return;
            }

            summary.AppendFormat(CultureInfo.InvariantCulture, "[c/94D3E4:{0}]([c/FF6975:{1}]) ", label, rawValue);
        }

        cfg.JumpHasArmorItem = updatedItems;
        context.SaveConfig(cfg);
        context.Server.Broadcast(summary.ToString().TrimEnd(), BroadcastYellow);
    }

    private static bool TryApplySingleSetting(
        PlayerSpeedConfig cfg,
        List<int> armorItems,
        CommandContext ctx,
        string key,
        string rawValue,
        out string label)
    {
        switch (key)
        {
            case "sd":
            case "speed":
                if (float.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out float speed))
                {
                    cfg.Speed = speed;
                }

                label = "Speed";
                return true;

            case "gd":
            case "h":
            case "height":
                if (float.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out float height))
                {
                    cfg.Height = height;
                }

                label = "Height";
                return true;

            case "t":
            case "sj":
            case "time":
            case "cooldown":
                if (int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int coolTime))
                {
                    cfg.CoolTime = coolTime;
                }

                label = "Cooldown";
                return true;

            case "c":
            case "ct":
            case "count":
                if (int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
                {
                    cfg.Count = count;
                }

                label = "Count";
                return true;

            case "r":
            case "range":
                if (double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out double range))
                {
                    cfg.Range = range;
                }

                label = "Interval";
                return true;

            case "add":
                return TryAddJumpItem(armorItems, ctx, rawValue, out label);

            case "del":
                return TryRemoveJumpItem(armorItems, ctx, rawValue, out label);

            default:
                label = key;
                return true;
        }
    }

    private static bool TryAddJumpItem(List<int> armorItems, CommandContext ctx, string query, out string label)
    {
        List<(int Id, string Name)> matches = FindItemsByIdOrName(query);
        if (!ValidateSingleItemMatch(ctx, query, matches, out (int Id, string Name) item))
        {
            label = string.Empty;
            return false;
        }

        if (!armorItems.Contains(item.Id))
        {
            armorItems.Add(item.Id);
            label = "Added item";
        }
        else
        {
            label = "Item already exists";
        }

        return true;
    }

    private static bool TryRemoveJumpItem(List<int> armorItems, CommandContext ctx, string query, out string label)
    {
        if (int.TryParse(query, NumberStyles.Integer, CultureInfo.InvariantCulture, out int itemId))
        {
            label = armorItems.Remove(itemId) ? "Removed item" : $"Item {itemId} does not exist";
            return true;
        }

        List<(int Id, string Name)> matches = FindItemsByIdOrName(query);
        if (!ValidateSingleItemMatch(ctx, query, matches, out (int Id, string Name) item))
        {
            label = string.Empty;
            return false;
        }

        label = armorItems.Remove(item.Id) ? "Removed item" : "Item does not exist";
        return true;
    }

    private static bool ValidateSingleItemMatch(
        CommandContext ctx,
        string query,
        List<(int Id, string Name)> matches,
        out (int Id, string Name) matched)
    {
        if (matches.Count == 0)
        {
            ctx.ReplyInfo($"Could not find item named '{query}'.");
            matched = default;
            return false;
        }

        if (matches.Count > 1)
        {
            string preview = string.Join(", ", matches.Take(5).Select(static m => $"{m.Name} ({m.Id})"));
            ctx.ReplyInfo($"Multiple items matched '{query}': {preview}. Please be more specific or use an item ID.");
            matched = default;
            return false;
        }

        matched = matches[0];
        return true;
    }

    private static List<(int Id, string Name)> FindItemsByIdOrName(string query)
    {
        var results = new List<(int Id, string Name)>();
        if (string.IsNullOrWhiteSpace(query))
        {
            return results;
        }

        if (int.TryParse(query, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numericId))
        {
            if (numericId > 0 && numericId < ItemID.Count)
            {
                string name = ResolveItemName(numericId);
                results.Add((numericId, name));
            }

            return results;
        }

        string trimmed = query.Trim();
        var partial = new List<(int Id, string Name)>();
        for (int id = 1; id < ItemID.Count; id++)
        {
            string name = ResolveItemName(id);
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                results.Add((id, name));
                return results;
            }

            if (name.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                partial.Add((id, name));
            }
        }

        return partial;
    }

    private static string ResolveItemName(int itemId)
    {
        try
        {
            string name = Lang.GetItemNameValue(itemId);
            return string.IsNullOrWhiteSpace(name) ? $"Item #{itemId}" : name;
        }
        catch
        {
            return $"Item #{itemId}";
        }
    }

    private static void SendHelp(PlayerSpeedConfig cfg, CommandContext ctx, bool isAdmin)
    {
        if (isAdmin)
        {
            ctx.Reply(
                "[i:3455][c/AD89D5:Pla][c/D68ACA:yer] [c/DF909A:Spe][c/E5A894:ed][i:3454]\n" +
                "/vel on -- Enable plugin\n" +
                "/vel off -- Disable plugin\n" +
                "/vel set -- Configure parameters\n" +
                "/vel boss -- Toggle boss progression mode\n" +
                "/vel mess -- Toggle announcements\n" +
                "/vel del <PlayerName> -- Delete player data\n" +
                "/vel reset -- Clear all data\n" +
                "/vel reload -- Reload configuration",
                HelpHeaderColor);
        }

        if (!cfg.KilledBoss)
        {
            ctx.ReplyInfo(
                $"Speed: [c/4EA4F2:{cfg.Speed}] Height: [c/FF5265:{cfg.Height}] " +
                $"Cooldown: [c/48DCB8:{cfg.CoolTime}] Interval: [c/47DCBD:{cfg.Range}]");
            return;
        }

        BossTierConfig? unlocked = cfg.GetMaxUnlockedTier();
        if (unlocked is not null)
        {
            ctx.ReplyInfo(
                $"Max Speed: [c/4EA4F2:{unlocked.Speed}] Max Height: [c/FF5265:{unlocked.Height}] " +
                $"Cooldown: [c/48DCB8:{unlocked.CoolTime}s] Uses: [c/47DCBD:{unlocked.Count}]");
        }
        else
        {
            ctx.ReplyInfo("Boss progression mode is active, and no configured boss has been defeated yet.");
        }
    }
}
