using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Engine.Otapi.TileStorage;

/// <summary>
/// Clean-room ITile accessor referencing a single linear slot inside CompactTileStorage's
/// contiguous CompactTileData[] buffer. Immutable (buffer, index) identity guarantees zero
/// aliasing when Terraria or plugins hold multiple neighbor ITile references simultaneously.
/// </summary>
public sealed class CompactTileHandle : ITile
{
    private readonly CompactTileData[] _buffer;
    private readonly int _index;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal CompactTileHandle(CompactTileData[] buffer, int index)
    {
        _buffer = buffer;
        _index = index;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool PointsTo(CompactTileData[] buffer, int index) =>
        ReferenceEquals(_buffer, buffer) && _index == index;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref CompactTileData DataRef() => ref _buffer[_index];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal CompactTileData ReadCopy() => _buffer[_index];

    public ushort type
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer[_index].Type;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => _buffer[_index].Type = value;
    }

    public ushort wall
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer[_index].Wall;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => _buffer[_index].Wall = value;
    }

    public byte liquid
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer[_index].Liquid;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => _buffer[_index].Liquid = value;
    }

    public ushort sTileHeader
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer[_index].STileHeader;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => _buffer[_index].STileHeader = value;
    }

    public byte bTileHeader
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer[_index].BTileHeader;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => _buffer[_index].BTileHeader = value;
    }

    public byte bTileHeader2
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer[_index].BTileHeader2;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => _buffer[_index].BTileHeader2 = value;
    }

    public byte bTileHeader3
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer[_index].BTileHeader3;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => _buffer[_index].BTileHeader3 = value;
    }

    public short frameX
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer[_index].FrameX;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => _buffer[_index].FrameX = value;
    }

    public short frameY
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer[_index].FrameY;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => _buffer[_index].FrameY = value;
    }

    public int collisionType
    {
        get
        {
            if (!active())
            {
                return 0;
            }

            if (halfBrick())
            {
                return 2;
            }

            byte sl = slope();
            if (sl > 0)
            {
                return 2 + sl;
            }

            ushort t = _buffer[_index].Type;
            if (!string.IsNullOrEmpty(Terraria.Program.SavePath))
            {
                bool[]? solid = Main.tileSolid;
                bool[]? solidTop = Main.tileSolidTop;
                if (solid is not null && solidTop is not null && t < solid.Length && t < solidTop.Length &&
                    solid[t] && !solidTop[t])
                {
                    return 1;
                }
            }

            return -1;
        }
    }

    public object Clone()
    {
        // Detached copy so mutations to the clone never modify the backing world buffer.
        var detached = new Tile();
        _buffer[_index].CopyTo(detached);
        return detached;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearEverything() => _buffer[_index] = default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearTile()
    {
        ClearSlope();
        active(false);
        inActive(false);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearSlope()
    {
        slope(0);
        halfBrick(false);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearTileAndPaint()
    {
        ClearTile();
        ClearBlockPaintAndCoating();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CopyFrom(ITile from)
    {
        if (from is CompactTileHandle handle)
        {
            _buffer[_index] = handle._buffer[handle._index];
            return;
        }

        _buffer[_index].CopyFrom(from);
    }

    public bool isTheSameAs(ITile compTile)
    {
        if (compTile is null)
        {
            return false;
        }

        bool[]? frameImportant = !string.IsNullOrEmpty(Terraria.Program.SavePath) ? Main.tileFrameImportant : null;
        ref readonly CompactTileData d = ref _buffer[_index];

        if (compTile is CompactTileHandle other)
        {
            return CompactTileData.IsTheSameAs(in d, in other._buffer[other._index], frameImportant);
        }

        if (d.STileHeader != compTile.sTileHeader)
        {
            return false;
        }

        if ((d.STileHeader & 0x20) == 0x20)
        {
            if (d.Type != compTile.type)
            {
                return false;
            }

            if (frameImportant is not null && d.Type < frameImportant.Length && frameImportant[d.Type] &&
                (d.FrameX != compTile.frameX || d.FrameY != compTile.frameY))
            {
                return false;
            }
        }

        if (d.Wall != compTile.wall || d.Liquid != compTile.liquid)
        {
            return false;
        }

        if (compTile.liquid == 0)
        {
            if (wallColor() != compTile.wallColor())
            {
                return false;
            }

            if (wire4() != compTile.wire4())
            {
                return false;
            }
        }
        else if (d.BTileHeader != compTile.bTileHeader)
        {
            return false;
        }

        if (invisibleBlock() != compTile.invisibleBlock() ||
            invisibleWall() != compTile.invisibleWall() ||
            fullbrightBlock() != compTile.fullbrightBlock() ||
            fullbrightWall() != compTile.fullbrightWall())
        {
            return false;
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int blockType()
    {
        if (halfBrick())
        {
            return 1;
        }

        int sl = slope();
        return sl > 0 ? sl + 1 : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void liquidType(int liquidType)
    {
        switch (liquidType)
        {
            case 0:
                _buffer[_index].BTileHeader &= 0x9F;
                break;
            case 1:
                lava(true);
                break;
            case 2:
                honey(true);
                break;
            case 3:
                shimmer(true);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte liquidType() => (byte)((_buffer[_index].BTileHeader & 0x60) >> 5);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool nactive() => (_buffer[_index].STileHeader & 0x60) == 0x20;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ResetToType(ushort tileType)
    {
        ref CompactTileData d = ref _buffer[_index];
        d.Liquid = 0;
        d.STileHeader = 0x20;
        d.BTileHeader = 0;
        d.BTileHeader2 = 0;
        d.BTileHeader3 = 0;
        d.FrameX = 0;
        d.FrameY = 0;
        d.Type = tileType;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearMetadata()
    {
        ref CompactTileData d = ref _buffer[_index];
        d.Liquid = 0;
        d.STileHeader = 0;
        d.BTileHeader = 0;
        d.BTileHeader2 = 0;
        d.BTileHeader3 = 0;
        d.FrameX = 0;
        d.FrameY = 0;
    }

    public Color actColor(Color oldColor)
    {
        if (!inActive())
        {
            return oldColor;
        }

        const double scale = 0.4;
        return new Color(
            (byte)(scale * oldColor.R),
            (byte)(scale * oldColor.G),
            (byte)(scale * oldColor.B),
            oldColor.A);
    }

    public void actColor(ref Vector3 oldColor)
    {
        if (inActive())
        {
            oldColor *= 0.4f;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool topSlope()
    {
        byte sl = slope();
        return sl == 1 || sl == 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool bottomSlope()
    {
        byte sl = slope();
        return sl == 3 || sl == 4;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool leftSlope()
    {
        byte sl = slope();
        return sl == 2 || sl == 4;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool rightSlope()
    {
        byte sl = slope();
        return sl == 1 || sl == 3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasSameSlope(ITile tile) =>
        (_buffer[_index].STileHeader & 0x7400) == (tile.sTileHeader & 0x7400);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte wallColor() => (byte)(_buffer[_index].BTileHeader & 0x1F);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void wallColor(byte wallColor) =>
        _buffer[_index].BTileHeader = (byte)((_buffer[_index].BTileHeader & 0xE0) | (wallColor & 0x1F));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool lava() => (_buffer[_index].BTileHeader & 0x60) == 0x20;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void lava(bool lava)
    {
        ref byte h = ref _buffer[_index].BTileHeader;
        h = lava ? (byte)((h & 0x9F) | 0x20) : (byte)(h & 0xDF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool honey() => (_buffer[_index].BTileHeader & 0x60) == 0x40;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void honey(bool honey)
    {
        ref byte h = ref _buffer[_index].BTileHeader;
        h = honey ? (byte)((h & 0x9F) | 0x40) : (byte)(h & 0xBF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool shimmer() => (_buffer[_index].BTileHeader & 0x60) == 0x60;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void shimmer(bool shimmer)
    {
        ref byte h = ref _buffer[_index].BTileHeader;
        h = shimmer ? (byte)((h & 0x9F) | 0x60) : (byte)(h & 0x9F);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool water() => liquidType() == 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool anyWater() => _buffer[_index].Liquid > 0 && water();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool anyLava() => _buffer[_index].Liquid > 0 && lava();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool anyHoney() => _buffer[_index].Liquid > 0 && honey();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool anyShimmer() => _buffer[_index].Liquid > 0 && shimmer();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool wire4() => (_buffer[_index].BTileHeader & 0x80) == 0x80;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void wire4(bool wire4)
    {
        ref byte h = ref _buffer[_index].BTileHeader;
        h = wire4 ? (byte)(h | 0x80) : (byte)(h & 0x7F);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int wallFrameX() => (_buffer[_index].BTileHeader2 & 0x0F) * 36;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void wallFrameX(int wallFrameX) =>
        _buffer[_index].BTileHeader2 = (byte)((_buffer[_index].BTileHeader2 & 0xF0) | ((wallFrameX / 36) & 0x0F));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte frameNumber() => (byte)((_buffer[_index].BTileHeader2 & 0x30) >> 4);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void frameNumber(byte frameNumber) =>
        _buffer[_index].BTileHeader2 = (byte)((_buffer[_index].BTileHeader2 & 0xCF) | ((frameNumber & 0x03) << 4));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte wallFrameNumber() => (byte)((_buffer[_index].BTileHeader2 & 0xC0) >> 6);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void wallFrameNumber(byte wallFrameNumber) =>
        _buffer[_index].BTileHeader2 = (byte)((_buffer[_index].BTileHeader2 & 0x3F) | ((wallFrameNumber & 0x03) << 6));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int wallFrameY() => (_buffer[_index].BTileHeader3 & 0x07) * 36;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void wallFrameY(int wallFrameY) =>
        _buffer[_index].BTileHeader3 = (byte)((_buffer[_index].BTileHeader3 & 0xF8) | ((wallFrameY / 36) & 0x07));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool checkingLiquid() => (_buffer[_index].BTileHeader3 & 0x08) == 0x08;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void checkingLiquid(bool checkingLiquid)
    {
        ref byte h = ref _buffer[_index].BTileHeader3;
        h = checkingLiquid ? (byte)(h | 0x08) : (byte)(h & 0xF7);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool skipLiquid() => (_buffer[_index].BTileHeader3 & 0x10) == 0x10;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void skipLiquid(bool skipLiquid)
    {
        ref byte h = ref _buffer[_index].BTileHeader3;
        h = skipLiquid ? (byte)(h | 0x10) : (byte)(h & 0xEF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool invisibleBlock() => (_buffer[_index].BTileHeader3 & 0x20) == 0x20;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void invisibleBlock(bool invisibleBlock)
    {
        ref byte h = ref _buffer[_index].BTileHeader3;
        h = invisibleBlock ? (byte)(h | 0x20) : (byte)(h & 0xDF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool invisibleWall() => (_buffer[_index].BTileHeader3 & 0x40) == 0x40;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void invisibleWall(bool invisibleWall)
    {
        ref byte h = ref _buffer[_index].BTileHeader3;
        h = invisibleWall ? (byte)(h | 0x40) : (byte)(h & 0xBF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool fullbrightBlock() => (_buffer[_index].BTileHeader3 & 0x80) == 0x80;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void fullbrightBlock(bool fullbrightBlock)
    {
        ref byte h = ref _buffer[_index].BTileHeader3;
        h = fullbrightBlock ? (byte)(h | 0x80) : (byte)(h & 0x7F);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte color() => (byte)(_buffer[_index].STileHeader & 0x1F);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void color(byte color) =>
        _buffer[_index].STileHeader = (ushort)((_buffer[_index].STileHeader & 0xFFE0) | (color & 0x1F));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool active() => (_buffer[_index].STileHeader & 0x20) == 0x20;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void active(bool active)
    {
        ref ushort h = ref _buffer[_index].STileHeader;
        h = active ? (ushort)(h | 0x20) : (ushort)(h & 0xFFDF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool inActive() => (_buffer[_index].STileHeader & 0x40) == 0x40;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void inActive(bool inActive)
    {
        ref ushort h = ref _buffer[_index].STileHeader;
        h = inActive ? (ushort)(h | 0x40) : (ushort)(h & 0xFFBF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool wire() => (_buffer[_index].STileHeader & 0x80) == 0x80;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void wire(bool wire)
    {
        ref ushort h = ref _buffer[_index].STileHeader;
        h = wire ? (ushort)(h | 0x80) : (ushort)(h & 0xFF7F);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool wire2() => (_buffer[_index].STileHeader & 0x100) == 0x100;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void wire2(bool wire2)
    {
        ref ushort h = ref _buffer[_index].STileHeader;
        h = wire2 ? (ushort)(h | 0x100) : (ushort)(h & 0xFEFF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool wire3() => (_buffer[_index].STileHeader & 0x200) == 0x200;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void wire3(bool wire3)
    {
        ref ushort h = ref _buffer[_index].STileHeader;
        h = wire3 ? (ushort)(h | 0x200) : (ushort)(h & 0xFDFF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool halfBrick() => (_buffer[_index].STileHeader & 0x400) == 0x400;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void halfBrick(bool halfBrick)
    {
        ref ushort h = ref _buffer[_index].STileHeader;
        h = halfBrick ? (ushort)(h | 0x400) : (ushort)(h & 0xFBFF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool actuator() => (_buffer[_index].STileHeader & 0x800) == 0x800;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void actuator(bool actuator)
    {
        ref ushort h = ref _buffer[_index].STileHeader;
        h = actuator ? (ushort)(h | 0x800) : (ushort)(h & 0xF7FF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte slope() => (byte)((_buffer[_index].STileHeader & 0x7000) >> 12);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void slope(byte slope) =>
        _buffer[_index].STileHeader = (ushort)((_buffer[_index].STileHeader & 0x8FFF) | ((slope & 0x07) << 12));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool fullbrightWall() => (_buffer[_index].STileHeader & 0x8000) == 0x8000;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void fullbrightWall(bool fullbrightWall)
    {
        ref ushort h = ref _buffer[_index].STileHeader;
        h = fullbrightWall ? (ushort)(h | 0x8000) : (ushort)(h & 0x7FFF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool anyWire() =>
        (_buffer[_index].STileHeader & 0x380) != 0 || (_buffer[_index].BTileHeader & 0x80) != 0;

    public void Clear(TileDataType types)
    {
        if ((types & TileDataType.Tile) != 0)
        {
            type = 0;
            active(false);
            frameX = 0;
            frameY = 0;
        }

        if ((types & TileDataType.Wall) != 0)
        {
            wall = 0;
            wallFrameX(0);
            wallFrameY(0);
        }

        if ((types & TileDataType.TilePaint) != 0)
        {
            ClearBlockPaintAndCoating();
        }

        if ((types & TileDataType.WallPaint) != 0)
        {
            ClearWallPaintAndCoating();
        }

        if ((types & TileDataType.Liquid) != 0)
        {
            liquid = 0;
            liquidType(0);
            checkingLiquid(false);
        }

        if ((types & TileDataType.Slope) != 0)
        {
            slope(0);
            halfBrick(false);
        }

        if ((types & TileDataType.Wiring) != 0)
        {
            wire(false);
            wire2(false);
            wire3(false);
            wire4(false);
        }

        if ((types & TileDataType.Actuator) != 0)
        {
            actuator(false);
            inActive(false);
        }
    }

    public void CopyPaintAndCoating(ITile other)
    {
        color(other.color());
        invisibleBlock(other.invisibleBlock());
        fullbrightBlock(other.fullbrightBlock());
    }

    public TileColorCache BlockColorAndCoating() => new()
    {
        Color = color(),
        FullBright = fullbrightBlock(),
        Invisible = invisibleBlock()
    };

    public TileColorCache WallColorAndCoating() => new()
    {
        Color = wallColor(),
        FullBright = fullbrightWall(),
        Invisible = invisibleWall()
    };

    public void UseBlockColors(TileColorCache cache) => cache.ApplyToBlock(this);

    public void UseWallColors(TileColorCache cache) => cache.ApplyToWall(this);

    public void ClearBlockPaintAndCoating()
    {
        color(0);
        fullbrightBlock(false);
        invisibleBlock(false);
    }

    public void ClearWallPaintAndCoating()
    {
        wallColor(0);
        fullbrightWall(false);
        invisibleWall(false);
    }

    public override string ToString() =>
        $"Tile Type:{type} Active:{active()} Wall:{wall} Slope:{slope()} fX:{frameX} fY:{frameY}";
}
