using System.Buffers;
using System.Runtime.CompilerServices;
using Terraria;
using Terraria.ID;
using Terraria.IO;

namespace Boulder.Engine.Otapi.TileStorage;

/// <summary>
/// Clean-room zero-handle-allocation bulk world serializer/deserializer operating directly on
/// CompactTileStorage's contiguous column-major CompactTileData[] buffer.
/// Eliminates ~6.3M (Small) to ~25M (Large) Gen0 CompactTileHandle allocations during SaveWorldTiles
/// and ~5M to ~20.16M handle allocations during LoadWorldTiles while producing byte-for-byte
/// identical Terraria .wld binary streams (verified across OTAPI 3.3.14 / 1.4.5.8 and 3.3.15 / 1.4.6.1).
/// </summary>
internal static class CompactTileWorldSerializer
{
    private const int WriteChunkBytes = 64 * 1024;

    public static bool TrySaveWorldTiles(CompactTileStorage storage, BinaryWriter writer, out int endPosition)
    {
        int maxX = Main.maxTilesX;
        int maxY = Main.maxTilesY;
        if (!storage.TryGetBackingBuffer(out CompactTileData[] buffer, out int width, out int height) ||
            maxX <= 0 || maxY <= 0 || maxX > width || maxY > height)
        {
            endPosition = 0;
            return false;
        }

        endPosition = SaveWorldTilesCore(
            buffer,
            height,
            maxX,
            maxY,
            writer,
            Main.tileFrameImportant,
            TileID.Sets.AllowsSaveCompressionBatching,
            updateStatusText: true);
        return true;
    }

    /// <summary>
    /// Pure core serializer factored for direct byte-for-byte unit/fuzz verification against vanilla WorldFile.SaveWorldTiles.
    /// </summary>
    internal static int SaveWorldTilesCore(
        CompactTileData[] buffer,
        int storageHeight,
        int maxX,
        int maxY,
        BinaryWriter writer,
        bool[] frameImportant,
        bool[] allowsBatching,
        bool updateStatusText)
    {
        Span<byte> record = stackalloc byte[16];
        byte[] outChunk = ArrayPool<byte>.Shared.Rent(WriteChunkBytes);
        int outPos = 0;
        int lastPct = -1;
        string? statusPrefix = updateStatusText ? Lang.gen[49].Value : null;

        try
        {
            for (int x = 0; x < maxX; x++)
            {
                if (updateStatusText)
                {
                    int pct = (int)((float)x / maxX * 100f + 1f);
                    if (pct != lastPct)
                    {
                        lastPct = pct;
                        Main.statusText = statusPrefix + " " + pct + "%";
                    }
                }

                int colBase = x * storageHeight;
                for (int y = 0; y < maxY; y++)
                {
                    ref readonly CompactTileData tile = ref buffer[colBase + y];
                    int pos = 4;
                    byte b = 0;
                    byte b2 = 0;
                    byte b3 = 0;
                    byte b4 = 0;

                    ushort sHeader = tile.STileHeader;
                    byte bHeader = tile.BTileHeader;
                    byte bHeader3 = tile.BTileHeader3;

                    if ((sHeader & 0x20) == 0x20)
                    {
                        b |= 2;
                        ushort tileType = tile.Type;
                        record[pos++] = (byte)tileType;
                        if (tileType > 255)
                        {
                            record[pos++] = (byte)(tileType >> 8);
                            b |= 0x20;
                        }

                        if (tileType < frameImportant.Length && frameImportant[tileType])
                        {
                            short fx = tile.FrameX;
                            short fy = tile.FrameY;
                            record[pos++] = (byte)(fx & 0xFF);
                            record[pos++] = (byte)((fx & 0xFF00) >> 8);
                            record[pos++] = (byte)(fy & 0xFF);
                            record[pos++] = (byte)((fy & 0xFF00) >> 8);
                        }

                        byte blockColor = (byte)(sHeader & 0x1F);
                        if (blockColor != 0)
                        {
                            b3 |= 8;
                            record[pos++] = blockColor;
                        }
                    }

                    ushort wall = tile.Wall;
                    if (wall != 0)
                    {
                        b |= 4;
                        record[pos++] = (byte)wall;
                        byte wallColor = (byte)(bHeader & 0x1F);
                        if (wallColor != 0)
                        {
                            b3 |= 0x10;
                            record[pos++] = wallColor;
                        }
                    }

                    byte liquid = tile.Liquid;
                    if (liquid != 0)
                    {
                        byte liqType = (byte)((bHeader & 0x60) >> 5);
                        if (liqType == 3) // shimmer
                        {
                            b3 |= 0x80;
                            b |= 8;
                        }
                        else if (liqType == 1) // lava
                        {
                            b |= 0x10;
                        }
                        else if (liqType == 2) // honey
                        {
                            b |= 0x18;
                        }
                        else // water
                        {
                            b |= 8;
                        }

                        record[pos++] = liquid;
                    }

                    if ((sHeader & 0x80) != 0) b2 |= 2;    // wire
                    if ((sHeader & 0x100) != 0) b2 |= 4;   // wire2
                    if ((sHeader & 0x200) != 0) b2 |= 8;   // wire3

                    bool halfBrick = (sHeader & 0x400) != 0;
                    byte slope = (byte)((sHeader & 0x7000) >> 12);
                    int slopeBits = halfBrick ? 16 : (slope != 0 ? ((slope + 1) << 4) : 0);
                    b2 |= (byte)slopeBits;

                    if ((sHeader & 0x800) != 0) b3 |= 2;   // actuator
                    if ((sHeader & 0x40) != 0) b3 |= 4;    // inActive
                    if ((bHeader & 0x80) != 0) b3 |= 0x20; // wire4

                    if (wall > 255)
                    {
                        record[pos++] = (byte)(wall >> 8);
                        b3 |= 0x40;
                    }

                    if ((bHeader3 & 0x20) != 0) b4 |= 2;     // invisibleBlock
                    if ((bHeader3 & 0x40) != 0) b4 |= 4;     // invisibleWall
                    if ((bHeader3 & 0x80) != 0) b4 |= 8;     // fullbrightBlock
                    if ((sHeader & 0x8000) != 0) b4 |= 0x10; // fullbrightWall

                    int start = 3;
                    if (b4 != 0)
                    {
                        b3 |= 1;
                        record[start--] = b4;
                    }

                    if (b3 != 0)
                    {
                        b2 |= 1;
                        record[start--] = b3;
                    }

                    if (b2 != 0)
                    {
                        b |= 1;
                        record[start--] = b2;
                    }

                    short rle = 0;
                    int nextY = y + 1;
                    int rem = maxY - y - 1;
                    if (rem > 0 && tile.Type < allowsBatching.Length && allowsBatching[tile.Type])
                    {
                        while (rem > 0 && CompactTileData.IsTheSameAs(in tile, in buffer[colBase + nextY], frameImportant))
                        {
                            rle++;
                            rem--;
                            nextY++;
                        }
                    }

                    y += rle;
                    if (rle > 0)
                    {
                        record[pos++] = (byte)(rle & 0xFF);
                        if (rle > 255)
                        {
                            b |= 0x80;
                            record[pos++] = (byte)((rle & 0xFF00) >> 8);
                        }
                        else
                        {
                            b |= 0x40;
                        }
                    }

                    record[start] = b;
                    int len = pos - start;
                    if (outPos + len > outChunk.Length)
                    {
                        writer.Write(outChunk, 0, outPos);
                        outPos = 0;
                    }

                    record.Slice(start, len).CopyTo(outChunk.AsSpan(outPos, len));
                    outPos += len;
                }
            }

            if (outPos > 0)
            {
                writer.Write(outChunk, 0, outPos);
            }

            writer.Flush();
            return (int)writer.BaseStream.Position;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(outChunk);
        }
    }

    public static bool TryLoadWorldTiles(CompactTileStorage storage, BinaryReader reader, bool[] importance)
    {
        int maxX = Main.maxTilesX;
        int maxY = Main.maxTilesY;
        // Delegate pre-1.3 ancient worlds (<105, needing FixHearts) or mismatched dimensions to vanilla loader.
        if (WorldFile._versionNumber < 105 ||
            !storage.TryGetBackingBuffer(out CompactTileData[] buffer, out int width, out int height) ||
            maxX <= 0 || maxY <= 0 || maxX > width || maxY > height)
        {
            return false;
        }

        LoadWorldTilesCore(
            buffer,
            height,
            maxX,
            maxY,
            reader,
            importance,
            TileID.Sets.SaveSlopes,
            WallID.Count,
            Main.worldSurface,
            WorldGen.tileCounts,
            updateStatusText: true);

        WorldGen.AddUpAlignmentCounts(clearCounts: true);
        return true;
    }

    internal static void LoadWorldTilesCore(
        CompactTileData[] buffer,
        int storageHeight,
        int maxX,
        int maxY,
        BinaryReader reader,
        bool[] importance,
        bool[] saveSlopes,
        int wallIdCount,
        double worldSurface,
        int[]? tileCounts,
        bool updateStatusText)
    {
        int lastPct = -1;
        string? statusPrefix = updateStatusText ? Lang.gen[51].Value : null;

        for (int x = 0; x < maxX; x++)
        {
            if (updateStatusText)
            {
                int pct = (int)((double)((float)x / maxX) * 100.0 + 1.0);
                if (pct != lastPct)
                {
                    lastPct = pct;
                    Main.statusText = statusPrefix + " " + pct + "%";
                }
            }

            int colBase = x * storageHeight;
            for (int y = 0; y < maxY; y++)
            {
                int tileTypeSigned = -1;
                byte b = 0;
                byte b2 = 0;
                byte b3 = 0;

                byte b4 = reader.ReadByte();
                if ((b4 & 1) == 1)
                {
                    b = reader.ReadByte();
                    if ((b & 1) == 1)
                    {
                        b2 = reader.ReadByte();
                        if ((b2 & 1) == 1)
                        {
                            b3 = reader.ReadByte();
                        }
                    }
                }

                CompactTileData data = default;
                if ((b4 & 2) == 2)
                {
                    data.STileHeader |= 0x20;
                    if ((b4 & 0x20) == 32)
                    {
                        byte lo = reader.ReadByte();
                        byte hi = reader.ReadByte();
                        tileTypeSigned = (hi << 8) | lo;
                    }
                    else
                    {
                        tileTypeSigned = reader.ReadByte();
                    }

                    data.Type = (ushort)tileTypeSigned;
                    if (tileTypeSigned < importance.Length && importance[tileTypeSigned])
                    {
                        data.FrameX = reader.ReadInt16();
                        data.FrameY = reader.ReadInt16();
                        if (data.Type == 144)
                        {
                            data.FrameY = 0;
                        }
                    }
                    else
                    {
                        data.FrameX = -1;
                        data.FrameY = -1;
                    }

                    if ((b2 & 8) == 8)
                    {
                        byte blockColor = reader.ReadByte();
                        data.STileHeader = (ushort)((data.STileHeader & 0xFFE0) | (blockColor & 0x1F));
                    }
                }

                if ((b4 & 4) == 4)
                {
                    ushort wall = reader.ReadByte();
                    data.Wall = wall >= wallIdCount ? (ushort)0 : wall;
                    if ((b2 & 0x10) == 16)
                    {
                        byte wallColor = reader.ReadByte();
                        data.BTileHeader = (byte)((data.BTileHeader & 0xE0) | (wallColor & 0x1F));
                    }
                }

                byte liqBits = (byte)((b4 & 0x18) >> 3);
                if (liqBits != 0)
                {
                    data.Liquid = reader.ReadByte();
                    if ((b2 & 0x80) == 128)
                    {
                        data.BTileHeader = (byte)((data.BTileHeader & 0x9F) | 0x60); // shimmer
                    }
                    else if (liqBits > 1)
                    {
                        if (liqBits == 2)
                        {
                            data.BTileHeader = (byte)((data.BTileHeader & 0x9F) | 0x20); // lava
                        }
                        else
                        {
                            data.BTileHeader = (byte)((data.BTileHeader & 0x9F) | 0x40); // honey
                        }
                    }
                }

                if (b > 1)
                {
                    if ((b & 2) == 2) data.STileHeader |= 0x80;
                    if ((b & 4) == 4) data.STileHeader |= 0x100;
                    if ((b & 8) == 8) data.STileHeader |= 0x200;

                    byte slopeEnc = (byte)((b & 0x70) >> 4);
                    if (slopeEnc != 0 && data.Type < saveSlopes.Length && saveSlopes[data.Type])
                    {
                        if (slopeEnc == 1)
                        {
                            data.STileHeader |= 0x400; // halfBrick
                        }
                        else
                        {
                            data.STileHeader = (ushort)((data.STileHeader & 0x8FFF) | (((slopeEnc - 1) & 0x07) << 12));
                        }
                    }
                }

                if (b2 > 1)
                {
                    if ((b2 & 2) == 2) data.STileHeader |= 0x800; // actuator
                    if ((b2 & 4) == 4) data.STileHeader |= 0x40;  // inActive
                    if ((b2 & 0x20) == 32) data.BTileHeader |= 0x80; // wire4
                    if ((b2 & 0x40) == 64)
                    {
                        byte wallHi = reader.ReadByte();
                        ushort wall = (ushort)((wallHi << 8) | data.Wall);
                        data.Wall = wall >= wallIdCount ? (ushort)0 : wall;
                    }
                }

                if (b3 > 1)
                {
                    if ((b3 & 2) == 2) data.BTileHeader3 |= 0x20;    // invisibleBlock
                    if ((b3 & 4) == 4) data.BTileHeader3 |= 0x40;    // invisibleWall
                    if ((b3 & 8) == 8) data.BTileHeader3 |= 0x80;    // fullbrightBlock
                    if ((b3 & 0x10) == 16) data.STileHeader |= 0x8000; // fullbrightWall
                }

                int rle = (byte)((b4 & 0xC0) >> 6) switch
                {
                    0 => 0,
                    1 => reader.ReadByte(),
                    _ => reader.ReadInt16()
                };

                if (tileTypeSigned != -1 && tileCounts is not null && (uint)tileTypeSigned < (uint)tileCounts.Length)
                {
                    if ((double)y <= worldSurface)
                    {
                        if ((double)(y + rle) <= worldSurface)
                        {
                            tileCounts[tileTypeSigned] += (rle + 1) * 5;
                        }
                        else
                        {
                            int above = (int)(worldSurface - (double)y + 1.0);
                            int below = rle + 1 - above;
                            tileCounts[tileTypeSigned] += above * 5 + below;
                        }
                    }
                    else
                    {
                        tileCounts[tileTypeSigned] += rle + 1;
                    }
                }

                buffer[colBase + y] = data;
                if (rle > 0)
                {
                    buffer.AsSpan(colBase + y + 1, rle).Fill(data);
                    y += rle;
                }
            }
        }
    }
}
