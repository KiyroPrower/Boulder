using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Boulder.SamplePlugin;

public sealed class GreetingService
{
    public int GreetingsSent { get; private set; }

    public string FormatWelcome(string playerName)
    {
        GreetingsSent++;
        return $"Welcome to Boulder, {playerName}! (Total greetings this load: {GreetingsSent})";
    }
}

public sealed class SamplePacketAuditor : IPacketMiddleware
{
    public string OwnerId => SamplePlugin.PluginId;
    public int Priority => 100;
    public long ObservedCount => Volatile.Read(ref _observedCount);
    private long _observedCount;

    public void Handle(ref PacketContext context)
    {
        Interlocked.Increment(ref _observedCount);
    }
}

public sealed class SamplePlugin : BoulderPluginBase
{
    public const string PluginId = "boulder.sample";

    private ILogger? _logger;

    public override PluginMetadata Metadata { get; } = new(
        PluginId,
        "Boulder Sample Plugin",
        new Version(0, 1, 0),
        "Boulder Team",
        "Demonstrates DI, attribute commands, typed events, packet middleware, and zero-restart hot-reload.");

    public override void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<GreetingService>();
        services.AddSingleton<SamplePacketAuditor>();
    }

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _logger = context.Logger;
        GreetingService greetings = context.Services.GetRequiredService<GreetingService>();
        SamplePacketAuditor auditor = context.Services.GetRequiredService<SamplePacketAuditor>();

        context.RegisterCommands(new SampleCommands(greetings, auditor));
        context.UsePacketMiddleware(auditor);
        context.Subscribe<PlayerJoinedEvent>(evt =>
        {
            evt.Player.SendMessage(greetings.FormatWelcome(evt.Player.Name), RgbaColor.Success);
        }, EventPriority.Normal);

        _logger.LogInformation("SamplePlugin enabled cleanly!");
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _logger?.LogInformation("SamplePlugin disabled cleanly!");
        return ValueTask.CompletedTask;
    }

    private sealed class SampleCommands
    {
        private readonly GreetingService _greetings;
        private readonly SamplePacketAuditor _auditor;

        public SampleCommands(GreetingService greetings, SamplePacketAuditor auditor)
        {
            _greetings = greetings;
            _auditor = auditor;
        }

        [Command("sample", Aliases = new[] { "hello" }, Description = "Shows sample plugin stats (hot-reloadable).", Usage = "/sample")]
        public void Sample(CommandContext ctx)
        {
            ctx.ReplySuccess($"Boulder SamplePlugin active! Greetings={_greetings.GreetingsSent}, AuditedPackets={_auditor.ObservedCount}");
        }
    }
}
