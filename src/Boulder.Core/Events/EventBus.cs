using System.Collections.Concurrent;
using System.Diagnostics;
using Boulder.Core.Profiler;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Events;

/// <summary>
/// Priority-ordered, owner-scoped, lock-free-dispatch typed event bus with per-plugin profiling,
/// mutation provenance attribution, conflict diagnostics, propagation control, and lazy-hook notifications.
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
    private long _totalPublished;
    private long _totalConflicts;

    private sealed class Subscription
    {
        public required string OwnerId { get; init; }
        public required EventPriority Priority { get; init; }
        public required long Sequence { get; init; }
        public required Delegate Handler { get; init; }
    }

    private sealed class SubscriptionList
    {
        public readonly object Sync = new();
        public volatile Subscription[] Snapshot = Array.Empty<Subscription>();
        public long PublishedCount;
        public long CancelledCount;
        public long ConflictCount;
    }

    private long _nextSequence;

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
    public long TotalEventsPublished => Volatile.Read(ref _totalPublished);
    public long TotalConflictsDetected => Volatile.Read(ref _totalConflicts);

    /// <inheritdoc />
    public event Action<Type, int>? SubscriptionCountChanged;

    /// <inheritdoc />
    public bool HasSubscribers<TEvent>() where TEvent : BoulderEvent =>
        _channels.TryGetValue(typeof(TEvent), out SubscriptionList? list) && list.Snapshot.Length > 0;

    /// <inheritdoc />
    public int GetSubscriptionCount(Type eventType)
    {
        if (_channels.TryGetValue(eventType, out SubscriptionList? list))
        {
            return list.Snapshot.Length;
        }

        return 0;
    }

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
        int newCount;
        lock (list.Sync)
        {
            var next = new List<Subscription>(list.Snapshot)
            {
                new Subscription
                {
                    OwnerId = ownerId,
                    Priority = priority,
                    Sequence = Interlocked.Increment(ref _nextSequence),
                    Handler = handler
                }
            };
            // Deterministic ordering: lower numeric EventPriority first, then registration sequence.
            next.Sort((a, b) =>
            {
                int cmp = a.Priority.CompareTo(b.Priority);
                return cmp != 0 ? cmp : a.Sequence.CompareTo(b.Sequence);
            });
            list.Snapshot = next.ToArray();
            newCount = list.Snapshot.Length;
        }

        NotifySubscriptionCountChanged(typeof(TEvent), newCount);
    }

    public int UnsubscribeOwner(string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return 0;
        }

        int totalRemoved = 0;
        foreach (KeyValuePair<Type, SubscriptionList> pair in _channels)
        {
            SubscriptionList list = pair.Value;
            int newCount = -1;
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
                    newCount = remaining.Length;
                }
            }

            if (newCount >= 0)
            {
                NotifySubscriptionCountChanged(pair.Key, newCount);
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
        if (subs.Length == 0)
        {
            return;
        }

        Interlocked.Increment(ref _totalPublished);
        Interlocked.Increment(ref list.PublishedCount);

        EventExecutionContext ctx = evt.Context;
        for (int i = 0; i < subs.Length; i++)
        {
            Subscription sub = subs[i];

            // When propagation is stopped, skip lower-priority handlers while still notifying Monitor observers.
            if (ctx.IsPropagationStopped && sub.Priority != EventPriority.Monitor)
            {
                continue;
            }

            ctx.SetActiveHandler(sub.OwnerId, sub.Priority);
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

        ctx.SetActiveHandler("host", EventPriority.Normal);

        if (evt is ICancellableEvent { IsCancelled: true })
        {
            Interlocked.Increment(ref list.CancelledCount);
        }

        int conflicts = ctx.Conflicts.Count;
        if (conflicts > 0)
        {
            Interlocked.Add(ref _totalConflicts, conflicts);
            Interlocked.Add(ref list.ConflictCount, conflicts);
            for (int c = 0; c < conflicts; c++)
            {
                EventConflict conflict = ctx.Conflicts[c];
                _logger.LogDebug(
                    "Event mutation conflict on {EventType}.{Field}: '{First}' set {FirstVal}, overwritten by '{Second}' with {SecondVal}.",
                    conflict.EventType, conflict.FieldName, conflict.FirstPluginId, conflict.FirstValue, conflict.OverwritingPluginId, conflict.OverwrittenValue);
            }
        }
    }

    /// <inheritdoc />
    public EventBusDiagnosticsSnapshot GetDiagnostics()
    {
        var channels = new List<EventChannelDiagnostic>(_channels.Count);
        int totalSubs = 0;

        foreach (KeyValuePair<Type, SubscriptionList> pair in _channels)
        {
            Subscription[] snap = pair.Value.Snapshot;
            totalSubs += snap.Length;
            string[] owners = snap.Select(s => s.OwnerId).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray();
            channels.Add(new EventChannelDiagnostic(
                pair.Key.Name,
                snap.Length,
                owners,
                Volatile.Read(ref pair.Value.PublishedCount),
                Volatile.Read(ref pair.Value.CancelledCount),
                Volatile.Read(ref pair.Value.ConflictCount)));
        }

        channels.Sort((a, b) => string.CompareOrdinal(a.EventType, b.EventType));

        return new EventBusDiagnosticsSnapshot(
            channels.Count(c => c.SubscriberCount > 0),
            totalSubs,
            TotalEventsPublished,
            TotalConflictsDetected,
            SlowHandlerWarnings,
            IsolatedExceptions,
            channels);
    }

    private void NotifySubscriptionCountChanged(Type eventType, int count)
    {
        Action<Type, int>? handlers = SubscriptionCountChanged;
        if (handlers is null)
        {
            return;
        }

        foreach (Action<Type, int> handler in handlers.GetInvocationList().Cast<Action<Type, int>>())
        {
            try
            {
                handler(eventType, count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "SubscriptionCountChanged observer threw for event type {EventType}.", eventType.Name);
            }
        }
    }
}
