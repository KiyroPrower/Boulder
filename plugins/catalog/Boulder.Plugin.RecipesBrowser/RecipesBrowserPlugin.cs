using System.Reflection;
using Boulder.Engine.Api;
using Boulder.Hooking;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MonoMod.Cil;
using Terraria;
using Terraria.Map;

namespace Boulder.Plugin.RecipesBrowser;

public sealed class RecipesBrowserPlugin : BoulderPluginBase
{
    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.recipesbrowser",
        "RecipesBrowser",
        new Version(1, 1, 3, 1),
        "Prism (棱镜), YuXue (羽学), Cai",
        "Looks up Terraria item crafting recipes and reverse material uses via /find (/fd, /recipe).");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        InstallBuildMapAtlasHook(context);
        context.Server.RunOnMainThread(() =>
        {
            try
            {
                MapHelper.Initialize();
                Lang.BuildMapAtlas();
            }
            catch (Exception ex)
            {
                context.Logger.LogWarning(ex, "Could not initialize Terraria map legend atlas; crafting station names will fall back to TileID.Search.");
            }
        });
        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "find",
        Aliases = ["fd", "recipe"],
        Permission = "recipesbrowser.use",
        Description = "Looks up crafting recipes ('c', default) or items crafted from a material ('r').",
        Usage = "/find <item ID|name> [c|r]")]
    public async ValueTask FindRecipeCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        if (context is null)
        {
            return;
        }

        if (engine is null)
        {
            ctx.ReplyError("Terraria engine access is unavailable on this server.");
            return;
        }

        if (ctx.Args.Count == 0)
        {
            ctx.ReplyError("Invalid syntax! Usage: /find <Item ID|Item Name> [c|r]");
            return;
        }

        (string query, bool reverseMaterialMode) = ParseQueryAndMode(ctx.Args);
        if (string.IsNullOrWhiteSpace(query))
        {
            ctx.ReplyError("Invalid syntax! Usage: /find <Item ID|Item Name> [c|r]");
            return;
        }

        RecipeLookupReply reply = context.Dispatcher is not null
            ? await context.Dispatcher.InvokeOnMainThreadAsync(
                () => ExecuteLookup(engine, query, reverseMaterialMode),
                ctx.CancellationToken).ConfigureAwait(false)
            : ExecuteLookup(engine, query, reverseMaterialMode);

        switch (reply.Kind)
        {
            case ReplyKind.Error:
                ctx.ReplyError(reply.Message);
                break;
            case ReplyKind.Success:
                ctx.ReplySuccess(reply.Message);
                break;
            default:
                ctx.ReplyWarning(reply.Message);
                break;
        }
    }

    private void InstallBuildMapAtlasHook(IPluginContext context)
    {
        IHookManager? hooks = context.Services.GetService<IHookManager>() ?? _engine?.Hooks;
        if (hooks is null)
        {
            context.Logger.LogWarning("IHookManager is unavailable; station names will fall back to TileID.Search.");
            return;
        }

        MethodInfo? buildMapAtlas = typeof(Lang).GetMethod(
            nameof(Lang.BuildMapAtlas),
            BindingFlags.Public | BindingFlags.Static,
            Type.EmptyTypes);
        if (buildMapAtlas is null)
        {
            context.Logger.LogWarning("Terraria.Lang.BuildMapAtlas() was not found; station names will fall back to TileID.Search.");
            return;
        }

        hooks.AddILHook(
            Metadata.Id,
            buildMapAtlas,
            PatchBuildMapAtlasDedServGuard,
            new HookOptions { Description = "Allow Lang.BuildMapAtlas to populate tile legend names on dedicated server" });
    }

    private static void PatchBuildMapAtlasDedServGuard(ILContext il)
    {
        var cursor = new ILCursor(il);
        if (cursor.TryGotoNext(
            MoveType.Before,
            instr => instr.MatchLdsfld(typeof(Main), nameof(Main.dedServ)),
            instr => instr.MatchBrfalse(out _),
            instr => instr.MatchRet()))
        {
            cursor.RemoveRange(3);
        }
    }

    private static (string Query, bool ReverseMaterialMode) ParseQueryAndMode(IReadOnlyList<string> args)
    {
        if (args.Count >= 2)
        {
            string last = args[^1];
            if (string.Equals(last, "r", StringComparison.OrdinalIgnoreCase))
            {
                return (string.Join(' ', args.Take(args.Count - 1)), true);
            }

            if (string.Equals(last, "c", StringComparison.OrdinalIgnoreCase))
            {
                return (string.Join(' ', args.Take(args.Count - 1)), false);
            }
        }

        return (string.Join(' ', args), false);
    }

    private static RecipeLookupReply ExecuteLookup(IBoulderEngineAccess engine, string query, bool reverseMaterialMode)
    {
        List<ItemMatch> matches = RecipeFormatter.FindItemsByIdOrName(query);
        if (matches.Count == 0)
        {
            return new RecipeLookupReply(ReplyKind.Error, "Item not found.");
        }

        if (matches.Count > 1)
        {
            return new RecipeLookupReply(ReplyKind.Error, RecipeFormatter.FormatMultipleMatches(query, matches));
        }

        ItemMatch target = matches[0];
        if (reverseMaterialMode)
        {
            string? usedIn = RecipeFormatter.FormatRecipesByMaterial(engine.Recipes, target);
            return usedIn is null
                ? new RecipeLookupReply(ReplyKind.Error, $"{target.Name} is not used as a crafting material in any recipe.")
                : new RecipeLookupReply(ReplyKind.Success, usedIn);
        }

        string? craftedBy = RecipeFormatter.FormatRecipesByResult(engine.Recipes, target);
        return craftedBy is null
            ? new RecipeLookupReply(ReplyKind.Error, "This item has no crafting recipe.")
            : new RecipeLookupReply(ReplyKind.Warning, craftedBy);
    }

    private enum ReplyKind
    {
        Error,
        Success,
        Warning
    }

    private readonly record struct RecipeLookupReply(ReplyKind Kind, string Message);
}
