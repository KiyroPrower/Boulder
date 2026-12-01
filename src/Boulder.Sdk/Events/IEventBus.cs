namespace Boulder.Sdk.Events;

/// <summary>
/// Diagnostic summary of a single event channel's subscriptions and conflict activity.
/// </summary>
public sealed record EventChannelDiagnostic(
    string EventType,
    int SubscriberCount,
    IReadOnlyList<string> Owners,
    long PublishedCount,
    long CancelledCount,
    long ConflictCount);

/// <summary>
/// Snapshot of overall <see cref="IEventBus"/> health and activity.
/// </summary>
public sealed record EventBusDiagnosticsSnapshot(
    int ActiveChannels,
    int TotalSubscriptions,
    long TotalEventsPublished,
    long TotalConflictsDetected,
    long SlowHandlerWarnings,
    long IsolatedExceptions,
    IReadOnlyList<EventChannelDiagnostic> Channels);

/// <summary>
/// Typed, priority-ordered, owner-scoped event bus for Boulder plugins and engine adapters.
/// </summary>
public interface IEventBus
{
    /// <summary>Subscribes a handler to events of type <typeparamref name="TEvent"/>.</summary>
    void Subscribe<TEvent>(string ownerId, Action<TEvent> handler, EventPriority priority = EventPriority.Normal)
        where TEvent : BoulderEvent;

    /// <summary>Unsubscribes all handlers owned by <paramref name="ownerId"/>.</summary>
    int UnsubscribeOwner(string ownerId);

    /// <summary>Publishes an event synchronously to all registered handlers in priority order.</summary>
    void Publish<TEvent>(TEvent evt) where TEvent : BoulderEvent;

    /// <summary>Returns true if at least one handler is subscribed to <typeparamref name="TEvent"/>.</summary>
    bool HasSubscribers<TEvent>() where TEvent : BoulderEvent => false;

    /// <summary>Returns the number of active subscribers for <paramref name="eventType"/>.</summary>
    int GetSubscriptionCount(Type eventType) => 0;

    /// <summary>Raised whenever a channel's subscriber count changes (enables lazy engine detours).</summary>
    event Action<Type, int>? SubscriptionCountChanged
    {
        add { }
        remove { }
    }

    /// <summary>Returns a diagnostic snapshot of event channels, conflicts, and exceptions.</summary>
    EventBusDiagnosticsSnapshot GetDiagnostics() =>
        new(0, 0, 0, 0, 0, 0, Array.Empty<EventChannelDiagnostic>());
}
