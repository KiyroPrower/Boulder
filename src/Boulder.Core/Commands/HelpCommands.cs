using System.Text;
using Boulder.Core.Configuration;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Models;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Commands;

/// <summary>
/// Built-in paginated /help command with inline short hints, line-width wrapping, and command inspection.
/// </summary>
public sealed class HelpCommands(
    IBoulderServer server,
    ICommandRegistry commands,
    BoulderConfig rootConfig,
    string configPath,
    ILogger<HelpCommands> logger)
{
    private static readonly RgbaColor HelpListColor = new(255, 244, 150);

    private readonly IBoulderServer _server = server;
    private readonly ICommandRegistry _commands = commands;
    private readonly BoulderConfig _rootConfig = rootConfig;
    private readonly string _configPath = configPath;
    private readonly ILogger<HelpCommands> _logger = logger;
    private Dictionary<string, string> _hintLookup = BuildSanitizedHints(rootConfig);

    private static Dictionary<string, string> BuildSanitizedHints(BoulderConfig cfg)
    {
        cfg.Help ??= new HelpSettings();
        cfg.Help.Sanitize();
        return cfg.Help.BuildHintLookup();
    }

    public void RefreshHints() => _hintLookup = BuildSanitizedHints(_rootConfig);

    [Command(
        "helpplus",
        Permission = "boulder.admin.reload",
        Description = "Shows Help settings or reloads boulder.json Help configuration with '/helpplus reload'.",
        Usage = "/helpplus [reload]")]
    public void HelpPlusCommand(CommandContext ctx)
    {
        if (ctx.Args.Count > 0 && string.Equals(ctx.Args[0], "reload", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                BoulderConfig reloaded = BoulderConfig.LoadOrCreate(_configPath);
                _rootConfig.Help = reloaded.Help;
                RefreshHints();
                ctx.ReplySuccess("[Help] Help configuration reloaded from boulder.json.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Help] Failed to reload Help configuration from '{Path}'.", _configPath);
                ctx.ReplyError("[Help] Failed to reload configuration.");
            }

            return;
        }

        HelpSettings cfg = _rootConfig.Help;
        ctx.ReplyInfo(
            $"[Help] CommandsPerPage: {cfg.CommandsPerPage} | CharsPerLine: {cfg.CharsPerLine} | DisplayShortHints: {cfg.DisplayShortHints} ({_hintLookup.Count} hints). Use '/helpplus reload' to reload.");
    }

    [Command(
        "help",
        Aliases = ["h", "?"],
        Permission = "boulder.help",
        Description = "Displays a paginated command list or detailed help for a specific command.",
        Usage = "/help [command|page]")]
    public void HelpCommand(CommandContext ctx)
    {
        if (ctx.Args.Count > 1)
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /help <command/page>");
            return;
        }

        List<RegisteredCommandInfo> commands = GetDeduplicatedCommands();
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

        SendCommandDetails(ctx, commands, ctx.Args[0]);
    }

    private List<RegisteredCommandInfo> GetDeduplicatedCommands()
    {
        IReadOnlyList<RegisteredCommandInfo> raw = _commands.GetAllCommands();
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

    private static bool ShouldPreferCommand(RegisteredCommandInfo candidate, RegisteredCommandInfo existing)
    {
        bool existingIsCore = existing.OwnerId.StartsWith("boulder.", StringComparison.OrdinalIgnoreCase);
        bool candidateIsCore = candidate.OwnerId.StartsWith("boulder.", StringComparison.OrdinalIgnoreCase);
        return existingIsCore && !candidateIsCore;
    }

    private void SendCommandPage(CommandContext ctx, List<RegisteredCommandInfo> allCommands, int requestedPage)
    {
        HelpSettings config = _rootConfig.Help;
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
        if (!_rootConfig.Help.DisplayShortHints || !_hintLookup.TryGetValue(commandName, out string? hint))
        {
            return string.Empty;
        }

        return plainText
            ? $"@{hint}"
            : $"[c/FF5260:@][c/FFD700:{hint}]";
    }

    private void SendCommandDetails(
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

        string sourcePlugin = ResolveSourcePluginName(cmd.OwnerId);
        ctx.ReplyInfo(plainText ? $"Source: {sourcePlugin}" : $"Source: [c/8500FF:{sourcePlugin}]");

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

    private string ResolveSourcePluginName(string ownerId)
    {
        foreach (PluginMetadata plugin in _server.GetLoadedPlugins())
        {
            if (string.Equals(plugin.Id, ownerId, StringComparison.OrdinalIgnoreCase))
            {
                return plugin.Name;
            }
        }

        return ownerId;
    }
}
