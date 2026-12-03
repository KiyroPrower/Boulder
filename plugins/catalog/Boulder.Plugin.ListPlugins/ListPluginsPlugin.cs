using System.Text;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Microsoft.Extensions.Logging;

namespace Boulder.Plugin.ListPlugins;

public sealed class ListPluginsPlugin : BoulderPluginBase
{
    private IPluginContext? _context;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.listplugins",
        "ListPlugins",
        new Version(1, 0, 9, 1),
        "iheart, YuXue (羽学), GanDiXiEn (肝帝熙恩)",
        "Lists all loaded Boulder plugins with name, version, author, and description.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "pllist",
        Aliases = ["listplugins"],
        Permission = "listplugin",
        Description = "Lists all loaded Boulder plugins.",
        Usage = "/pllist")]
    public void ListLoadedPluginsCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        try
        {
            IReadOnlyList<PluginMetadata> plugins = context.Server.GetLoadedPlugins();
            if (plugins.Count == 0)
            {
                ctx.ReplyInfo("No plugins are currently loaded.");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"Loaded Plugins ({plugins.Count}):");

            foreach (PluginMetadata plugin in plugins.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            {
                sb.AppendLine(FormatPluginLine(plugin, ctx.Sender.IsConsole));
            }

            ctx.ReplyInfo(sb.ToString().TrimEnd());
        }
        catch (Exception ex)
        {
            context.Logger.LogError(ex, "Failed to retrieve loaded plugins list.");
            ctx.ReplyError("An error occurred while retrieving the plugin list.");
        }
    }

    private static string FormatPluginLine(PluginMetadata plugin, bool plainText)
    {
        string displayName = plainText ? plugin.Name : ColorizeName(plugin.Name);
        string line = $"{displayName} - Version: {plugin.Version} - Author: {plugin.Author}";
        return string.IsNullOrWhiteSpace(plugin.Description)
            ? line
            : $"{line}, Description: {plugin.Description}";
    }

    private static string ColorizeName(string name)
    {
        string colorTag = $"[c/{Random.Shared.Next(0x202020, 0x1000000):X6}:";
        string escaped = name.Replace("]", "]" + colorTag + "]");
        return $"{colorTag}{escaped}]";
    }
}
