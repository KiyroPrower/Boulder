using Boulder.Engine.Api;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.HerbBloom;

public sealed class HerbBloomPlugin : BoulderPluginBase
{
    private readonly HerbBloomScanner _scanner = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private HerbBloomConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.herbbloom",
        "HerbBloom",
        new Version(1, 0, 0),
        "NotNow (不是现在)",
        "Makes all herbs bloom unconditionally (Shiverthorn-style), prevents un-blooming, and supports optional growth acceleration.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        LoadConfiguration(context);
        context.Subscribe<ServerTickEvent>(OnServerTick);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "HerbBloom v{Version} enabled: enabled={Enabled}, ignoreConditions={IgnoreConditions}, preventUnbloom={PreventUnbloom}, bloomImmature={BloomImmature}, growthMultiplier={Multiplier} (effectiveChance={Chance:P0}), scanInterval={Interval}s, engineAccess={HasEngine}.",
            Metadata.Version,
            _config.Enabled,
            _config.BloomIgnoreConditions,
            _config.PreventUnbloom,
            _config.BloomImmatureHerbs,
            _config.GrowthSpeedMultiplier,
            _config.EffectiveGrowthChancePerScan(),
            _config.ScanIntervalSeconds,
            _engine is not null);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _scanner.Reset();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "herbbloom",
        Permission = "herbbloom.admin",
        Description = "Shows HerbBloom status or reloads configuration with '/herbbloom reload'.",
        Usage = "/herbbloom [reload]")]
    public void HerbBloomCommand(CommandContext ctx)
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
                ctx.ReplySuccess(
                    $"[HerbBloom] Configuration reloaded (Enabled={_config.Enabled}, IgnoreConditions={_config.BloomIgnoreConditions}, PreventUnbloom={_config.PreventUnbloom}, GrowthMultiplier={_config.GrowthSpeedMultiplier}).");
            }
            catch (Exception ex)
            {
                context.Logger.LogError(ex, "[HerbBloom] Failed to reload configuration.");
                ctx.ReplyError("[HerbBloom] Failed to reload configuration.");
            }

            return;
        }

        ctx.ReplyInfo(
            $"[HerbBloom] Enabled: {_config.Enabled} | IgnoreConditions: {_config.BloomIgnoreConditions} | PreventUnbloom: {_config.PreventUnbloom} | Converted: {_scanner.TotalConverted} (Queued: {_scanner.PendingCount}). Use '/herbbloom reload' to reload.");
    }

    private void LoadConfiguration(IPluginContext context)
    {
        HerbBloomConfig loaded = context.LoadConfig<HerbBloomConfig>();
        loaded.Sanitize();
        _config = loaded;
    }

    private void OnServerTick(ServerTickEvent evt)
    {
        IBoulderEngineAccess? engine = _engine;
        IPluginContext? context = _context;
        if (engine is null || context is null || engine.GameInstance is null || Main.gameMenu)
        {
            return;
        }

        _scanner.Tick(engine, _config, context.Logger);
    }
}
