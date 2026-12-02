using System.Diagnostics;

namespace Boulder.Benchmarking;

internal sealed record Measurement(
    string Group, string Name, int Rounds, int OperationsPerRound,
    double MeanNs, double MedianNs, double StdDevNs, double MinNs, double MaxNs, double BytesPerOperation);

/// <summary>
/// Repeated timing: warm-up rounds are discarded (tiered JIT), then every round times a batch and the
/// per-operation figures are summarised across rounds. Shared by the console and the in-engine benchmarks.
/// </summary>
internal static class Measure
{
    public const int Rounds = 15;
    private const int Warmup = 3;

    public static Measurement Run(string group, string name, int operations, Action<int> batch)
    {
        for (int i = 0; i < Warmup; i++)
        {
            batch(operations);
        }

        Thread.Sleep(150); // Gives tier-1 recompilation a chance to finish.
        batch(operations);

        var perOperation = new double[Rounds];
        long allocated = 0;
        for (int round = 0; round < Rounds; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            batch(operations);
            perOperation[round] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / operations;
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
        }

        double mean = perOperation.Average();
        double[] sorted = perOperation.OrderBy(v => v).ToArray();
        double deviation = Math.Sqrt(perOperation.Sum(v => (v - mean) * (v - mean)) / (Rounds - 1));
        return new Measurement(group, name, Rounds, operations, mean, sorted[Rounds / 2], deviation, sorted[0], sorted[^1],
            (double)allocated / Rounds / operations);
    }
}
