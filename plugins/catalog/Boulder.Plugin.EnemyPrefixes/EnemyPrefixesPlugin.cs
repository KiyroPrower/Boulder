using Boulder.Engine.Api;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Boulder.Plugin.EnemyPrefixes;

public sealed class EnemyPrefixesPlugin : BoulderPluginBase
{
    public const string AdminPermission = "enemyprefixes.admin";
    public const string ReloadPermission = "enemyprefixes.reload";

    private IPluginContext? _context;
    private NpcPrefixManager? _manager;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.enemyprefixes",
        "EnemyPrefixes",
        new Version(1, 0, 1),
        "Casa",
        "Ordinary monsters can spawn with a prefix: stronger, faster, with biome or type effects.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        IBoulderEngineAccess? engine = context.Services.GetService<IBoulderEngineAccess>();
        CompiledConfig compiled = LoadCompiledConfig(context);

        _manager = new NpcPrefixManager(engine, context.Logger, compiled);

        context.Subscribe<NpcSpawnEvent>(_manager.OnNpcSpawn);
        context.Subscribe<NpcKilledEvent>(_manager.OnNpcKilled);
        context.Subscribe<ServerTickEvent>(_manager.OnServerTick);
        context.Subscribe<PlayerHurtEvent>(_manager.OnPlayerHurt, EventPriority.Monitor);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);

        if (context.PacketService is not null)
        {
            context.PacketService.RegisterFilter(Metadata.Id, _manager.OnPacketFilter, priority: int.MaxValue);
        }
        else
        {
            context.Logger.LogWarning("[EnemyPrefixes] IPacketService is unavailable; NPC source detection relies on PlayerHurtEvent.SourceNpcIndex.");
        }

        context.RegisterCommands(this);

        if (engine is null)
        {
            context.Logger.LogWarning("[EnemyPrefixes] IBoulderEngineAccess is unavailable (headless mode); NPC prefixing is inactive.");
        }

        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _manager?.Clear();
        _manager = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "enemyprefixes",
        Permission = "",
        Description = "Reload the config, list the prefixes, or count live prefixed monsters.",
        Usage = "/enemyprefixes reload | list | stats")]
    public void EnemyPrefixesCommand(CommandContext ctx)
    {
        NpcPrefixManager? manager = _manager;
        IPluginContext? context = _context;
        if (manager is null || context is null)
        {
            return;
        }

        if (!ctx.Sender.HasPermission(AdminPermission) && !ctx.Sender.HasPermission(ReloadPermission))
        {
            ctx.ReplyError("You do not have permission to use this command.");
            return;
        }

        string subcommand = ctx.ArgOrDefault(0).ToLowerInvariant();
        bool handled = subcommand switch
        {
            "reload" => HandleReload(ctx, context, manager),
            "list" => HandleList(ctx, manager),
            "stats" => HandleStats(ctx, manager),
            _ => false
        };

        if (!handled)
        {
            ctx.ReplyError("Usage: /enemyprefixes reload | list | stats (needs enemyprefixes.reload or enemyprefixes.admin).");
        }
    }

    private static bool HandleReload(CommandContext ctx, IPluginContext context, NpcPrefixManager manager)
    {
        if (!ctx.Sender.HasPermission(ReloadPermission))
        {
            return false;
        }

        CompiledConfig compiled = LoadCompiledConfig(context);
        manager.SetConfig(compiled);
        ctx.ReplySuccess($"EnemyPrefixes config reloaded: {compiled.Prefixes.Count} prefixes, {compiled.Warnings.Count} warnings (see the server console).");
        return true;
    }

    private static bool HandleList(CommandContext ctx, NpcPrefixManager manager)
    {
        if (!ctx.Sender.HasPermission(AdminPermission))
        {
            return false;
        }

        CompiledConfig compiled = manager.Config;
        foreach (CompiledPrefix prefix in compiled.Prefixes)
        {
            ctx.ReplyInfo($"{prefix.Name}: strength x{prefix.Strength:0.##}, speed x{prefix.Speed:0.##}");
        }

        ctx.ReplyInfo($"Spawn chance {compiled.Config.BaseChance:P0} (+{compiled.Config.HardmodeChanceBonus:P0} in hardmode).");
        return true;
    }

    private static bool HandleStats(CommandContext ctx, NpcPrefixManager manager)
    {
        if (!ctx.Sender.HasPermission(AdminPermission))
        {
            return false;
        }

        List<KeyValuePair<string, int>> stats = manager.Stats();
        if (stats.Count == 0)
        {
            ctx.ReplyInfo("No prefixed monsters are alive right now.");
            return true;
        }

        foreach (KeyValuePair<string, int> item in stats)
        {
            ctx.ReplyInfo($"{item.Key}: {item.Value}");
        }

        return true;
    }

    private void OnPlayerLeft(PlayerLeftEvent evt) =>
        _manager?.ClearPendingHurt(evt.PlayerIndex);

    private static CompiledConfig LoadCompiledConfig(IPluginContext context)
    {
        PrefixConfig raw;
        try
        {
            raw = context.LoadConfig<PrefixConfig>();
        }
        catch (Exception ex)
        {
            context.Logger.LogError(ex, "[EnemyPrefixes] Could not read config, using defaults.");
            raw = new PrefixConfig();
        }

        CompiledConfig compiled = CompiledConfig.Build(raw);
        foreach (string warning in compiled.Warnings)
        {
            context.Logger.LogWarning("[EnemyPrefixes] {Warning}", warning);
        }

        context.Logger.LogInformation(
            "[EnemyPrefixes] {Count} prefixes loaded, chance {Chance:P0}.",
            compiled.Prefixes.Count,
            compiled.Config.BaseChance);
        return compiled;
    }
}
