using System.Collections.Concurrent;
using System.Diagnostics;
using Boulder.Protocol;
using Boulder.Sdk.Models;

namespace Boulder.Core.Profiler;

/// <summary>
/// Microsecond-precision 60 TPS tick and per-subsystem/plugin profiler.
/// </summary>
public sealed class TickProfiler
{
    private const int RingSize = 3600; // 60 seconds at 60 TPS
    private readonly double[] _tickDurationsMs = new double[RingSize];
    private readonly long[] _tickTimestamps = new long[RingSize];
    private readonly object _ringLock = new();
    private readonly DateTimeOffset _startedAtUtc = DateTimeOffset.UtcNow;

    private int _ringCursor;
    private int _ringCount;
    private long _totalTicks;

    private readonly ConcurrentDictionary<string, SubsystemAccumulator> _subsystems =
        new(StringComparer.OrdinalIgnoreCase);

    private sealed class SubsystemAccumulator
    {
        public readonly object Sync = new();
        public long Invocations;
        public double TotalMs;
        public double MaxMs;
    }

    public void RecordTick(double durationMs)
    {
        long now = Stopwatch.GetTimestamp();
        lock (_ringLock)
        {
            _tickDurationsMs[_ringCursor] = durationMs;
            _tickTimestamps[_ringCursor] = now;
            _ringCursor = (_ringCursor + 1) % RingSize;
            if (_ringCount < RingSize)
            {
                _ringCount++;
            }

            _totalTicks++;
        }
    }

    public void RecordSubsystem(string ownerId, double elapsedMs)
    {
        SubsystemAccumulator acc = _subsystems.GetOrAdd(ownerId, _ => new SubsystemAccumulator());
        lock (acc.Sync)
        {
            acc.Invocations++;
            acc.TotalMs += elapsedMs;
            if (elapsedMs > acc.MaxMs)
            {
                acc.MaxMs = elapsedMs;
            }
        }
    }

    public void ResetSubsystemTimings() => _subsystems.Clear();

    public ServerMetricsSnapshot CreateSnapshot(int onlinePlayers, int maxPlayers, PacketTelemetrySnapshot packetTelemetry)
    {
        double avgMs = 0;
        double p50Ms = 0;
        double p95Ms = 0;
        double p99Ms = 0;
        double maxMs = 0;
        double tps = 60.0;
        long totalTicks;

        lock (_ringLock)
        {
            totalTicks = _totalTicks;
            if (_ringCount > 0)
            {
                double[] sample = new double[_ringCount];
                double sum = 0;
                for (int i = 0; i < _ringCount; i++)
                {
                    double v = _tickDurationsMs[i];
                    sample[i] = v;
                    sum += v;
                    if (v > maxMs)
                    {
                        maxMs = v;
                    }
                }

                avgMs = sum / _ringCount;
                Array.Sort(sample);
                int p50Idx = Math.Clamp((int)Math.Ceiling(_ringCount * 0.50) - 1, 0, _ringCount - 1);
                int p95Idx = Math.Clamp((int)Math.Ceiling(_ringCount * 0.95) - 1, 0, _ringCount - 1);
                int p99Idx = Math.Clamp((int)Math.Ceiling(_ringCount * 0.99) - 1, 0, _ringCount - 1);
                p50Ms = sample[p50Idx];
                p95Ms = sample[p95Idx];
                p99Ms = sample[p99Idx];

                if (_ringCount >= 2)
                {
                    int oldestIdx = _ringCount == RingSize ? _ringCursor : 0;
                    int newestIdx = (_ringCursor - 1 + RingSize) % RingSize;
                    double windowSeconds = Stopwatch.GetElapsedTime(_tickTimestamps[oldestIdx], _tickTimestamps[newestIdx]).TotalSeconds;
                    if (windowSeconds > 0.001)
                    {
                        tps = Math.Min(60.0, (_ringCount - 1) / windowSeconds);
                    }
                }
            }
        }

        var timings = new List<SubsystemTiming>(_subsystems.Count);
        foreach (var kvp in _subsystems)
        {
            lock (kvp.Value.Sync)
            {
                long count = kvp.Value.Invocations;
                double total = kvp.Value.TotalMs;
                timings.Add(new SubsystemTiming(
                    kvp.Key,
                    count,
                    total,
                    count > 0 ? total / count : 0,
                    kvp.Value.MaxMs));
            }
        }

        timings.Sort((a, b) => b.TotalMs.CompareTo(a.TotalMs));

        using Process proc = Process.GetCurrentProcess();
        double workingSetMb = proc.WorkingSet64 / (1024.0 * 1024.0);
        double gcHeapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);

        return new ServerMetricsSnapshot(
            Math.Round(tps, 2),
            Math.Round(avgMs, 3),
            Math.Round(p50Ms, 3),
            Math.Round(p95Ms, 3),
            Math.Round(p99Ms, 3),
            Math.Round(maxMs, 3),
            totalTicks,
            onlinePlayers,
            maxPlayers,
            Math.Round(workingSetMb, 2),
            Math.Round(gcHeapMb, 2),
            DateTimeOffset.UtcNow - _startedAtUtc,
            packetTelemetry.TotalInboundPackets,
            packetTelemetry.TotalDroppedPackets,
            timings);
    }
}
