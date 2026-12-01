using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Extensions.Logging;

namespace Boulder.WelcomePlugin;

public sealed class WelcomeConfig
{
    public string MessageTemplate { get; set; } = "Welcome to Boulder, {player}! (Server join #{joins})";
}

/// <summary>
/// Public service exposed via IPluginContext.ExposeService so other plugins can query or customize welcomes.
/// </summary>
public interface IWelcomeService
{
    Task<long> GetTotalJoinsAsync(CancellationToken ct = default);
    string FormatGreeting(string playerName, long joinNumber);
}

public sealed class WelcomePlugin : BoulderPluginBase, IWelcomeService
{
    public const string PluginId = "boulder.official.welcome";
    private const string TotalJoinsKey = "total_joins";

    private IPluginContext? _ctx;
    private WelcomeConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        PluginId,
        "Boulder Welcome",
        new Version(1, 0, 0),
        "Boulder Team",
        "Official welcome & persistent join-counter plugin built exclusively on Boulder.Sdk.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _ctx = context;
        _config = context.LoadConfig<WelcomeConfig>();

        context.ExposeService<IWelcomeService>(this);
        context.RegisterCommands(this);
        context.Subscribe<PlayerJoinedEvent>(evt => _ = HandleJoinAsync(evt.Player), EventPriority.Normal);

        context.Logger.LogInformation("Boulder.WelcomePlugin enabled (service IWelcomeService exposed).");
        return ValueTask.CompletedTask;
    }

    public async Task<long> GetTotalJoinsAsync(CancellationToken ct = default)
    {
        if (_ctx is null) return 0;
        return await _ctx.Storage.GetAsync<long>(TotalJoinsKey, ct).ConfigureAwait(false);
    }

    public string FormatGreeting(string playerName, long joinNumber) =>
        _config.MessageTemplate
            .Replace("{player}", playerName, StringComparison.OrdinalIgnoreCase)
            .Replace("{joins}", joinNumber.ToString(), StringComparison.OrdinalIgnoreCase);

    private async Task HandleJoinAsync(IBoulderPlayer player)
    {
        if (_ctx is null) return;
        try
        {
            long next = await GetTotalJoinsAsync().ConfigureAwait(false) + 1;
            await _ctx.Storage.SetAsync(TotalJoinsKey, next).ConfigureAwait(false);
            player.SendMessage(FormatGreeting(player.Name, next), RgbaColor.Success);
        }
        catch (Exception ex)
        {
            _ctx.Logger.LogWarning(ex, "Failed to update persistent join count.");
        }
    }

    [Command("welcome", Description = "Shows welcome greeting stats from Boulder.WelcomePlugin.", Usage = "/welcome")]
    public async ValueTask WelcomeCommandAsync(CommandContext ctx)
    {
        long total = await GetTotalJoinsAsync(ctx.CancellationToken).ConfigureAwait(false);
        ctx.ReplySuccess(FormatGreeting(ctx.Sender.Name, total));
    }
}
