namespace Boulder.Sdk.Models;

public sealed record SubsystemTiming(
    string Name,
    long Invocations,
    double TotalMs,
    double AvgMs,
    double MaxMs);

public sealed record ServerMetricsSnapshot(
    double CurrentTps,
    double AverageTickMs,
    double P95TickMs,
    double MaxTickMs,
    long TotalTicks,
    int OnlinePlayers,
    int MaxPlayers,
    double WorkingSetMb,
    double GcHeapMb,
    TimeSpan Uptime,
    long TotalInboundPackets,
    long TotalDroppedPackets,
    IReadOnlyList<SubsystemTiming> SubsystemTimings);
