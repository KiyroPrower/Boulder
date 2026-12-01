using System.Diagnostics;
using System.Runtime.CompilerServices;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.TileStorage;
using Boulder.Protocol;
using Boulder.Protocol.Packets;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Xunit;
using Xunit.Abstractions;

namespace Boulder.Tests;

/// <summary>
/// Exhaustive bit-exact fidelity, fuzzing, memory-footprint, and access-speed tests
/// for Boulder's clean-room CompactTileStorage against vanilla Terraria.Tile.
/// </summary>
public sealed class CompactTileStorageTests
{
    private readonly ITestOutputHelper _output;

    public CompactTileStorageTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void CompactTileData_IsExactly14Bytes_WithZeroGcReferences()
    {
        Assert.Equal(14, CompactTileData.ByteSize);
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<CompactTileData>());
    }

    [Fact]
    public void CompactTileStorage_ValidateSelf_Passes()
    {
        using var storage = new CompactTileStorage(16, 16);
        TileStorageValidationResult result = storage.ValidateSelf();
        Assert.True(result.Passed, result.Details);
        Assert.Equal("compact", result.ProviderName);
        Assert.Equal(14, result.BytesPerTile);
    }

    [Fact]
    public void CompactTileHandle_MatchesVanillaTerrariaTile_AcrossEveryPropertyAndFlag()
    {
        using var storage = new CompactTileStorage(8, 8);
        ITile compact = storage.GetTile(3, 5);
        ITile vanilla = new Tile();

        void ApplyToBoth(Action<ITile> op)
        {
            op(compact);
            op(vanilla);
            AssertBitExact(vanilla, compact);
        }

        // Core primitive fields
        ApplyToBoth(t => { t.type = 612; t.wall = 311; t.liquid = 200; t.frameX = 144; t.frameY = -18; });

        // Active / InActive / nactive
        ApplyToBoth(t => t.active(true));
        ApplyToBoth(t => t.inActive(true));
        ApplyToBoth(t => t.inActive(false));

        // All 4 liquids & type transitions
        ApplyToBoth(t => t.liquidType(1)); // Lava
        ApplyToBoth(t => t.liquidType(2)); // Honey
        ApplyToBoth(t => t.liquidType(3)); // Shimmer
        ApplyToBoth(t => t.liquidType(0)); // Water
        ApplyToBoth(t => t.lava(true));
        ApplyToBoth(t => t.lava(false));
        ApplyToBoth(t => t.honey(true));
        ApplyToBoth(t => t.honey(false));
        ApplyToBoth(t => t.shimmer(true));
        ApplyToBoth(t => t.shimmer(false));

        // All 4 wires & actuators
        ApplyToBoth(t => { t.wire(true); t.wire2(true); t.wire3(true); t.wire4(true); t.actuator(true); });
        ApplyToBoth(t => { t.wire2(false); t.wire4(false); });

        // Slopes 0..4 & HalfBrick
        for (byte s = 0; s <= 4; s++)
        {
            byte sl = s;
            ApplyToBoth(t => t.slope(sl));
        }
        ApplyToBoth(t => t.halfBrick(true));
        ApplyToBoth(t => t.ClearSlope());

        // Paints & coatings (invisible + fullbright)
        ApplyToBoth(t =>
        {
            t.color(30);
            t.wallColor(25);
            t.invisibleBlock(true);
            t.invisibleWall(true);
            t.fullbrightBlock(true);
            t.fullbrightWall(true);
        });
        Assert.Equal(vanilla.BlockColorAndCoating(), compact.BlockColorAndCoating());
        Assert.Equal(vanilla.WallColorAndCoating(), compact.WallColorAndCoating());

        // Wall frames & liquid sim flags
        ApplyToBoth(t =>
        {
            t.wallFrameX(216);
            t.wallFrameY(144);
            t.frameNumber(3);
            t.wallFrameNumber(2);
            t.checkingLiquid(true);
            t.skipLiquid(true);
        });

        // actColor variants
        ApplyToBoth(t => t.inActive(true));
        Assert.Equal(vanilla.actColor(new Color(100, 150, 200, 255)), compact.actColor(new Color(100, 150, 200, 255)));
        var v1 = new Vector3(1f, 0.5f, 0.25f);
        var v2 = v1;
        vanilla.actColor(ref v1);
        compact.actColor(ref v2);
        Assert.Equal(v1, v2);

        // Selective Clear(TileDataType)
        ApplyToBoth(t => t.Clear(TileDataType.Wiring | TileDataType.Liquid | TileDataType.TilePaint));
        ApplyToBoth(t => t.ClearTileAndPaint());
        ApplyToBoth(t => t.ResetToType(77));
        ApplyToBoth(t => t.ClearMetadata());
        ApplyToBoth(t => t.ClearEverything());
    }

    [Fact]
    public void CompactTileStorage_Fuzz1000RandomTiles_MatchesVanillaBitForBit()
    {
        var rng = new Random(20261201);
        using var storage = new CompactTileStorage(32, 32);

        for (int i = 0; i < 1000; i++)
        {
            int x = i % 32;
            int y = (i / 32) % 32;
            ITile compact = storage.GetTile(x, y);
            ITile vanilla = new Tile();

            ushort type = (ushort)rng.Next(0, 700);
            ushort wall = (ushort)rng.Next(0, 400);
            byte liquid = (byte)rng.Next(0, 256);
            ushort sHeader = (ushort)rng.Next(0, 65536);
            byte b1 = (byte)rng.Next(0, 256);
            byte b2 = (byte)rng.Next(0, 256);
            byte b3 = (byte)rng.Next(0, 256);
            short fx = (short)(rng.Next(-10, 40) * 18);
            short fy = (short)(rng.Next(-10, 40) * 18);

            foreach (ITile t in new[] { compact, vanilla })
            {
                t.type = type;
                t.wall = wall;
                t.liquid = liquid;
                t.sTileHeader = sHeader;
                t.bTileHeader = b1;
                t.bTileHeader2 = b2;
                t.bTileHeader3 = b3;
                t.frameX = fx;
                t.frameY = fy;
            }

            AssertBitExact(vanilla, compact);
            if (!string.IsNullOrEmpty(Terraria.Program.SavePath))
            {
                Assert.True(compact.isTheSameAs(vanilla));
                Assert.True(vanilla.isTheSameAs(compact));
            }
            else
            {
                Assert.True(compact.isTheSameAs(vanilla));
            }
        }
    }

    [Fact]
    public void CompactTileStorage_LazyAllocation_RightSizing_And_GrowthPreserveExistingTiles()
    {
        using var storage = new CompactTileStorage(8401, 2401, () => (64, 32));
        Assert.False(storage.IsAllocated);
        Assert.Equal(0L, storage.EstimatedManagedBytes);

        // First access triggers lazy right-sized allocation to probed (64x32), NOT 8401x2401
        ITile first = storage[10, 15];
        first.active(true);
        first.type = 42;
        first.wall = 99;

        Assert.True(storage.IsAllocated);
        Assert.Equal(64, storage.Width);
        Assert.Equal(32, storage.Height);
        Assert.Equal(64L * 32 * 14, storage.EstimatedManagedBytes);

        // Null assignment clears slot cleanly
        storage[10, 16] = null!;
        Assert.False(storage[10, 16].active());

        // Growth beyond initial bounds preserves existing tile at (10,15)
        ITile beyond = storage[80, 40];
        beyond.active(true);
        beyond.type = 123;

        Assert.True(storage.Width >= 81);
        Assert.True(storage.Height >= 41);
        Assert.True(storage[10, 15].active());
        Assert.Equal((ushort)42, storage[10, 15].type);
        Assert.Equal((ushort)99, storage[10, 15].wall);
        Assert.Equal((ushort)123, storage[80, 40].type);

        // Right-sizing for Small world (4201x1201) allocates exact 70.64 MB
        storage.ResizeOrClear(4201, 1201);
        Assert.Equal(4201L * 1201 * 14, storage.EstimatedManagedBytes);
        Assert.False(storage[10, 15].active());
    }

    [Fact]
    public void CompactTileStorage_SequentialAndRandomAccess_Benchmark()
    {
        const int w = 1000;
        const int h = 1000; // 1,000,000 tiles = 14 MB exact
        using var storage = new CompactTileStorage(w, h);
        storage.ResizeOrClear(w, h);
        Assert.Equal(14_000_000L, storage.EstimatedManagedBytes);

        var swSeq = Stopwatch.StartNew();
        long sumSeq = 0;
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                ITile t = storage[x, y];
                t.type = (ushort)((x + y) & 0xFF);
                t.active(true);
                sumSeq += t.type;
            }
        }
        swSeq.Stop();

        var rng = new Random(42);
        var swRand = Stopwatch.StartNew();
        long sumRand = 0;
        for (int i = 0; i < 250_000; i++)
        {
            int rx = rng.Next(0, w);
            int ry = rng.Next(0, h);
            sumRand += storage.ReadSnapshot(rx, ry)!.Value.TileType;
        }
        swRand.Stop();

        Assert.True(sumSeq > 0);
        Assert.True(sumRand > 0);
        _output.WriteLine($"CompactTileStorage 1M sequential write+read: {swSeq.Elapsed.TotalMilliseconds:0.00} ms | 250k zero-alloc ReadSnapshot random: {swRand.Elapsed.TotalMilliseconds:0.00} ms | ManagedBytes: {storage.EstimatedManagedBytes / (1024.0 * 1024.0):0.00} MB");
    }

    [Fact]
    public void BoulderConfig_EngineTileStorage_And_PlayerSlotParser_WorkCleanly()
    {
        string path = Path.Combine(Path.GetTempPath(), $"boulder_cfg_ts_{Guid.NewGuid():N}.json");
        try
        {
            BoulderConfig cfg = BoulderConfig.LoadOrCreate(path);
            Assert.Equal("compact", cfg.Engine.TileStorage.Provider);
            Assert.True(cfg.Engine.TileStorage.ValidateOnStartup);

            cfg.Engine.TileStorage.Provider = "DEFAULT";
            cfg.Engine.TileStorage.ValidateOnStartup = false;
            cfg.Save(path);

            BoulderConfig reloaded = BoulderConfig.LoadOrCreate(path);
            Assert.Equal("default", reloaded.Engine.TileStorage.Provider);
            Assert.False(reloaded.Engine.TileStorage.ValidateOnStartup);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }

        // Test PlayerSlot packet (1.4.6.1 format with trailing flags byte)
        byte[] payload = new byte[9];
        payload[0] = 2; // playerId
        BitConverter.TryWriteBytes(payload.AsSpan(1, 2), (short)5);   // slot
        BitConverter.TryWriteBytes(payload.AsSpan(3, 2), (short)99);  // stack
        payload[5] = 82; // prefix
        BitConverter.TryWriteBytes(payload.AsSpan(6, 2), (short)3507); // itemType
        payload[8] = 1; // favorited

        Assert.True(CommonPacketParsers.TryParsePlayerSlot(payload, out PlayerSlotPacket pkt));
        Assert.Equal((byte)2, pkt.PlayerId);
        Assert.Equal((short)5, pkt.Slot);
        Assert.Equal((short)99, pkt.Stack);
        Assert.Equal((byte)82, pkt.Prefix);
        Assert.Equal((short)3507, pkt.ItemType);
        Assert.True(pkt.Favorited);
    }

    private static void AssertBitExact(ITile expected, ITile actual)
    {
        Assert.Equal(expected.type, actual.type);
        Assert.Equal(expected.wall, actual.wall);
        Assert.Equal(expected.liquid, actual.liquid);
        Assert.Equal(expected.sTileHeader, actual.sTileHeader);
        Assert.Equal(expected.bTileHeader, actual.bTileHeader);
        Assert.Equal(expected.bTileHeader2, actual.bTileHeader2);
        Assert.Equal(expected.bTileHeader3, actual.bTileHeader3);
        Assert.Equal(expected.frameX, actual.frameX);
        Assert.Equal(expected.frameY, actual.frameY);
        Assert.Equal(expected.active(), actual.active());
        Assert.Equal(expected.inActive(), actual.inActive());
        Assert.Equal(expected.nactive(), actual.nactive());
        Assert.Equal(expected.color(), actual.color());
        Assert.Equal(expected.wallColor(), actual.wallColor());
        Assert.Equal(expected.liquidType(), actual.liquidType());
        Assert.Equal(expected.water(), actual.water());
        Assert.Equal(expected.lava(), actual.lava());
        Assert.Equal(expected.honey(), actual.honey());
        Assert.Equal(expected.shimmer(), actual.shimmer());
        Assert.Equal(expected.anyWater(), actual.anyWater());
        Assert.Equal(expected.anyLava(), actual.anyLava());
        Assert.Equal(expected.anyHoney(), actual.anyHoney());
        Assert.Equal(expected.anyShimmer(), actual.anyShimmer());
        Assert.Equal(expected.wire(), actual.wire());
        Assert.Equal(expected.wire2(), actual.wire2());
        Assert.Equal(expected.wire3(), actual.wire3());
        Assert.Equal(expected.wire4(), actual.wire4());
        Assert.Equal(expected.anyWire(), actual.anyWire());
        Assert.Equal(expected.halfBrick(), actual.halfBrick());
        Assert.Equal(expected.actuator(), actual.actuator());
        Assert.Equal(expected.slope(), actual.slope());
        Assert.Equal(expected.topSlope(), actual.topSlope());
        Assert.Equal(expected.bottomSlope(), actual.bottomSlope());
        Assert.Equal(expected.leftSlope(), actual.leftSlope());
        Assert.Equal(expected.rightSlope(), actual.rightSlope());
        Assert.Equal(expected.blockType(), actual.blockType());
        Assert.Equal(expected.HasSameSlope(expected), actual.HasSameSlope(expected));
        Assert.Equal(expected.wallFrameX(), actual.wallFrameX());
        Assert.Equal(expected.wallFrameY(), actual.wallFrameY());
        Assert.Equal(expected.frameNumber(), actual.frameNumber());
        Assert.Equal(expected.wallFrameNumber(), actual.wallFrameNumber());
        Assert.Equal(expected.checkingLiquid(), actual.checkingLiquid());
        Assert.Equal(expected.skipLiquid(), actual.skipLiquid());
        Assert.Equal(expected.invisibleBlock(), actual.invisibleBlock());
        Assert.Equal(expected.invisibleWall(), actual.invisibleWall());
        Assert.Equal(expected.fullbrightBlock(), actual.fullbrightBlock());
        Assert.Equal(expected.fullbrightWall(), actual.fullbrightWall());
    }
}
