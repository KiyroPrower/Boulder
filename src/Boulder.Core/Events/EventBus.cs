using System.Collections.Concurrent;
using System.Diagnostics;
using Boulder.Core.Profiler;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Events;

/// <summary>
/// Priority-ordered, owner-scoped, lock-free-dispatch typed event bus with per-plugin profiling.
/// </summary>
public sealed class EventBus : IEventBus
{
    private readonly TickProfiler _profiler;
    private readonly ILogger<EventBus> _logger;
    private readonly ConcurrentDictionary<Type, SubscriptionList> _channels = new();
    private readonly ConcurrentDictionary<string, long> _lastSlowWarningTicks = new(StringComparer.OrdinalIgnoreCase);
    private double _slowHandlerThresholdMs = 10.0;
    private long _slowHandlerWarnings;
    private long _isolatedExceptions;

    private sealed class Subscription
    {
        public required string OwnerId { get; init; }
        public required EventPriority Priority { get; init; }
        public required Delegate Handler { get; init; }
    }

    private sealed class SubscriptionList
    {
        public readonly object Sync = new();
        public volatile Subscription[] Snapshot = Array.Empty<Subscription>();
    }

    public EventBus(TickProfiler profiler, ILogger<EventBus> logger, double slowHandlerThresholdMs = 10.0)
    {
        _profiler = profiler;
        _logger = logger;
        _slowHandlerThresholdMs = Math.Max(0.1, slowHandlerThresholdMs);
    }

    public double SlowHandlerThresholdMs
    {
        get => _slowHandlerThresholdMs;
        set => _slowHandlerThresholdMs = Math.Max(0.1, value);
    }

    public long SlowHandlerWarnings => Volatile.Read(ref _slowHandlerWarnings);
    public long IsolatedExceptions => Volatile.Read(ref _isolatedExceptions);

    public int GetSubscriptionCount<TEvent>(string? ownerId = null) where TEvent : BoulderEvent
    {
        if (!_channels.TryGetValue(typeof(TEvent), out SubscriptionList? list))
        {
            return 0;
        }

        Subscription[] snap = list.Snapshot;
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return snap.Length;
        }

        int count = 0;
        for (int i = 0; i < snap.Length; i++)
        {
            if (string.Equals(snap[i].OwnerId, ownerId, StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    public void Subscribe<TEvent>(string ownerId, Action<TEvent> handler, EventPriority priority = EventPriority.Normal)
        where TEvent : BoulderEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(handler);

        SubscriptionList list = _channels.GetOrAdd(typeof(TEvent), _ => new SubscriptionList());
        lock (list.Sync)
        {
            var next = new List<Subscription>(list.Snapshot)
            {
                new Subscription
                {
                    OwnerId = ownerId,
                    Priority = priority,
                    Handler = handler
                }
            };
            next.Sort((a, b) => a.Priority.CompareTo(b.Priority));
            list.Snapshot = next.ToArray();
        }
    }

    public int UnsubscribeOwner(string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return 0;
        }

        int totalRemoved = 0;
        foreach (SubscriptionList list in _channels.Values)
        {
            lock (list.Sync)
            {
                Subscription[] current = list.Snapshot;
                Subscription[] remaining = current
                    .Where(s => !string.Equals(s.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                int removed = current.Length - remaining.Length;
                if (removed > 0)
                {
                    list.Snapshot = remaining;
                    totalRemoved += removed;
                }
            }
        }

        return totalRemoved;
    }

    public void Publish<TEvent>(TEvent evt) where TEvent : BoulderEvent
    {
        if (!_channels.TryGetValue(typeof(TEvent), out SubscriptionList? list))
        {
            return;
        }

        Subscription[] subs = list.Snapshot;
        for (int i = 0; i < subs.Length; i++)
        {
            Subscription sub = subs[i];
            long start = Stopwatch.GetTimestamp();
            try
            {
                ((Action<TEvent>)sub.Handler)(evt);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _isolatedExceptions);
                _logger.LogError(ex, "Unhandled exception in event handler for {EventType} owned by '{OwnerId}'.", typeof(TEvent).Name, sub.OwnerId);
            }
            finally
            {
                double elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                _profiler.RecordSubsystem($"event:{sub.OwnerId}", elapsedMs);
                if (elapsedMs >= _slowHandlerThresholdMs)
                {
                    Interlocked.Increment(ref _slowHandlerWarnings);
                    long now = Stopwatch.GetTimestamp();
                    string key = $"{sub.OwnerId}:{typeof(TEvent).Name}";
                    long prev = _lastSlowWarningTicks.GetOrAdd(key, 0);
                    if (prev == 0 || Stopwatch.GetElapsedTime(prev, now).TotalSeconds >= 5.0)
                    {
                        _lastSlowWarningTicks[key] = now;
                        _logger.LogWarning(
                            "Slow plugin handler detected: '{OwnerId}' took {ElapsedMs:0.00}ms handling {EventType} (budget: {BudgetMs:0.0}ms).",
                            sub.OwnerId, elapsedMs, typeof(TEvent).Name, _slowHandlerThresholdMs);
                    }
                }
            }
        }
    }
}
