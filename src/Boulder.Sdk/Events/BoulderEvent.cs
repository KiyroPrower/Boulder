namespace Boulder.Sdk.Events;

public abstract class BoulderEvent
{
    public DateTimeOffset TimestampUtc { get; } = DateTimeOffset.UtcNow;
}

public abstract class CancellableBoulderEvent : BoulderEvent
{
    public bool IsCancelled { get; private set; }
    public string? CancelReason { get; private set; }

    public void Cancel(string? reason = null)
    {
        IsCancelled = true;
        CancelReason = reason;
    }
}
