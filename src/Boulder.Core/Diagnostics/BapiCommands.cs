using Boulder.Core.Networking;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Diagnostics;
using Boulder.Sdk.Events;
using Boulder.Sdk.Extensibility;
using Boulder.Sdk.Models;

namespace Boulder.Core.Diagnostics;

/// <summary>The <c>/bapi</c> diagnostics command for API 2.0 hooks, events, providers, and capabilities.</summary>
public sealed class BapiCommands
{
    private const string Usage =
        "/bapi status | hooks [conflicts | inspect <method> | enable <id> | disable <id>] | plugins [id] | performance | capabilities | events";

    private readonly IBoulderServer _server;
    private readonly IEventBus _events;
    private readonly PluginManager _plugins;
    private readonly PacketService _packets;
    private readonly IExtensibilityRegistry _extensibility;
    private readonly TickProfiler _profiler;
    private readonly Func<IReadOnlyList<string>> _engineDetours;

    public BapiCommands(IBoulderServer server, IEventBus events, PluginManager plugins, PacketService packets,
        IExtensibilityRegistry extensibility, TickProfiler profiler, Func<IReadOnlyList<string>> engineDetours)
    {
        _server = server;
        _events = events;
        _plugins = plugins;
        _packets = packets;
        _extensibility = extensibility;
        _profiler = profiler;
        _engineDetours = engineDetours;
    }

    [Command("bapi", Permission = "boulder.admin.bapi", Description = "Boulder API 2.0 diagnostics.", Usage = Usage)]
    public void Execute(CommandContext ctx)
    {
        if (_server.HookDiagnostics is not { } hooks)
        {
            ctx.ReplyError("Boulder API 2.0 services are not available on this server.");
            return;
        }

        switch (ctx.ArgOrDefault(0, "status").ToLowerInvariant())
        {
            case "status": Status(ctx, hooks); break;
            case "hooks": Hooks(ctx, hooks); break;
            case "plugins": Plugins(ctx, hooks); break;
            case "performance": Performance(ctx, hooks); break;
            case "capabilities": Capabilities(ctx); break;
            case "events": Events(ctx); break;
            default: ctx.ReplyError("Usage: " + Usage); break;
        }
    }

    private void Status(CommandContext ctx, IHookDiagnosticsProvider hooks)
    {
        ApiRuntimeStatusSnapshot s = hooks.GetStatus();
        EventBusDiagnosticsSnapshot e = _events.GetDiagnostics();
        var p = _packets.GetDiagnostics();
        IReadOnlyList<string> detours = _engineDetours();

        ctx.Reply($"=== Boulder API {s.ApiVersion} ===", RgbaColor.Accent);
        ctx.ReplyInfo($"Plugin hooks: {s.ActiveHooks}/{s.TotalHooks} active, {s.FailedHooks} failed, {s.HighRiskHooks} high-risk, {s.DetectedConflicts} conflict record(s)");
        ctx.ReplyInfo($"Events: {e.TotalSubscriptions} subscription(s) on {e.ActiveChannels} channel(s), {e.TotalEventsPublished} published, {e.TotalConflictsDetected} mutation conflict(s)");
        ctx.ReplyInfo($"Packets: {p.RegisteredTypedHandlers} handler(s), {p.RegisteredFilters} filter(s), {p.PacketsModified} modified, {p.PacketsRejectedByValidation} rejected");
        ctx.ReplyInfo($"Providers: {_extensibility.GetAllRegistrations().Count} | Engine detours attached: {(detours.Count == 0 ? "none" : string.Join(", ", detours))}");
    }

    private static void Hooks(CommandContext ctx, IHookDiagnosticsProvider hooks)
    {
        string sub = ctx.ArgOrDefault(1).ToLowerInvariant();
        string target = ctx.JoinArgs(2);
        switch (sub)
        {
            case "":
                List(ctx, hooks.GetAllHooks());
                break;
            case "conflicts":
                IReadOnlyList<HookConflictInfo> conflicts = hooks.GetConflicts();
                ctx.Reply($"=== Hook conflicts ({conflicts.Count}) ===", RgbaColor.Accent);
                foreach (HookConflictInfo c in conflicts)
                {
                    ctx.ReplyWarning($"[{c.Severity}] {c.ConflictKind}: {c.Message}");
                }

                break;
            case "inspect" when target.Length > 0:
                List(ctx, hooks.InspectMethod(target));
                break;
            case "enable" or "disable" when target.Length > 0:
                if (hooks.TrySetHookEnabled(target, sub == "enable"))
                {
                    ctx.ReplySuccess($"Hook '{target}' {sub}d.");
                }
                else
                {
                    ctx.ReplyError($"No hook with id '{target}'.");
                }

                break;
            default:
                ctx.ReplyError("Usage: " + Usage);
                break;
        }
    }

    private static void List(CommandContext ctx, IReadOnlyList<HookRegistrationInfo> hooks)
    {
        ctx.Reply($"=== Hooks ({hooks.Count}) ===", RgbaColor.Accent);
        foreach (HookRegistrationInfo h in hooks)
        {
            ctx.ReplyInfo($"{h.HookId} [{h.Kind}, prio {h.Priority}{(h.IsActive ? "" : ", disabled")}{(h.IsHighRisk ? ", HIGH-RISK" : "")}] {h.TargetMethodSignature} calls={h.InvocationCount} errors={h.ExceptionCount}");
            if (h.LastError is not null)
            {
                ctx.ReplyWarning("  last error: " + h.LastError);
            }
        }
    }

    private void Plugins(CommandContext ctx, IHookDiagnosticsProvider hooks)
    {
        string id = ctx.ArgOrDefault(1);
        var loaded = _plugins.GetLoadedPlugins()
            .Where(p => id.Length == 0 || p.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (loaded.Length == 0)
        {
            ctx.ReplyError(id.Length == 0 ? "No plugins are loaded." : $"Plugin '{id}' is not loaded.");
            return;
        }

        EventBusDiagnosticsSnapshot events = _events.GetDiagnostics();
        foreach (LoadedPluginInfo p in loaded)
        {
            IReadOnlyList<HookRegistrationInfo> owned = hooks.GetHooksForOwner(p.Id);
            string[] channels = events.Channels
                .Where(c => c.Owners.Contains(p.Id, StringComparer.OrdinalIgnoreCase))
                .Select(c => c.EventType).ToArray();
            ctx.ReplyInfo($"{p.Id} v{p.Version}: {owned.Count} hook(s), {_extensibility.GetOwnerProviderCount(p.Id)} provider(s), {channels.Length} event channel(s)");
            if (id.Length > 0)
            {
                if (channels.Length > 0)
                {
                    ctx.ReplyInfo("  events: " + string.Join(", ", channels));
                }

                foreach (HookRegistrationInfo h in owned)
                {
                    ctx.ReplyInfo($"  hook {h.HookId}: {h.TargetMethodSignature}");
                }
            }
        }
    }

    private void Performance(CommandContext ctx, IHookDiagnosticsProvider hooks)
    {
        ctx.Reply("=== Slowest plugin hooks ===", RgbaColor.Accent);
        foreach (HookPerformanceInfo h in hooks.GetSlowestHooks(5))
        {
            ctx.ReplyInfo($"{h.HookId}: calls={h.Invocations} avg={h.AverageMs:0.000}ms max={h.MaxMs:0.00}ms errors={h.Exceptions}");
        }

        ctx.Reply("=== Costliest subsystems (events, middleware) ===", RgbaColor.Accent);
        foreach (SubsystemTiming t in _server.GetMetricsSnapshot().SubsystemTimings.Take(8))
        {
            ctx.ReplyInfo($"{t.Name}: calls={t.Invocations} total={t.TotalMs:0.0}ms avg={t.AvgMs:0.000}ms max={t.MaxMs:0.00}ms");
        }

        EventBusDiagnosticsSnapshot e = _events.GetDiagnostics();
        ctx.ReplyInfo($"Slow handler warnings: {e.SlowHandlerWarnings} | isolated exceptions: {e.IsolatedExceptions}");
    }

    private void Capabilities(CommandContext ctx)
    {
        if (_server.Capabilities is not { } capabilities)
        {
            ctx.ReplyError("No capability registry.");
            return;
        }

        var v = capabilities.Version;
        ctx.Reply($"Boulder {v.BoulderVersion} | API {v.BoulderApiVersion} | Terraria {v.TerrariaVersion} (release {v.TerrariaReleaseNumber}) | OTAPI {v.OtapiVersion} | .NET {v.DotNetVersion} | tiles {v.TileStorageProvider}", RgbaColor.Accent);
        foreach (string capability in capabilities.SupportedCapabilities.OrderBy(c => c, StringComparer.Ordinal))
        {
            ctx.ReplyInfo("  " + capability);
        }
    }

    private void Events(CommandContext ctx)
    {
        foreach (EventChannelDiagnostic c in _events.GetDiagnostics().Channels.Where(c => c.SubscriberCount > 0))
        {
            ctx.ReplyInfo($"{c.EventType}: {c.SubscriberCount} sub(s) [{string.Join(", ", c.Owners)}] published={c.PublishedCount} cancelled={c.CancelledCount} conflicts={c.ConflictCount}");
        }
    }
}
