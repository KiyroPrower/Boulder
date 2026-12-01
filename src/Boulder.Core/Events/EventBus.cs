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

    public EventBus(TickProfiler profiler, ILogger<EventBus> logger)
    {
        _profiler = profiler;
        _logger = logger;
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
                _logger.LogError(ex, "Unhandled exception in event handler for {EventType} owned by '{OwnerId}'.", typeof(TEvent).Name, sub.OwnerId);
            }
            finally
            {
                double elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                _profiler.RecordSubsystem($"event:{sub.OwnerId}", elapsedMs);
            }
        }
    }
}
