using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Terraria;

namespace Boulder.Engine.Otapi.TileStorage;

/// <summary>
/// Clean-room 14-byte blittable value-type representation of every primitive field on Terraria.ITile.
/// Contains zero managed object references so the .NET GC never scans tile arrays during Gen2 sweeps.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2)]
public struct CompactTileData : IEquatable<CompactTileData>
{
    public ushort Type;
    public ushort Wall;
    public ushort STileHeader;
    public short FrameX;
    public short FrameY;
    public byte Liquid;
    public byte BTileHeader;
    public byte BTileHeader2;
    public byte BTileHeader3;

    public static int ByteSize => Unsafe.SizeOf<CompactTileData>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CopyFrom(ITile source)
    {
        Type = source.type;
        Wall = source.wall;
        Liquid = source.liquid;
        STileHeader = source.sTileHeader;
        BTileHeader = source.bTileHeader;
        BTileHeader2 = source.bTileHeader2;
        BTileHeader3 = source.bTileHeader3;
        FrameX = source.frameX;
        FrameY = source.frameY;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void CopyTo(ITile target)
    {
        target.type = Type;
        target.wall = Wall;
        target.liquid = Liquid;
        target.sTileHeader = STileHeader;
        target.bTileHeader = BTileHeader;
        target.bTileHeader2 = BTileHeader2;
        target.bTileHeader3 = BTileHeader3;
        target.frameX = FrameX;
        target.frameY = FrameY;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTheSameAs(in CompactTileData a, in CompactTileData b, bool[]? tileFrameImportant)
    {
        if (a.STileHeader != b.STileHeader)
        {
            return false;
        }

        if ((a.STileHeader & 0x20) == 0x20)
        {
            if (a.Type != b.Type)
            {
                return false;
            }

            if (tileFrameImportant is not null && a.Type < tileFrameImportant.Length && tileFrameImportant[a.Type] &&
                (a.FrameX != b.FrameX || a.FrameY != b.FrameY))
            {
                return false;
            }
        }

        if (a.Wall != b.Wall || a.Liquid != b.Liquid)
        {
            return false;
        }

        if (b.Liquid == 0)
        {
            // Compare wallColor (bits 0..4 = 0x1F) and wire4 (bit 7 = 0x80) in one bitwise check.
            if (((a.BTileHeader ^ b.BTileHeader) & 0x9F) != 0)
            {
                return false;
            }
        }
        else if (a.BTileHeader != b.BTileHeader)
        {
            return false;
        }

        // Compare invisibleBlock (bit 5), invisibleWall (bit 6), fullbrightBlock (bit 7).
        // Note: fullbrightWall (bit 15 of STileHeader) was already verified equal above.
        return ((a.BTileHeader3 ^ b.BTileHeader3) & 0xE0) == 0;
    }

    public readonly bool Equals(CompactTileData other) =>
        Type == other.Type &&
        Wall == other.Wall &&
        STileHeader == other.STileHeader &&
        FrameX == other.FrameX &&
        FrameY == other.FrameY &&
        Liquid == other.Liquid &&
        BTileHeader == other.BTileHeader &&
        BTileHeader2 == other.BTileHeader2 &&
        BTileHeader3 == other.BTileHeader3;

    public override readonly bool Equals(object? obj) => obj is CompactTileData other && Equals(other);

    public override readonly int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Type);
        hc.Add(Wall);
        hc.Add(STileHeader);
        hc.Add(FrameX);
        hc.Add(FrameY);
        hc.Add(Liquid);
        hc.Add(BTileHeader);
        hc.Add(BTileHeader2);
        hc.Add(BTileHeader3);
        return hc.ToHashCode();
    }
}
