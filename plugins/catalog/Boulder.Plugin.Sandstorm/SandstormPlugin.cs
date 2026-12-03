using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;
using TerrariaSandstorm = Terraria.GameContent.Events.Sandstorm;

namespace Boulder.Plugin.Sandstorm;

public sealed class SandstormPlugin : BoulderPluginBase
{
    private const float MinimumSandstormWind = 0.6f;

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private SandstormConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.sandstorm",
        "Sandstorm",
        new Version(1, 0, 5, 1),
        "onusai, YuXue (羽学)",
        "Toggles Terraria sandstorms and configures wind speed targets and broadcasts via /sandstorm (/sd).");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();
        _config = context.LoadConfig<SandstormConfig>();
        context.SaveConfig(_config);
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
        "sandstorm",
        Aliases = ["sd"],
        Permission = "sandstorm.admin",
        Description = "Toggles the active sandstorm event, or reloads configuration with '/sandstorm reload'.",
        Usage = "/sandstorm [reload]")]
    public async ValueTask SandstormCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count > 0 && string.Equals(ctx.Args[0], "reload", StringComparison.OrdinalIgnoreCase))
        {
            ReloadConfiguration(context, ctx);
            return;
        }

        if (!_config.CommandEnabled)
        {
            ctx.ReplyWarning("The sandstorm command is currently disabled in configuration.");
            return;
        }

        if (_engine is null)
        {
            ctx.ReplyError("Terraria engine access is unavailable on this server.");
            return;
        }

        bool started = context.Dispatcher is not null
            ? await context.Dispatcher.InvokeOnMainThreadAsync(
                () => ToggleSandstormCore(context, _engine),
                ctx.CancellationToken).ConfigureAwait(false)
            : ToggleSandstormCore(context, _engine);
        string message = started ? "Sandstorm: Started" : "Sandstorm: Stopped";

        if (_config.BroadcastEnabled)
        {
            RgbaColor color = _config.GetBroadcastColor();
            context.Server.Broadcast(message, color);
        }
        else
        {
            ctx.ReplySuccess(message);
        }
    }

    private void ReloadConfiguration(IPluginContext context, CommandContext ctx)
    {
        _config = context.LoadConfig<SandstormConfig>();
        context.SaveConfig(_config);
        context.Logger.LogInformation("[Sandstorm] Configuration reloaded.");
        ctx.ReplySuccess("Sandstorm configuration reloaded.");
    }

    private bool ToggleSandstormCore(IPluginContext context, IBoulderEngineAccess engine)
    {
        bool started;
        if (TerrariaSandstorm.Happening)
        {
            TerrariaSandstorm.StopSandstorm();
            Main.windSpeedTarget = SandstormConfig.NormalizeWindSpeed(_config.StopWindSpeedTarget);
            started = false;
        }
        else
        {
            float targetWind = SandstormConfig.NormalizeWindSpeed(_config.StartWindSpeedTarget);
            Main.windSpeedTarget = targetWind;
            if (Math.Abs(Main.windSpeedCurrent) < MinimumSandstormWind)
            {
                Main.windSpeedCurrent = Math.Abs(targetWind) >= MinimumSandstormWind ? targetWind : 0.7f;
            }

            TerrariaSandstorm.StartSandstorm();
            started = true;
        }

        SyncWorldInfo(context, engine);
        return started;
    }

    private static void SyncWorldInfo(IPluginContext context, IBoulderEngineAccess engine)
    {
        if (context.PacketService is not null)
        {
            context.PacketService.SendNetMessage(PacketId.WorldInfo);
        }
        else
        {
            engine.SendNetMessage((int)PacketId.WorldInfo);
        }
    }
}
