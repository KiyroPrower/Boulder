using System.Diagnostics;
using Boulder.Core.Configuration;
using Boulder.Core.Firewall;
using Boulder.Core.Migration;
using Boulder.Core.Regions;
using Boulder.Protocol;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace Boulder.Tests;

public sealed class PerformanceAndDryRunTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceAndDryRunTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task ReproducibleBenchmark_SpatialRegionO1_And_PacketPipelineThroughput()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"boulder_bench_{Guid.NewGuid():N}.db");
        try
        {
            await using var db = new BoulderDatabase(dbPath);
            await db.InitializeSchemaAsync();
            using var index = new SpatialRegionIndex(new RegionRepository(db));

            // Seed 200 regions spread across a Large world (8400x2400)
            for (int i = 0; i < 200; i++)
            {
                int x = (i * 40) % 8000;
                int y = ((i / 20) * 180) % 2200;
                await index.DefineAsync($"rg_{i}", "BenchWorld", x, y, x + 35, y + 35, "Owner", priority: i % 10);
            }

            const int iterations = 100_000;
            long startRegions = Stopwatch.GetTimestamp();
            int hits = 0;
            for (int i = 0; i < iterations; i++)
            {
                hits += index.QueryAt((i * 13) % 8400, (i * 7) % 2400).Count;
            }
            double regionMs = Stopwatch.GetElapsedTime(startRegions).TotalMilliseconds;

            // PacketPipeline + Firewall benchmark (100,000 packets)
            var pipeline = new PacketPipeline();
            var fwSettings = new BoulderConfig.FirewallSettings { Enabled = true, MaxPacketsPerSecond = 1_000_000 };
            pipeline.Register(new PacketFirewallMiddleware(() => fwSettings));
            byte[] payload = new byte[12];

            long startPkts = Stopwatch.GetTimestamp();
            int allowed = 0;
            for (int i = 0; i < iterations; i++)
            {
                if (pipeline.Execute(i & 15, PacketDirection.Inbound, (byte)PacketId.PlayerUpdate, payload, out _))
                {
                    allowed++;
                }
            }
            double pktMs = Stopwatch.GetElapsedTime(startPkts).TotalMilliseconds;

            _output.WriteLine($"[Benchmark] SpatialRegionIndex (200 regions, {iterations:N0} lookups): {regionMs:0.00} ms ({iterations / (regionMs / 1000.0):N0} lookups/sec, hits={hits})");
            _output.WriteLine($"[Benchmark] PacketPipeline + Firewall ({iterations:N0} packets): {pktMs:0.00} ms ({iterations / (pktMs / 1000.0):N0} pkts/sec)");

            Assert.Equal(iterations, allowed);
            Assert.True(regionMs < 2000, $"Expected fast O(1) region lookups, took {regionMs:0.00}ms");
            Assert.True(pktMs < 2000, $"Expected fast packet pipeline, took {pktMs:0.00}ms");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (string f in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
            {
                try { if (File.Exists(f)) File.Delete(f); } catch { }
            }
        }
    }

    [Fact]
    public async Task TShockMigrator_DryRun_DoesNotModifyOrCreateAnyFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"boulder_dry_{Guid.NewGuid():N}");
        string tshockDir = Path.Combine(tempDir, "tshock");
        Directory.CreateDirectory(tshockDir);
        string cfgFile = Path.Combine(tshockDir, "config.json");
        await File.WriteAllTextAsync(cfgFile, "{ \"Settings\": { \"ServerPort\": 7777 } }");
        DateTime beforeWrite = File.GetLastWriteTimeUtc(cfgFile);

        try
        {
            TShockDryRunReport report = await TShockMigrator.AnalyzeDryRunAsync(tempDir);
            Assert.True(report.HasTShockConfig);
            Assert.False(report.HasSqliteDb);
            Assert.False(File.Exists(Path.Combine(tempDir, "boulder.json")));
            Assert.Equal(beforeWrite, File.GetLastWriteTimeUtc(cfgFile));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
