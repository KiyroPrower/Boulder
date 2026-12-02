using System.Collections.Concurrent;
using System.Text.Json;
using Boulder.Engine.Api;
using Boulder.Hooking;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Boulder.Sdk.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.EventLab;

/// <summary>
/// Runs one validation suite against the real engine and writes machine-readable results, then stops the server.
/// Suite comes from BOULDER_LAB_SUITE; the output file from BOULDER_LAB_OUT.
/// </summary>
public sealed partial class LabPlugin : BoulderPluginBase
{
    private sealed class Tap
    {
        public readonly ConcurrentQueue<BoulderEvent> Seen = new();
        public volatile Action<BoulderEvent>? Act;
    }

    private readonly Dictionary<Type, Tap> _taps = new();
    private readonly List<object> _results = new();
    private readonly object _resultsSync = new();
    private IPluginContext _context = null!;
    private IBoulderEngineAccess _engine = null!;
    private IGameThreadDispatcher _dispatcher = null!;
    private IHookManager _hooks = null!;
    private string _suite = "events";
    private string _output = "lab-results.json";
    private long _tick;
    private int _port;
    private int _started;

    public override PluginMetadata Metadata { get; } =
        new("boulder.eventlab", "Boulder Event Lab", new Version(1, 0, 0), "Boulder Team");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetRequiredService<IBoulderEngineAccess>();
        _hooks = context.Services.GetRequiredService<IHookManager>();
        _dispatcher = context.Dispatcher!;
        _suite = Environment.GetEnvironmentVariable("BOULDER_LAB_SUITE") ?? "events";
        _output = Environment.GetEnvironmentVariable("BOULDER_LAB_OUT") ?? Path.Combine(context.DataDirectory, "results.json");
        _port = int.Parse(Environment.GetEnvironmentVariable("BOULDER_LAB_PORT") ?? "17791");

        if (_suite == "events")
        {
            TapEverything();
            ArrangeWorldGeneration();
        }

        if (_suite is "trace" or "events")
        {
            OTAPI.Hooks.MessageBuffer.GetData += TraceFirst; // Before any bridge handler exists.
            context.UsePacketMiddleware(new ArrivalCounter(this)); // Runs only for packets that reach Boulder.
        }

        context.Subscribe<ServerStartingEvent>(e => _port = e.Port, EventPriority.Monitor);
        context.Subscribe<ServerTickEvent>(tick =>
        {
            Interlocked.Increment(ref _tick);
            if (Interlocked.CompareExchange(ref _started, 1, 0) == 0)
            {
                _ = Task.Run(RunAsync);
            }
        }, EventPriority.Monitor);
        context.Subscribe<ServerStoppedEvent>(_ => FinishAfterShutdown(), EventPriority.Monitor);
        return ValueTask.CompletedTask;
    }

    private async Task RunAsync()
    {
        try
        {
            await Settle(60);
            switch (_suite)
            {
                case "events": await RunEventSuiteAsync(); break;
                case "examples": await RunExampleSuiteAsync(); break;
                case "hooks": await RunHookSuiteAsync(); break;
                case "bench": await RunBenchSuiteAsync(); break;
                case "trace": await RunTraceSuiteAsync(); break;
                case "werewolf": await RunWerewolfSuiteAsync(); break;
                default: Record("lab", "suite", false, $"unknown suite {_suite}"); break;
            }
        }
        catch (Exception ex)
        {
            Record("lab", "suite-crashed", false, ex.ToString());
        }

        Flush();
        _context.Logger.LogInformation("[LAB] SUITE_DONE {Suite}", _suite);
        _context.Server.RequestShutdown("Event lab finished.");
    }

    private void FinishAfterShutdown()
    {
        if (_suite == "events")
        {
            Record(nameof(ServerStoppingEvent), "observe", Count<ServerStoppingEvent>() == 1);
            Record(nameof(ServerStoppedEvent), "observe", true);
        }

        Flush();
        _context.Logger.LogInformation("[LAB] FINISHED");
    }

    // ---- results ----

    private void Record(string subject, string check, bool ok, string note = "")
    {
        lock (_resultsSync)
        {
            _results.Add(new { subject, check, ok, note });
        }

        if (ok)
        {
            _context.Logger.LogInformation("[LAB] PASS {Subject} {Check} {Note}", subject, check, note);
        }
        else
        {
            _context.Logger.LogError("[LAB] FAIL {Subject} {Check} {Note}", subject, check, note);
        }
    }

    private void Flush()
    {
        lock (_resultsSync)
        {
            File.WriteAllText(_output, JsonSerializer.Serialize(_results, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    private readonly ConcurrentDictionary<int, int> _arrived = new();

    private sealed class ArrivalCounter(LabPlugin lab) : Boulder.Protocol.IPacketMiddleware
    {
        public string OwnerId => "boulder.eventlab";
        public int Priority => int.MinValue;

        public void Handle(ref Boulder.Protocol.PacketContext context)
        {
            if (context.Direction == Boulder.Protocol.PacketDirection.Inbound)
            {
                lab._arrived.AddOrUpdate(context.RawPacketId, 1, (_, n) => n + 1);
            }
        }
    }

    private Dictionary<int, int> ConsumedSnapshot() =>
        _trace.ToDictionary(t => t.Key, t => t.Value.First - _arrived.GetValueOrDefault(t.Key));

    /// <summary>Packet ids that something before Boulder cancelled since the snapshot (empty in native mode).</summary>
    private string ConsumedSince(Dictionary<int, int> before)
    {
        string[] lost = ConsumedSnapshot().Select(c => (c.Key, Count: c.Value - before.GetValueOrDefault(c.Key)))
            .Where(c => c.Count > 0).Select(c => $"{c.Key}x{c.Count}").ToArray();
        return lost.Length == 0 ? "" : " consumedBeforeBoulder=" + string.Join(",", lost);
    }

    /// <summary>Runs one case in isolation: a failing or throwing case never stops the suite.</summary>
    private async Task Case(string subject, string check, Func<Task<(bool Ok, string Note)>> body)
    {
        string rejoined = await RejoinIfDropped();
        Dictionary<int, int> consumed = ConsumedSnapshot();
        try
        {
            (bool ok, string note) = await body();
            Record(subject, check, ok, (ok ? note : note + ConsumedSince(consumed)) + rejoined);
        }
        catch (Exception ex)
        {
            Record(subject, check, false, $"{ex.GetType().Name}: {ex.Message}{ConsumedSince(consumed)}");
        }
        finally
        {
            foreach (Tap tap in _taps.Values)
            {
                tap.Act = null;
            }
        }
    }

    private static (bool, string) Verdict(bool ok, string note = "") => (ok, note);

    private bool Bridged => _context.Server.HasLegacyBridge;

    /// <summary>An anti-cheat may kick a scripted client; later cases must not run against a missing player.</summary>
    private async Task<string> RejoinIfDropped()
    {
        if (_a is null || _b is null || _a.Slot < 0 || _b.Slot < 0 || !_botsExpected)
        {
            return "";
        }

        string note = "";
        for (int index = 0; index < 2; index++)
        {
            LabBot bot = index == 0 ? _a : _b;
            if (!bot.Closed && _context.Server.GetPlayer(bot.Slot) is not null)
            {
                continue;
            }

            bot.Dispose();
            await Settle(120);
            var fresh = new LabBot(bot.Name);
            bool ok = await fresh.JoinAsync(_port, Release);
            await Settle(60);
            if (index == 0)
            {
                _a = fresh;
            }
            else
            {
                _b = fresh;
            }

            note += $" [{bot.Name} was disconnected before this case; rejoined={ok}]";
        }

        return note;
    }

    /// <summary>Selects an item the way a real client would before using it: anti-cheats check the held item.</summary>
    private async Task Hold(int itemType, short stack = 1)
    {
        if (!Bridged)
        {
            return;
        }

        Slot(_a, 0, (short)itemType, stack);
        Move(_a, await Game(() => PlayerA.position), false, 0);
        await Settle(15);
    }

    private Task AntiSpamPause() => Bridged ? Task.Delay(6500) : Task.CompletedTask;

    // ---- taps ----

    private void Listen<T>() where T : BoulderEvent
    {
        var tap = new Tap();
        _taps[typeof(T)] = tap;
        _context.Subscribe<T>(e =>
        {
            if (tap.Seen.Count < 4000)
            {
                tap.Seen.Enqueue(e);
            }

            tap.Act?.Invoke(e);
        });
    }

    private int Count<T>() where T : BoulderEvent => _taps[typeof(T)].Seen.Count;

    private T[] All<T>() where T : BoulderEvent => _taps[typeof(T)].Seen.Cast<T>().ToArray();

    private void Clear<T>() where T : BoulderEvent
    {
        while (_taps[typeof(T)].Seen.TryDequeue(out _))
        {
        }
    }

    /// <summary>Installs the handler behaviour for the current case; cleared when the case ends.</summary>
    private void When<T>(Action<T> act) where T : BoulderEvent => _taps[typeof(T)].Act = e => act((T)e);

    /// <summary>Clears the channel, runs the trigger, and returns the first matching event or null.</summary>
    private async Task<T?> Fire<T>(Func<Task> trigger, Func<T, bool>? match = null, int timeoutMs = 2500) where T : BoulderEvent
    {
        Clear<T>();
        await trigger();
        await LabBot.WaitAsync(() => All<T>().Any(e => match is null || match(e)), timeoutMs);
        await Settle();
        return All<T>().FirstOrDefault(e => match is null || match(e));
    }

    // ---- engine access ----

    private Task Game(Action action) => _dispatcher.InvokeOnMainThreadAsync(action);

    private Task<T> Game<T>(Func<T> func) => _dispatcher.InvokeOnMainThreadAsync(func);

    private async Task Settle(int ticks = 8)
    {
        long target = Interlocked.Read(ref _tick) + ticks;
        await LabBot.WaitAsync(() => Interlocked.Read(ref _tick) >= target, 4000);
    }

    private sealed class LabSender(List<string> output) : ICommandSender
    {
        public string Name => "EventLab";
        public bool IsConsole => true;
        public string GroupName => "superadmin";
        public bool HasPermission(string permission) => true;
        public void SendMessage(string message, RgbaColor? color = null)
        {
            lock (output)
            {
                output.Add(message);
            }
        }
    }

    private async Task<string> Command(string text)
    {
        var output = new List<string>();
        await _context.Server.ExecuteCommandAsync(new LabSender(output), text);
        await Settle();
        lock (output)
        {
            return string.Join('\n', output);
        }
    }

    private static int Release => Main.curRelease;
}
