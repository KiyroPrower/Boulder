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

    [Fact]
    public void CompactTileWorldSerializer_MatchesVanillaSaveAndLoad_ByteForByte_AllFeatures()
    {
        const int maxX = 64;
        const int maxY = 400; // >255 so 2-byte RLE encoding (0x80) is exercised
        const int wallIdCount = 360;
        const double worldSurface = 120.0;

        bool[] frameImportant = new bool[700];
        frameImportant[21] = true;  // Chest
        frameImportant[144] = true; // Timer (LoadWorldTiles resets frameY = 0)
        frameImportant[543] = true; // >255 framed tile

        bool[] allowsBatching = new bool[700];
        Array.Fill(allowsBatching, true);
        allowsBatching[21] = false; // Chests never RLE-batched

        bool[] saveSlopes = new bool[700];
        Array.Fill(saveSlopes, true);

        using var storage = new CompactTileStorage(maxX + 1, maxY + 1);
        storage.ResizeOrClear(maxX + 1, maxY + 1);
        var rng = new Random(20261201);

        // Column 0: pure air (>255 consecutive identical tiles -> 2-byte RLE)
        // Column 1: uniform painted/sloped/wired stone (>255 consecutive identical -> 2-byte RLE)
        for (int y = 0; y < maxY; y++)
        {
            ITile t = storage[1, y];
            t.active(true);
            t.type = 1;
            t.color(12);
            t.wall = 2;
            t.wallColor(7);
            t.slope(2);
            t.wire(true);
            t.wire4(true);
        }

        // Column 2: non-batchable chests + timer (type=144) + >255 tile & >255 wall + all coatings
        for (int y = 0; y < 40; y++)
        {
            ITile c = storage[2, y];
            c.active(true);
            c.type = 21; // non-batchable
            c.frameX = 0;
            c.frameY = 0;
        }
        ITile timer = storage[2, 50];
        timer.active(true);
        timer.type = 144;
        timer.frameX = 18;
        timer.frameY = 18; // LoadWorldTiles must reset frameY -> 0
        timer.wire(true);
        timer.wire2(true);
        timer.wire3(true);
        timer.wire4(true);
        timer.actuator(true);
        timer.inActive(true);

        ITile hi = storage[2, 60];
        hi.active(true);
        hi.type = 543;
        hi.frameX = 36;
        hi.frameY = -18;
        hi.wall = 310;
        hi.color(29);
        hi.wallColor(21);
        hi.invisibleBlock(true);
        hi.invisibleWall(true);
        hi.fullbrightBlock(true);
        hi.fullbrightWall(true);

        // Column 3: all 4 liquids (Water, Lava, Honey, Shimmer) both standalone and over walls/half-bricks
        for (int liq = 0; liq < 4; liq++)
        {
            for (int r = 0; r < 10; r++)
            {
                ITile t = storage[3, liq * 20 + r];
                t.liquid = (byte)(30 + liq * 50 + r);
                t.liquidType(liq);
                if (r % 2 == 0)
                {
                    t.wall = (ushort)(10 + liq);
                    t.halfBrick(true);
                }
            }
        }

        // Columns 4..63: deterministic rich fuzz mix of blocks, walls, liquids, wires, slopes, coatings, and runs
        for (int x = 4; x < maxX; x++)
        {
            int y = 0;
            while (y < maxY)
            {
                int run = rng.Next(1, 18);
                if (y + run > maxY) run = maxY - y;

                bool act = rng.Next(3) != 0;
                ushort type = act ? (ushort)(rng.Next(4) == 0 ? 543 : (rng.Next(10) == 0 ? 21 : rng.Next(1, 200))) : (ushort)0;
                ushort wall = rng.Next(3) == 0 ? (ushort)0 : (ushort)rng.Next(1, wallIdCount);
                byte liqAmt = rng.Next(5) == 0 ? (byte)rng.Next(1, 256) : (byte)0;
                int liqType = rng.Next(4);
                byte color = act ? (byte)rng.Next(0, 31) : (byte)0;
                byte wallColor = wall != 0 ? (byte)rng.Next(0, 31) : (byte)0;
                bool w1 = rng.Next(8) == 0, w2 = rng.Next(8) == 0, w3 = rng.Next(8) == 0, w4 = rng.Next(8) == 0;
                bool actr = rng.Next(10) == 0, inAct = rng.Next(10) == 0;
                bool hb = rng.Next(10) == 0;
                byte sl = hb ? (byte)0 : (byte)(rng.Next(6) == 0 ? rng.Next(1, 5) : 0);
                bool ib = rng.Next(12) == 0, iw = rng.Next(12) == 0, fb = rng.Next(12) == 0, fw = rng.Next(12) == 0;
                short fx = frameImportant[type] ? (short)(rng.Next(0, 10) * 18) : (short)-1;
                short fy = frameImportant[type] ? (short)(rng.Next(0, 10) * 18) : (short)-1;

                for (int k = 0; k < run; k++)
                {
                    ITile t = storage[x, y + k];
                    if (act)
                    {
                        t.active(true);
                        t.type = type;
                        t.frameX = fx;
                        t.frameY = fy;
                        t.color(color);
                    }
                    if (wall != 0)
                    {
                        t.wall = wall;
                        t.wallColor(wallColor);
                    }
                    if (liqAmt != 0)
                    {
                        t.liquid = liqAmt;
                        t.liquidType(liqType);
                    }
                    t.wire(w1); t.wire2(w2); t.wire3(w3); t.wire4(w4);
                    t.actuator(actr); t.inActive(inAct);
                    if (hb) t.halfBrick(true); else if (sl != 0) t.slope(sl);
                    t.invisibleBlock(ib); t.invisibleWall(iw);
                    t.fullbrightBlock(fb); t.fullbrightWall(fw);
                }

                y += run;
            }
        }

        // 1. Serialize via vanilla ITile-based algorithm (mirroring Terraria.IO.WorldFile.mfwh_SaveWorldTiles)
        byte[] vanillaBytes;
        using (var msRef = new MemoryStream())
        using (var bwRef = new BinaryWriter(msRef))
        {
            SerializeVanillaReference(storage, maxX, maxY, bwRef, frameImportant, allowsBatching);
            bwRef.Flush();
            vanillaBytes = msRef.ToArray();
        }

        // 2. Serialize via zero-allocation CompactTileWorldSerializer
        Assert.True(storage.TryGetBackingBuffer(out CompactTileData[] srcBuf, out _, out int srcH));
        byte[] fastBytes;
        int fastPos;
        using (var msFast = new MemoryStream())
        using (var bwFast = new BinaryWriter(msFast))
        {
            fastPos = CompactTileWorldSerializer.SaveWorldTilesCore(
                srcBuf, srcH, maxX, maxY, bwFast, frameImportant, allowsBatching, updateStatusText: false);
            fastBytes = msFast.ToArray();
        }

        Assert.Equal(vanillaBytes.Length, fastPos);
        Assert.Equal(vanillaBytes, fastBytes);

        // 3. Reload into a fresh CompactTileStorage via CompactTileWorldSerializer.LoadWorldTilesCore
        using var reloaded = new CompactTileStorage(maxX + 1, maxY + 1);
        reloaded.ResizeOrClear(maxX + 1, maxY + 1);
        Assert.True(reloaded.TryGetBackingBuffer(out CompactTileData[] dstBuf, out _, out int dstH));
        int[] tileCounts = new int[700];
        using (var msIn = new MemoryStream(fastBytes))
        using (var brIn = new BinaryReader(msIn))
        {
            CompactTileWorldSerializer.LoadWorldTilesCore(
                dstBuf, dstH, maxX, maxY, brIn, frameImportant, saveSlopes, wallIdCount, worldSurface, tileCounts, updateStatusText: false);
            Assert.Equal(fastBytes.Length, msIn.Position);
        }

        // Timer special case: type 144 resets frameY -> 0 on load
        Assert.Equal((short)0, reloaded[2, 50].frameY);
        Assert.True(tileCounts[1] > 0);
        Assert.True(tileCounts[543] > 0);

        // Verify every single persisted tile property matches across all 25,600 tiles
        for (int x = 0; x < maxX; x++)
        {
            for (int y = 0; y < maxY; y++)
            {
                ITile exp = storage[x, y];
                ITile act = reloaded[x, y];
                Assert.Equal(exp.active(), act.active());
                if (exp.active())
                {
                    Assert.Equal(exp.type, act.type);
                    Assert.Equal(exp.color(), act.color());
                    if (frameImportant[exp.type])
                    {
                        Assert.Equal(exp.frameX, act.frameX);
                        if (exp.type != 144)
                        {
                            Assert.Equal(exp.frameY, act.frameY);
                        }
                    }
                }
                Assert.Equal(exp.wall, act.wall);
                if (exp.wall != 0) Assert.Equal(exp.wallColor(), act.wallColor());
                Assert.Equal(exp.liquid, act.liquid);
                if (exp.liquid != 0) Assert.Equal(exp.liquidType(), act.liquidType());
                Assert.Equal(exp.wire(), act.wire());
                Assert.Equal(exp.wire2(), act.wire2());
                Assert.Equal(exp.wire3(), act.wire3());
                Assert.Equal(exp.wire4(), act.wire4());
                Assert.Equal(exp.actuator(), act.actuator());
                Assert.Equal(exp.inActive(), act.inActive());
                Assert.Equal(exp.halfBrick(), act.halfBrick());
                Assert.Equal(exp.slope(), act.slope());
                Assert.Equal(exp.invisibleBlock(), act.invisibleBlock());
                Assert.Equal(exp.invisibleWall(), act.invisibleWall());
                Assert.Equal(exp.fullbrightBlock(), act.fullbrightBlock());
                Assert.Equal(exp.fullbrightWall(), act.fullbrightWall());
            }
        }

        _output.WriteLine($"Byte-for-byte Save/Load parity PASSED: {maxX}x{maxY} ({maxX * maxY:N0} tiles) -> {fastBytes.Length:N0} compressed bytes (0 byte diff).");
    }

    [Fact]
    public void CompactTileWorldSerializer_EliminatesTileHandleAllocations_ForensicProof()
    {
        const int maxX = 200;
        const int maxY = 400; // 80,000 tiles
        bool[] frameImportant = new bool[700];
        bool[] allowsBatching = new bool[700];
        Array.Fill(allowsBatching, true);
        bool[] saveSlopes = new bool[700];
        Array.Fill(saveSlopes, true);

        using var storage = new CompactTileStorage(maxX + 1, maxY + 1);
        storage.ResizeOrClear(maxX + 1, maxY + 1);
        var rng = new Random(77);
        for (int x = 0; x < maxX; x++)
        {
            for (int y = 0; y < maxY; y++)
            {
                ITile t = storage[x, y];
                if (y > 80)
                {
                    t.active(true);
                    t.type = (ushort)((y / 5 + x) % 4 == 0 ? 1 : 0);
                }
                if (y > 150 && rng.Next(4) == 0) t.wall = 2;
            }
        }

        Assert.True(storage.TryGetBackingBuffer(out CompactTileData[] buf, out _, out int h));

        // Measure exact single CompactTileHandle heap size on x64 (store in pre-allocated array so .NET 10 JIT escape analysis cannot stack-allocate it)
        var escaped = new ITile[1000];
        escaped[0] = storage[0, 0];
        long hAllocStart = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < escaped.Length; k++)
        {
            escaped[k] = storage[k % maxX, k / maxX];
        }
        long singleHandleBytes = (GC.GetAllocatedBytesForCurrentThread() - hAllocStart) / escaped.Length;
        Assert.NotNull(escaped[999]);
        Assert.Equal(32L, singleHandleBytes);

        // Warm up JIT & ArrayPool
        using var msWarm = new MemoryStream(256 * 1024);
        using var bwWarm = new BinaryWriter(msWarm);
        SerializeVanillaReference(storage, maxX, maxY, bwWarm, frameImportant, allowsBatching);
        msWarm.SetLength(0);
        CompactTileWorldSerializer.SaveWorldTilesCore(buf, h, maxX, maxY, bwWarm, frameImportant, allowsBatching, false);
        byte[] savedBytes = msWarm.ToArray();

        using var reloadWarm = new CompactTileStorage(maxX + 1, maxY + 1);
        reloadWarm.ResizeOrClear(maxX + 1, maxY + 1);
        reloadWarm.TryGetBackingBuffer(out CompactTileData[] rBuf, out _, out int rH);
        using (var msR = new MemoryStream(savedBytes))
        using (var brR = new BinaryReader(msR))
            CompactTileWorldSerializer.LoadWorldTilesCore(rBuf, rH, maxX, maxY, brR, frameImportant, saveSlopes, 360, 120.0, null, false);

        // Measure vanilla ITile save allocations
        msWarm.SetLength(0);
        long allocRefStart = GC.GetAllocatedBytesForCurrentThread();
        var swRef = Stopwatch.StartNew();
        SerializeVanillaReference(storage, maxX, maxY, bwWarm, frameImportant, allowsBatching);
        swRef.Stop();
        long allocRefBytes = GC.GetAllocatedBytesForCurrentThread() - allocRefStart;

        // Measure fast CompactTileWorldSerializer save allocations
        msWarm.SetLength(0);
        long allocFastStart = GC.GetAllocatedBytesForCurrentThread();
        var swFast = Stopwatch.StartNew();
        CompactTileWorldSerializer.SaveWorldTilesCore(buf, h, maxX, maxY, bwWarm, frameImportant, allowsBatching, false);
        swFast.Stop();
        long allocFastBytes = GC.GetAllocatedBytesForCurrentThread() - allocFastStart;

        // Measure fast CompactTileWorldSerializer load allocations
        using var msLoad = new MemoryStream(savedBytes);
        using var brLoad = new BinaryReader(msLoad);
        long allocLoadStart = GC.GetAllocatedBytesForCurrentThread();
        var swLoad = Stopwatch.StartNew();
        CompactTileWorldSerializer.LoadWorldTilesCore(rBuf, rH, maxX, maxY, brLoad, frameImportant, saveSlopes, 360, 120.0, null, false);
        swLoad.Stop();
        long allocLoadBytes = GC.GetAllocatedBytesForCurrentThread() - allocLoadStart;

        // Vanilla allocates >2.5 MB of 32B handles for 80k tiles; fast path allocates 0 bytes!
        Assert.True(allocRefBytes >= maxX * maxY * 32L, $"Expected >= {maxX * maxY * 32L} vanilla handle bytes, got {allocRefBytes}");
        Assert.True(allocFastBytes < 2048, $"Expected near-zero fast save allocations, got {allocFastBytes} B");
        Assert.True(allocLoadBytes < 2048, $"Expected near-zero fast load allocations, got {allocLoadBytes} B");

        _output.WriteLine(
            $"Allocation Forensics (80,000 tiles, 1 handle = {singleHandleBytes} B): " +
            $"Vanilla ITile Save = {allocRefBytes:N0} B ({swRef.Elapsed.TotalMilliseconds:0.2} ms) | " +
            $"Compact Fast Save = {allocFastBytes:N0} B ({swFast.Elapsed.TotalMilliseconds:0.2} ms) | " +
            $"Compact Fast Load = {allocLoadBytes:N0} B ({swLoad.Elapsed.TotalMilliseconds:0.2} ms)");
    }

    [Fact]
    public void CompactTileStorage_LiquidsWiringAndNetworkSectionRle_MatchesVanillaTile()
    {
        const int width = 200;
        const int height = 150; // Standard Terraria network section (30,000 tiles)
        using var compact = new CompactTileStorage(width, height);
        compact.ResizeOrClear(width, height);
        var vanilla = new Tile[width, height];
        var rng = new Random(1461);

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                var vt = new Tile();
                ITile ct = compact[x, y];
                if (rng.Next(2) == 0)
                {
                    ushort type = (ushort)rng.Next(0, 60);
                    vt.active(true); ct.active(true);
                    vt.type = type; ct.type = type;
                }
                if (rng.Next(3) == 0)
                {
                    byte liq = (byte)rng.Next(1, 256);
                    int lt = rng.Next(4);
                    vt.liquid = liq; ct.liquid = liq;
                    vt.liquidType(lt); ct.liquidType(lt);
                    bool chk = rng.Next(2) == 0;
                    vt.checkingLiquid(chk); ct.checkingLiquid(chk);
                    vt.skipLiquid(!chk); ct.skipLiquid(!chk);
                }
                bool w1 = rng.Next(6) == 0, w2 = rng.Next(6) == 0, w3 = rng.Next(6) == 0, w4 = rng.Next(6) == 0;
                bool actr = rng.Next(8) == 0, inAct = rng.Next(8) == 0;
                vt.wire(w1); ct.wire(w1);
                vt.wire2(w2); ct.wire2(w2);
                vt.wire3(w3); ct.wire3(w3);
                vt.wire4(w4); ct.wire4(w4);
                vt.actuator(actr); ct.actuator(actr);
                vt.inActive(inAct); ct.inActive(inAct);
                vanilla[x, y] = vt;
            }
        }

        // Simulate NetMessage.CompressTileBlock_Inner row-major RLE pass
        int vanillaRuns = 0, compactRuns = 0;
        ITile? prevV = null, prevC = null;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                ITile curV = vanilla[x, y];
                ITile curC = compact[x, y];
                Assert.Equal(curV.anyWire(), curC.anyWire());
                Assert.Equal(curV.anyShimmer(), curC.anyShimmer());
                bool sameV = ReferenceIsTheSameAs(curV, prevV);
                Assert.Equal(sameV, curC.isTheSameAs(prevC));
                Assert.Equal(sameV, curC.isTheSameAs(prevV)); // Cross-type handle vs Terraria.Tile

                if (!sameV) { vanillaRuns++; prevV = curV; }
                if (!curC.isTheSameAs(prevC)) { compactRuns++; prevC = curC; }
            }
        }

        Assert.Equal(vanillaRuns, compactRuns);
        _output.WriteLine($"Network 200x150 section RLE & liquid/wiring parity PASSED: {compactRuns:N0} runs matched vanilla identically.");
    }

    private static bool ReferenceIsTheSameAs(ITile self, ITile? compTile)
    {
        if (compTile is null) return false;
        if (self.sTileHeader != compTile.sTileHeader) return false;
        if (self.active() && self.type != compTile.type) return false;
        if (self.wall != compTile.wall || self.liquid != compTile.liquid) return false;
        if (compTile.liquid == 0)
        {
            if (self.wallColor() != compTile.wallColor()) return false;
            if (self.wire4() != compTile.wire4()) return false;
        }
        else if (self.bTileHeader != compTile.bTileHeader)
        {
            return false;
        }
        if (self.invisibleBlock() != compTile.invisibleBlock() ||
            self.invisibleWall() != compTile.invisibleWall() ||
            self.fullbrightBlock() != compTile.fullbrightBlock() ||
            self.fullbrightWall() != compTile.fullbrightWall())
        {
            return false;
        }
        return true;
    }

    private static void SerializeVanillaReference(
        ModFramework.ICollection<ITile> tiles,
        int maxX,
        int maxY,
        BinaryWriter writer,
        bool[] frameImportant,
        bool[] allowsBatching)
    {
        byte[] array = new byte[16];
        for (int i = 0; i < maxX; i++)
        {
            for (int num2 = 0; num2 < maxY; num2++)
            {
                ITile tile = tiles[i, num2];
                int num3 = 4;
                byte b = 0, b2 = 0, b3 = 0, b4 = 0;
                if (tile.active())
                {
                    b |= 2;
                    array[num3++] = (byte)tile.type;
                    if (tile.type > 255)
                    {
                        array[num3++] = (byte)(tile.type >> 8);
                        b |= 0x20;
                    }
                    if (frameImportant[tile.type])
                    {
                        array[num3++] = (byte)(tile.frameX & 0xFF);
                        array[num3++] = (byte)((tile.frameX & 0xFF00) >> 8);
                        array[num3++] = (byte)(tile.frameY & 0xFF);
                        array[num3++] = (byte)((tile.frameY & 0xFF00) >> 8);
                    }
                    if (tile.color() != 0)
                    {
                        b3 |= 8;
                        array[num3++] = tile.color();
                    }
                }
                if (tile.wall != 0)
                {
                    b |= 4;
                    array[num3++] = (byte)tile.wall;
                    if (tile.wallColor() != 0)
                    {
                        b3 |= 0x10;
                        array[num3++] = tile.wallColor();
                    }
                }
                if (tile.liquid != 0)
                {
                    if (!tile.shimmer())
                    {
                        if (tile.lava()) b |= 0x10;
                        else b = !tile.honey() ? (byte)(b | 8) : (byte)(b | 0x18);
                    }
                    else
                    {
                        b3 |= 0x80;
                        b |= 8;
                    }
                    array[num3++] = tile.liquid;
                }
                if (tile.wire()) b2 |= 2;
                if (tile.wire2()) b2 |= 4;
                if (tile.wire3()) b2 |= 8;
                int num4 = tile.halfBrick() ? 16 : (tile.slope() != 0 ? (tile.slope() + 1 << 4) : 0);
                b2 |= (byte)num4;
                if (tile.actuator()) b3 |= 2;
                if (tile.inActive()) b3 |= 4;
                if (tile.wire4()) b3 |= 0x20;
                if (tile.wall > 255)
                {
                    array[num3++] = (byte)(tile.wall >> 8);
                    b3 |= 0x40;
                }
                if (tile.invisibleBlock()) b4 |= 2;
                if (tile.invisibleWall()) b4 |= 4;
                if (tile.fullbrightBlock()) b4 |= 8;
                if (tile.fullbrightWall()) b4 |= 0x10;

                int num5 = 3;
                if (b4 != 0) { b3 |= 1; array[num5--] = b4; }
                if (b3 != 0) { b2 |= 1; array[num5--] = b3; }
                if (b2 != 0) { b |= 1; array[num5--] = b2; }

                short num6 = 0;
                int num7 = num2 + 1;
                int num8 = maxY - num2 - 1;
                while (num8 > 0 && tile.isTheSameAs(tiles[i, num7]) && allowsBatching[tile.type])
                {
                    num6++;
                    num8--;
                    num7++;
                }
                num2 += num6;
                if (num6 > 0)
                {
                    array[num3++] = (byte)(num6 & 0xFF);
                    if (num6 > 255)
                    {
                        b |= 0x80;
                        array[num3++] = (byte)((num6 & 0xFF00) >> 8);
                    }
                    else
                    {
                        b |= 0x40;
                    }
                }
                array[num5] = b;
                writer.Write(array, num5, num3 - num5);
            }
        }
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
