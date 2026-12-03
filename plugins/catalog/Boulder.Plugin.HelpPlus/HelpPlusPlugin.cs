using System.Text;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Models;
using Microsoft.Extensions.Logging;

namespace Boulder.Plugin.HelpPlus;

public sealed class HelpPlusPlugin : BoulderPluginBase
{
    private static readonly RgbaColor HelpListColor = new(255, 244, 150);

    private IPluginContext? _context;
    private HelpPlusConfig _config = new();
    private Dictionary<string, string> _hintLookup = new(StringComparer.OrdinalIgnoreCase);

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.helpplus",
        "HelpPlus",
        new Version(2026, 9, 28, 0),
        "Cai, YuXue (羽学)",
        "Enhanced paginated /help command with inline short command hints, line-width wrapping, and detailed command inspection.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        LoadConfiguration(context);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "HelpPlus enabled (commandsPerPage={PageSize}, charsPerLine={LineWidth}, hints={HintCount}).",
            _config.CommandsPerPage,
            _config.CharsPerLine,
            _hintLookup.Count);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _hintLookup = new(StringComparer.OrdinalIgnoreCase);
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "helpplus",
        Permission = "helpplus.admin",
        Description = "Shows HelpPlus status or reloads configuration with '/helpplus reload'.",
        Usage = "/helpplus [reload]")]
    public void HelpPlusCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count > 0 && string.Equals(ctx.Args[0], "reload", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                LoadConfiguration(context);
                ctx.ReplySuccess("[HelpPlus] Plugin configuration reloaded!");
            }
            catch (Exception ex)
            {
                context.Logger.LogError(ex, "[HelpPlus] Failed to reload configuration.");
                ctx.ReplyError("[HelpPlus] Failed to reload configuration.");
            }

            return;
        }

        ctx.ReplyInfo(
            $"[HelpPlus] CommandsPerPage: {_config.CommandsPerPage} | CharsPerLine: {_config.CharsPerLine} | DisplayShortHints: {_config.DisplayShortHints} ({_hintLookup.Count} hints). Use '/helpplus reload' to reload.");
    }

    [Command(
        "help",
        Aliases = ["h", "?"],
        Permission = "",
        Description = "Displays a paginated command list or detailed help for a specific command.",
        Usage = "/help [command|page]")]
    public void HelpCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count > 1)
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /help <command/page>");
            return;
        }

        List<RegisteredCommandInfo> commands = GetDeduplicatedCommands(context);
        int requestedPage = 1;
        if (ctx.Args.Count == 0 || int.TryParse(ctx.Args[0], out requestedPage))
        {
            if (requestedPage < 1)
            {
                ctx.ReplyError("Invalid page number. Page must be 1 or greater.");
                return;
            }

            SendCommandPage(ctx, commands, requestedPage);
            return;
        }

        SendCommandDetails(context, ctx, commands, ctx.Args[0]);
    }

    private void LoadConfiguration(IPluginContext context)
    {
        HelpPlusConfig loaded = context.LoadConfig<HelpPlusConfig>();
        loaded.Sanitize();
        _config = loaded;
        _hintLookup = loaded.BuildHintLookup();
    }

    private List<RegisteredCommandInfo> GetDeduplicatedCommands(IPluginContext context)
    {
        IReadOnlyList<RegisteredCommandInfo> raw = context.Commands.GetAllCommands();
        var byName = new Dictionary<string, RegisteredCommandInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (RegisteredCommandInfo cmd in raw)
        {
            if (!byName.TryGetValue(cmd.Name, out RegisteredCommandInfo? existing) ||
                ShouldPreferCommand(cmd, existing))
            {
                byName[cmd.Name] = cmd;
            }
        }

        return [.. byName.Values];
    }

    private bool ShouldPreferCommand(RegisteredCommandInfo candidate, RegisteredCommandInfo existing)
    {
        if (string.Equals(candidate.OwnerId, Metadata.Id, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(existing.OwnerId, Metadata.Id, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool existingIsCore = existing.OwnerId.StartsWith("boulder.core", StringComparison.OrdinalIgnoreCase);
        bool candidateIsCore = candidate.OwnerId.StartsWith("boulder.core", StringComparison.OrdinalIgnoreCase);
        return existingIsCore && !candidateIsCore;
    }

    private void SendCommandPage(CommandContext ctx, List<RegisteredCommandInfo> allCommands, int requestedPage)
    {
        HelpPlusConfig config = _config;
        List<RegisteredCommandInfo> allowed = allCommands
            .Where(cmd => CanRunCommand(ctx.Sender, cmd))
            .ToList();

        if (config.SortAlphabetically)
        {
            allowed.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        }

        if (allowed.Count == 0)
        {
            ctx.ReplyInfo("No commands are available.");
            return;
        }

        int pageSize = Math.Max(1, config.CommandsPerPage);
        int totalPages = Math.Max(1, (int)Math.Ceiling(allowed.Count / (double)pageSize));
        int page = Math.Min(requestedPage, totalPages);
        int start = (page - 1) * pageSize;

        bool plainText = ctx.Sender.IsConsole;
        var builder = new StringBuilder();
        builder.AppendLine(plainText
            ? $"Command List ({page}/{totalPages}):"
            : $"[c/FE727D:Command List] ([c/68A7E8:{page}]/[c/EC6AC9:{totalPages}]):");

        AppendWrappedCommands(builder, allowed.Skip(start).Take(pageSize), plainText, config.CharsPerLine);

        if (page < totalPages)
        {
            builder.AppendLine(plainText
                ? $"Type /help {page + 1} for more"
                : $"Type [c/68A7E8:/help {page + 1}] for more");
        }

        ctx.Reply(builder.ToString().TrimEnd(), HelpListColor);
    }

    private void AppendWrappedCommands(
        StringBuilder output,
        IEnumerable<RegisteredCommandInfo> pageCommands,
        bool plainText,
        int maxLineLength)
    {
        var currentLine = new StringBuilder();

        foreach (RegisteredCommandInfo cmd in pageCommands)
        {
            string entry = $"{FormatCommandEntry(cmd.Name, plainText)} ";
            if (currentLine.Length > 0 && currentLine.Length + entry.Length > maxLineLength)
            {
                output.AppendLine(currentLine.ToString().TrimEnd());
                currentLine.Clear();
            }

            currentLine.Append(entry);
        }

        if (currentLine.Length > 0)
        {
            output.AppendLine(currentLine.ToString().TrimEnd());
        }
    }

    private string FormatCommandEntry(string commandName, bool plainText)
    {
        string hint = FormatShortHint(commandName, plainText);
        return plainText
            ? $"/{commandName}{hint}"
            : $"[c/60D6D0:/][c/F1D06C:{commandName}]{hint}";
    }

    private string FormatShortHint(string commandName, bool plainText)
    {
        if (!_config.DisplayShortHints || !_hintLookup.TryGetValue(commandName, out string? hint))
        {
            return string.Empty;
        }

        return plainText
            ? $"@{hint}"
            : $"[c/FF5260:@][c/FFD700:{hint}]";
    }

    private static void SendCommandDetails(
        IPluginContext context,
        CommandContext ctx,
        List<RegisteredCommandInfo> allCommands,
        string rawQuery)
    {
        string query = rawQuery.Trim().TrimStart('/', '.');
        RegisteredCommandInfo? cmd = allCommands.Find(c =>
            string.Equals(c.Name, query, StringComparison.OrdinalIgnoreCase) ||
            c.Aliases.Any(alias => string.Equals(alias, query, StringComparison.OrdinalIgnoreCase)));

        if (cmd is null)
        {
            ctx.ReplyError("Invalid command.");
            return;
        }

        if (!CanRunCommand(ctx.Sender, cmd))
        {
            ctx.ReplyError("You do not have permission to view this command.");
            return;
        }

        bool plainText = ctx.Sender.IsConsole;
        ctx.ReplySuccess($"Help for /{cmd.Name}:");
        ctx.ReplyWarning(string.IsNullOrWhiteSpace(cmd.Description) ? "No description available." : cmd.Description);
        if (!string.IsNullOrWhiteSpace(cmd.Usage))
        {
            ctx.ReplyInfo($"Usage: {cmd.Usage}");
        }

        if (cmd.Aliases.Count > 0)
        {
            string aliases = string.Join(", ", cmd.Aliases);
            ctx.ReplyInfo(plainText ? $"Aliases: {aliases}" : $"Aliases: [c/00FFFF:{aliases}]");
        }

        string permissionText = FormatPermissionText(cmd.Permission, plainText);
        ctx.ReplyInfo($"Permission: {permissionText}");

        string sourcePlugin = ResolveSourcePluginName(context, cmd.OwnerId);
        ctx.ReplyInfo(plainText ? $"Source Plugin: {sourcePlugin}" : $"Source Plugin: [c/8500FF:{sourcePlugin}]");

        if (cmd.PlayerOnly)
        {
            ctx.ReplyInfo("*This command can only be executed in-game.");
        }
    }

    private static bool CanRunCommand(ICommandSender sender, RegisteredCommandInfo cmd) =>
        string.IsNullOrEmpty(cmd.Permission) || sender.HasPermission(cmd.Permission);

    private static string FormatPermissionText(string permission, bool plainText)
    {
        if (string.IsNullOrWhiteSpace(permission))
        {
            return plainText ? "No permission required" : "[c/C2FF39:No permission required]";
        }

        return plainText ? permission : $"[c/BF0705:{permission}]";
    }

    private static string ResolveSourcePluginName(IPluginContext context, string ownerId)
    {
        foreach (PluginMetadata plugin in context.Server.GetLoadedPlugins())
        {
            if (string.Equals(plugin.Id, ownerId, StringComparison.OrdinalIgnoreCase))
            {
                return plugin.Name;
            }
        }

        return ownerId;
    }
}
