using System.Diagnostics;

namespace Boulder.Protocol;

public sealed record PacketTelemetrySnapshot(
    long TotalInboundPackets,
    long TotalOutboundPackets,
    long TotalDroppedPackets,
    IReadOnlyDictionary<byte, long> InboundByPacketId,
    IReadOnlyDictionary<byte, long> DroppedByPacketId);

/// <summary>
/// Lock-free snapshot-array packet middleware pipeline with built-in telemetry.
/// </summary>
public sealed class PacketPipeline
{
    private readonly object _mutationLock = new();
    private volatile IPacketMiddleware[] _middlewares = Array.Empty<IPacketMiddleware>();

    private long _totalInbound;
    private long _totalOutbound;
    private long _totalDropped;
    private readonly long[] _inboundCounts = new long[256];
    private readonly long[] _droppedCounts = new long[256];

    private Action<string, double>? _timingSink;
    private Action<string, Exception>? _errorSink;
    private Action<string, double>? _slowHandlerSink;
    private double _slowHandlerThresholdMs = 10.0;

    public void SetTimingSink(Action<string, double>? sink) => _timingSink = sink;
    public void SetErrorSink(Action<string, Exception>? sink) => _errorSink = sink;
    public void SetSlowHandlerSink(Action<string, double>? sink, double thresholdMs = 10.0)
    {
        _slowHandlerSink = sink;
        _slowHandlerThresholdMs = Math.Max(0.1, thresholdMs);
    }

    public void Register(IPacketMiddleware middleware)
    {
        ArgumentNullException.ThrowIfNull(middleware);

        lock (_mutationLock)
        {
            var list = new List<IPacketMiddleware>(_middlewares) { middleware };
            list.Sort((a, b) => a.Priority.CompareTo(b.Priority));
            _middlewares = list.ToArray();
        }
    }

    public int UnregisterOwner(string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return 0;
        }

        lock (_mutationLock)
        {
            var current = _middlewares;
            var remaining = current
                .Where(m => !string.Equals(m.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            int removed = current.Length - remaining.Length;
            _middlewares = remaining;
            return removed;
        }
    }

    public int MiddlewareCount => _middlewares.Length;

    /// <summary>
    /// Executes all middlewares for a packet. Returns true if allowed, false if cancelled.
    /// </summary>
    public bool Execute(int clientId, PacketDirection direction, byte rawPacketId, ReadOnlySpan<byte> payload, out string? cancelReason)
    {
        if (direction == PacketDirection.Inbound)
        {
            Interlocked.Increment(ref _totalInbound);
            Interlocked.Increment(ref _inboundCounts[rawPacketId]);
        }
        else
        {
            Interlocked.Increment(ref _totalOutbound);
        }

        var context = new PacketContext(clientId, direction, rawPacketId, payload, Stopwatch.GetTimestamp());
        IPacketMiddleware[] chain = _middlewares;
        Action<string, double>? sink = _timingSink;
        Action<string, Exception>? errSink = _errorSink;
        Action<string, double>? slowSink = _slowHandlerSink;
        double slowThreshold = _slowHandlerThresholdMs;

        for (int i = 0; i < chain.Length; i++)
        {
            IPacketMiddleware mw = chain[i];
            long start = (sink is not null || slowSink is not null) ? Stopwatch.GetTimestamp() : 0;

            try
            {
                mw.Handle(ref context);
            }
            catch (Exception ex)
            {
                errSink?.Invoke(mw.OwnerId, ex);
            }

            if (start != 0)
            {
                double elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                sink?.Invoke(mw.OwnerId, elapsedMs);
                if (slowSink is not null && elapsedMs >= slowThreshold)
                {
                    slowSink(mw.OwnerId, elapsedMs);
                }
            }

            if (context.IsCancelled)
            {
                Interlocked.Increment(ref _totalDropped);
                Interlocked.Increment(ref _droppedCounts[rawPacketId]);
                cancelReason = context.CancelReason;
                return false;
            }
        }

        cancelReason = null;
        return true;
    }

    public PacketTelemetrySnapshot GetTelemetry()
    {
        var inbound = new Dictionary<byte, long>();
        var dropped = new Dictionary<byte, long>();

        for (int i = 0; i < 256; i++)
        {
            long inCount = Volatile.Read(ref _inboundCounts[i]);
            if (inCount > 0)
            {
                inbound[(byte)i] = inCount;
            }

            long dropCount = Volatile.Read(ref _droppedCounts[i]);
            if (dropCount > 0)
            {
                dropped[(byte)i] = dropCount;
            }
        }

        return new PacketTelemetrySnapshot(
            Volatile.Read(ref _totalInbound),
            Volatile.Read(ref _totalOutbound),
            Volatile.Read(ref _totalDropped),
            inbound,
            dropped);
    }
}
