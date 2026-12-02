using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging;

namespace Boulder.AcceptanceRecorder;

/// <summary>
/// Manual acceptance with a real Terraria client: records every Boulder event to a JSON-lines file, grouped by
/// the checklist step the tester announces, and lets the tester cancel or alter any event from the in-game chat
/// to see whether it really changes the game. Install only on a disposable test server: the command has no
/// permission requirement.
/// </summary>
public sealed class AcceptanceRecorderPlugin : BoulderPluginBase
{
    // Recorded once per step and then only counted.
    private static readonly HashSet<string> Noisy = new(StringComparer.Ordinal)
    {
        "ServerTickEvent", "PacketReceivedEvent", "PacketSendingEvent", "PacketSentEvent", "PlayerMoveEvent",
        "NpcAiUpdateEvent", "ProjectileUpdateEvent", "NpcTargetChangeEvent", "ProjectileCollisionEvent"
    };

    private sealed class StepSummary
    {
        public string Name { get; init; } = "";
        public ConcurrentDictionary<string, int> EventCounts { get; } = new(StringComparer.Ordinal);
        public ConcurrentQueue<string> AppliedActions { get; } = new();
    }

    private readonly ConcurrentDictionary<string, int> _counts = new();
    private readonly ConcurrentDictionary<string, bool> _cancel = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (string Property, string Value)> _changes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<StepSummary> _steps = new();
    private readonly object _write = new();
    private Type[] _types = Array.Empty<Type>();
    private string _logPath = "";
    private string _dataDir = "";
    private string _step = "startup";
    private StepSummary _currentStep = new() { Name = "startup" };

    public override PluginMetadata Metadata { get; } =
        new("boulder.acceptance", "Boulder Acceptance Recorder", new Version(1, 0, 0), "Boulder Team");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _dataDir = context.DataDirectory;
        _logPath = Path.Combine(context.DataDirectory, $"acceptance-{DateTime.Now:yyyyMMdd-HHmmss}.jsonl");
        _steps.Add(_currentStep);
        _types = typeof(BoulderEvent).Assembly.GetExportedTypes()
            .Where(t => !t.IsAbstract && typeof(BoulderEvent).IsAssignableFrom(t) && t.GetCustomAttribute<ObsoleteAttribute>() is null)
            .ToArray();

        MethodInfo listen = GetType().GetMethod(nameof(Listen), BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (Type type in _types)
        {
            // World generation events are not part of a client acceptance run and attach heavy hooks.
            if (!type.Name.StartsWith("WorldGeneration", StringComparison.Ordinal))
            {
                listen.MakeGenericMethod(type).Invoke(this, new object[] { context });
            }
        }

        context.RegisterCommands(this);
        context.Logger.LogInformation("[ACCEPT] Recording to {Path}", _logPath);
        return ValueTask.CompletedTask;
    }

    private void Listen<T>(IPluginContext context) where T : BoulderEvent
    {
        string name = typeof(T).Name;
        context.Subscribe<T>(evt =>
        {
            int count = _counts.AddOrUpdate(name, 1, (_, n) => n + 1);
            _currentStep.EventCounts.AddOrUpdate(name, 1, (_, n) => n + 1);
            string action = "";
            if (_changes.TryGetValue(name, out (string Property, string Value) change))
            {
                action = Apply(evt, change.Property, change.Value);
            }

            if (_cancel.ContainsKey(name) && evt is ICancellableEvent cancellable)
            {
                cancellable.Cancel("acceptance test");
                action += " cancelled";
            }

            string trimmedAction = action.Trim();
            string[] mutations = evt.Mutations.Count == 0
                ? Array.Empty<string>()
                : evt.Mutations.Select(m => $"{m.FieldName}:{m.PreviousValue}->{m.NewValue}").ToArray();
            bool isCancelled = evt is ICancellableEvent { IsCancelled: true };

            if (trimmedAction.Length > 0 && _currentStep.AppliedActions.Count < 32)
            {
                _currentStep.AppliedActions.Enqueue($"{name}: {trimmedAction} (cancelled={isCancelled}, mutations=[{string.Join(", ", mutations)}])");
            }

            if (!Noisy.Contains(name) || count == 1 || trimmedAction.Length > 0 && count <= 3)
            {
                Write(new
                {
                    time = DateTime.Now.ToString("HH:mm:ss.fff"),
                    step = _step,
                    evt = name,
                    action = trimmedAction,
                    cancelled = isCancelled,
                    mutations,
                    data = Describe(evt)
                });
            }
        }, EventPriority.Normal);
    }

    private static string Apply(object evt, string property, string text)
    {
        PropertyInfo? target = evt.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (target?.SetMethod is not { IsPublic: true })
        {
            return $" '{property}' is not settable";
        }

        try
        {
            target.SetValue(evt, Convert.ChangeType(text, target.PropertyType, CultureInfo.InvariantCulture));
            return $" set {target.Name}={text}";
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            return $" could not set {target.Name}: {ex.Message}";
        }
    }

    private static Dictionary<string, string> Describe(object evt)
    {
        var data = new Dictionary<string, string>();
        foreach (PropertyInfo property in evt.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            object? value = property.GetValue(evt);
            data[property.Name] = value switch
            {
                null => "null",
                IBoulderPlayer player => $"{player.Name}#{player.Index}",
                byte[] bytes => $"{bytes.Length} bytes",
                ReadOnlyMemory<byte> memory => $"{memory.Length} bytes",
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
            };
        }

        return data;
    }

    private void Write(object entry)
    {
        lock (_write)
        {
            File.AppendAllText(_logPath, JsonSerializer.Serialize(entry) + Environment.NewLine);
        }
    }

    private string WriteMarkdownReport()
    {
        string reportPath = Path.Combine(_dataDir, $"acceptance-report-{DateTime.Now:yyyyMMdd-HHmmss}.md");
        var sb = new StringBuilder();
        sb.AppendLine("# Boulder API 2.0 — Recorded Client Acceptance Session");
        sb.AppendLine();
        sb.AppendLine($"- **Generated:** {DateTimeOffset.Now:O}");
        sb.AppendLine($"- **JSONL Log:** `{Path.GetFileName(_logPath)}`");
        sb.AppendLine();
        sb.AppendLine("| Step | Events Observed (excluding tick/raw packet noise) | Applied Overrides / Mutations |");
        sb.AppendLine("| :--- | :--- | :--- |");

        StepSummary[] snapshot;
        lock (_write)
        {
            snapshot = _steps.ToArray();
        }

        foreach (StepSummary s in snapshot)
        {
            string eventsText = string.Join(", ", s.EventCounts
                .Where(c => c.Key is not ("ServerTickEvent" or "PacketSendingEvent" or "PacketSentEvent" or "PacketReceivedEvent"))
                .OrderBy(c => c.Key)
                .Select(c => $"`{c.Key}` ({c.Value})"));
            if (string.IsNullOrEmpty(eventsText))
            {
                eventsText = "*(none)*";
            }

            string actionsText = s.AppliedActions.IsEmpty
                ? "*(none)*"
                : string.Join("; ", s.AppliedActions.Take(8));
            sb.AppendLine($"| `{s.Name}` | {eventsText} | {actionsText} |");
        }

        File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
        return reportPath;
    }

    private Type? FindEvent(string name) => _types.FirstOrDefault(t =>
        t.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || t.Name.Equals(name + "Event", StringComparison.OrdinalIgnoreCase));

    [Command("accept", Description = "Acceptance recorder: step <name> | counts | cancel <event> | set <event> <property> <value> | reset | report",
        Usage = "/accept step <name> | counts | cancel <event> | set <event> <property> <value> | reset | report")]
    public void Accept(CommandContext ctx)
    {
        switch (ctx.ArgOrDefault(0).ToLowerInvariant())
        {
            case "step":
                _step = ctx.JoinArgs(1);
                if (string.IsNullOrWhiteSpace(_step))
                {
                    ctx.ReplyError("Provide a step name, e.g. '/accept step 3-movement'.");
                    return;
                }

                _counts.Clear();
                _cancel.Clear();
                _changes.Clear();
                var next = new StepSummary { Name = _step };
                lock (_write)
                {
                    _steps.Add(next);
                    _currentStep = next;
                }

                Write(new { time = DateTime.Now.ToString("HH:mm:ss.fff"), step = _step, evt = "(step started)" });
                ctx.ReplySuccess($"Step '{_step}'. Counters and overrides cleared.");
                break;
            case "counts":
                foreach (var pair in _counts.Where(c => c.Key is not ("ServerTickEvent" or "PacketSendingEvent" or "PacketSentEvent" or "PacketReceivedEvent")).OrderBy(c => c.Key))
                {
                    ctx.ReplyInfo($"{pair.Key}: {pair.Value}");
                }

                Write(new { time = DateTime.Now.ToString("HH:mm:ss.fff"), step = _step, evt = "(counts)", data = _counts.OrderBy(c => c.Key).ToDictionary(c => c.Key, c => c.Value.ToString()) });
                break;
            case "cancel" when FindEvent(ctx.ArgOrDefault(1)) is { } type:
                if (!typeof(ICancellableEvent).IsAssignableFrom(type))
                {
                    ctx.ReplyError($"{type.Name} is a notification: it cannot be cancelled.");
                    break;
                }

                _cancel[type.Name] = true;
                ctx.ReplySuccess($"Now cancelling {type.Name} until the next step or reset.");
                break;
            case "set" when FindEvent(ctx.ArgOrDefault(1)) is { } type && ctx.Args.Count >= 4:
                _changes[type.Name] = (ctx.ArgOrDefault(2), ctx.JoinArgs(3));
                ctx.ReplySuccess($"Now setting {type.Name}.{ctx.ArgOrDefault(2)} = {ctx.JoinArgs(3)}.");
                break;
            case "reset":
                _cancel.Clear();
                _changes.Clear();
                ctx.ReplySuccess("Overrides cleared.");
                break;
            case "report":
                string path = WriteMarkdownReport();
                ctx.ReplySuccess($"Acceptance Markdown report written to: {path}");
                break;
            default:
                ctx.ReplyError("Usage: /accept step <name> | counts | cancel <event> | set <event> <property> <value> | reset | report");
                break;
        }
    }
}
