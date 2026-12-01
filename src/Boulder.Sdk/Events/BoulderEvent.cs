namespace Boulder.Sdk.Events;

/// <summary>
/// Contract implemented by events whose underlying engine operation can be cancelled by plugins.
/// </summary>
public interface ICancellableEvent
{
    /// <summary>Gets whether any handler cancelled this event.</summary>
    bool IsCancelled { get; }

    /// <summary>Gets the optional reason provided when the event was cancelled.</summary>
    string? CancelReason { get; }

    /// <summary>Gets the identifier of the plugin or subsystem that cancelled this event, if attributed.</summary>
    string? CancelledBy { get; }

    /// <summary>Cancels the underlying engine operation.</summary>
    void Cancel();

    /// <summary>Cancels the underlying engine operation with an optional diagnostic reason.</summary>
    void Cancel(string? reason);
}

/// <summary>
/// Records an explicit field mutation performed by a plugin on a modifiable event.
/// </summary>
/// <param name="FieldName">Name of the mutated event field.</param>
/// <param name="PreviousValue">Value prior to this mutation.</param>
/// <param name="NewValue">Value assigned by the plugin.</param>
/// <param name="PluginId">Identifier of the plugin or subsystem active during mutation.</param>
/// <param name="Priority">Execution priority of the mutating handler.</param>
/// <param name="TimestampUtc">UTC timestamp when the mutation was recorded.</param>
public sealed record EventMutation(
    string FieldName,
    object? PreviousValue,
    object? NewValue,
    string PluginId,
    EventPriority Priority,
    DateTimeOffset TimestampUtc);

/// <summary>
/// Records a mutation conflict detected when two distinct plugins modify the same field of an event.
/// </summary>
/// <param name="EventType">Short name of the event type.</param>
/// <param name="FieldName">Name of the contested field.</param>
/// <param name="FirstPluginId">First plugin that modified the field.</param>
/// <param name="OverwritingPluginId">Subsequent plugin that overwrote the field.</param>
/// <param name="FirstValue">Value set by the first plugin.</param>
/// <param name="OverwrittenValue">Value set by the overwriting plugin.</param>
public sealed record EventConflict(
    string EventType,
    string FieldName,
    string FirstPluginId,
    string OverwritingPluginId,
    object? FirstValue,
    object? OverwrittenValue);

/// <summary>
/// Contract for events exposing explicit mutation provenance and cross-plugin conflict telemetry.
/// </summary>
public interface IModifiableEvent
{
    /// <summary>Ordered history of all explicit field mutations performed on this event.</summary>
    IReadOnlyList<EventMutation> Mutations { get; }

    /// <summary>Conflicts observed when multiple plugins mutated the same field.</summary>
    IReadOnlyList<EventConflict> Conflicts { get; }
}

/// <summary>
/// Execution context attached to every <see cref="BoulderEvent"/> providing handler attribution,
/// propagation control, mutation audit trail, and conflict diagnostics.
/// </summary>
public sealed class EventExecutionContext
{
    private readonly string _eventTypeName;
    private List<EventMutation>? _mutations;
    private List<EventConflict>? _conflicts;
    private Dictionary<string, (string PluginId, object? Value)>? _firstWriterByField;

    /// <summary>Initializes a new event execution context.</summary>
    public EventExecutionContext(string eventTypeName, bool isMainThread = true, bool isAsyncSafe = false)
    {
        _eventTypeName = eventTypeName;
        IsMainThread = isMainThread;
        IsAsyncSafe = isAsyncSafe;
    }

    /// <summary>Gets whether this event is dispatched on Terraria's main game loop thread.</summary>
    public bool IsMainThread { get; }

    /// <summary>Gets whether handlers may safely interact with this event off the main thread.</summary>
    public bool IsAsyncSafe { get; }

    /// <summary>Gets the owner ID of the handler currently executing, or <c>"host"</c> outside dispatch.</summary>
    public string CurrentOwnerId { get; private set; } = "host";

    /// <summary>Gets the priority of the handler currently executing.</summary>
    public EventPriority CurrentPriority { get; private set; } = EventPriority.Normal;

    /// <summary>Gets whether propagation to lower-priority non-monitor handlers has been stopped.</summary>
    public bool IsPropagationStopped { get; private set; }

    /// <summary>Gets the plugin ID that stopped propagation, if any.</summary>
    public string? PropagationStoppedBy { get; private set; }

    /// <summary>Ordered audit log of all mutations recorded on this event.</summary>
    public IReadOnlyList<EventMutation> Mutations =>
        _mutations is null ? Array.Empty<EventMutation>() : _mutations;

    /// <summary>List of conflicts where multiple distinct plugins mutated the same field.</summary>
    public IReadOnlyList<EventConflict> Conflicts =>
        _conflicts is null ? Array.Empty<EventConflict>() : _conflicts;

    /// <summary>
    /// Stops event propagation to subsequent non-<see cref="EventPriority.Monitor"/> handlers.
    /// Monitor handlers still observe the final state for logging and auditing.
    /// </summary>
    public void StopPropagation()
    {
        if (!IsPropagationStopped)
        {
            IsPropagationStopped = true;
            PropagationStoppedBy = CurrentOwnerId;
        }
    }

    /// <summary>
    /// Records an explicit field mutation, automatically detecting cross-plugin write conflicts.
    /// </summary>
    public void RecordMutation(string fieldName, object? previousValue, object? newValue)
    {
        if (Equals(previousValue, newValue))
        {
            return;
        }

        _mutations ??= new List<EventMutation>(2);
        _mutations.Add(new EventMutation(
            fieldName,
            previousValue,
            newValue,
            CurrentOwnerId,
            CurrentPriority,
            DateTimeOffset.UtcNow));

        _firstWriterByField ??= new Dictionary<string, (string, object?)>(StringComparer.Ordinal);
        if (_firstWriterByField.TryGetValue(fieldName, out (string PluginId, object? Value) first))
        {
            if (!string.Equals(first.PluginId, CurrentOwnerId, StringComparison.OrdinalIgnoreCase))
            {
                _conflicts ??= new List<EventConflict>(1);
                _conflicts.Add(new EventConflict(
                    _eventTypeName,
                    fieldName,
                    first.PluginId,
                    CurrentOwnerId,
                    first.Value,
                    newValue));
            }
        }
        else
        {
            _firstWriterByField[fieldName] = (CurrentOwnerId, newValue);
        }
    }

    /// <summary>Updates the currently active handler scope (invoked by the EventBus during dispatch).</summary>
    public void SetActiveHandler(string ownerId, EventPriority priority)
    {
        CurrentOwnerId = ownerId;
        CurrentPriority = priority;
    }
}

/// <summary>
/// Base class for all typed Boulder events.
/// </summary>
public abstract class BoulderEvent : IModifiableEvent
{
    private EventExecutionContext? _context;

    /// <summary>UTC timestamp when the event instance was created.</summary>
    public DateTimeOffset TimestampUtc { get; } = DateTimeOffset.UtcNow;

    /// <summary>Whether this event is guaranteed to fire on the main Terraria game loop thread.</summary>
    public virtual bool ExecutesOnMainThread => true;

    /// <summary>Whether this event may fire or be handled asynchronously off the main thread.</summary>
    public virtual bool IsAsyncSafe => false;

    /// <summary>
    /// Execution context tracking plugin attribution, propagation control, mutations, and conflicts.
    /// Lazily allocated on first access to keep unsubscribed/non-mutated events allocation-minimal.
    /// </summary>
    public EventExecutionContext Context =>
        _context ??= new EventExecutionContext(GetType().Name, ExecutesOnMainThread, IsAsyncSafe);

    /// <summary>Returns true if a context has already been instantiated for this event.</summary>
    public bool HasContext => _context is not null;

    /// <inheritdoc />
    public IReadOnlyList<EventMutation> Mutations =>
        _context is null ? Array.Empty<EventMutation>() : _context.Mutations;

    /// <inheritdoc />
    public IReadOnlyList<EventConflict> Conflicts =>
        _context is null ? Array.Empty<EventConflict>() : _context.Conflicts;

    /// <summary>Helper for subclasses to assign mutable properties while recording mutation provenance.</summary>
    protected void SetMutated<T>(ref T field, T value, string fieldName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        T old = field;
        field = value;
        Context.RecordMutation(fieldName, old, value);
    }
}

/// <summary>
/// Base class for events that plugins can cancel to prevent the underlying engine action.
/// </summary>
public abstract class CancellableBoulderEvent : BoulderEvent, ICancellableEvent
{
    /// <inheritdoc />
    public bool IsCancelled { get; private set; }

    /// <inheritdoc />
    public string? CancelReason { get; private set; }

    /// <inheritdoc />
    public string? CancelledBy { get; private set; }

    /// <inheritdoc />
    public void Cancel() => Cancel(null);

    /// <inheritdoc />
    public void Cancel(string? reason = null)
    {
        bool wasCancelled = IsCancelled;
        IsCancelled = true;
        CancelReason = reason;
        CancelledBy ??= HasContext ? Context.CurrentOwnerId : "host";
        if (!wasCancelled)
        {
            Context.RecordMutation(nameof(IsCancelled), false, true);
        }
    }
}
