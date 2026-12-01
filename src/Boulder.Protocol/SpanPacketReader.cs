using System.Buffers.Binary;
using System.Text;

namespace Boulder.Protocol;

/// <summary>
/// Zero-allocation stack-only binary reader for Terraria packet payloads.
/// </summary>
public ref struct SpanPacketReader
{
    private readonly ReadOnlySpan<byte> _buffer;
    private int _position;

    public SpanPacketReader(ReadOnlySpan<byte> buffer)
    {
        _buffer = buffer;
        _position = 0;
    }

    public int Position => _position;
    public int Length => _buffer.Length;
    public int Remaining => _buffer.Length - _position;
    public bool IsEnd => _position >= _buffer.Length;

    public bool TryReadByte(out byte value)
    {
        if (Remaining < 1)
        {
            value = 0;
            return false;
        }

        value = _buffer[_position++];
        return true;
    }

    public byte ReadByte()
    {
        if (!TryReadByte(out byte v))
        {
            throw new EndOfStreamException("Unexpected end of packet buffer while reading byte.");
        }

        return v;
    }

    public bool ReadBoolean() => ReadByte() != 0;

    public bool TryReadInt16(out short value)
    {
        if (Remaining < 2)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadInt16LittleEndian(_buffer.Slice(_position, 2));
        _position += 2;
        return true;
    }

    public short ReadInt16()
    {
        if (!TryReadInt16(out short v))
        {
            throw new EndOfStreamException("Unexpected end of packet buffer while reading Int16.");
        }

        return v;
    }

    public ushort ReadUInt16()
    {
        if (Remaining < 2)
        {
            throw new EndOfStreamException("Unexpected end of packet buffer while reading UInt16.");
        }

        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(_buffer.Slice(_position, 2));
        _position += 2;
        return value;
    }

    public int ReadInt32()
    {
        if (Remaining < 4)
        {
            throw new EndOfStreamException("Unexpected end of packet buffer while reading Int32.");
        }

        int value = BinaryPrimitives.ReadInt32LittleEndian(_buffer.Slice(_position, 4));
        _position += 4;
        return value;
    }

    public float ReadSingle()
    {
        if (Remaining < 4)
        {
            throw new EndOfStreamException("Unexpected end of packet buffer while reading Single.");
        }

        float value = BinaryPrimitives.ReadSingleLittleEndian(_buffer.Slice(_position, 4));
        _position += 4;
        return value;
    }

    public int Read7BitEncodedInt()
    {
        int result = 0;
        int shift = 0;
        for (int i = 0; i < 5; i++)
        {
            byte b = ReadByte();
            result |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return result;
            }

            shift += 7;
        }

        throw new FormatException("Malformed 7-bit encoded integer in packet.");
    }

    public bool TryReadString(out string value, int maxByteLength = 4096)
    {
        int savedPos = _position;
        try
        {
            int byteLen = Read7BitEncodedInt();
            if (byteLen < 0 || byteLen > maxByteLength || Remaining < byteLen)
            {
                _position = savedPos;
                value = string.Empty;
                return false;
            }

            value = byteLen == 0
                ? string.Empty
                : Encoding.UTF8.GetString(_buffer.Slice(_position, byteLen));
            _position += byteLen;
            return true;
        }
        catch
        {
            _position = savedPos;
            value = string.Empty;
            return false;
        }
    }

    public string ReadString(int maxByteLength = 4096)
    {
        if (!TryReadString(out string s, maxByteLength))
        {
            throw new FormatException("Failed to read length-prefixed UTF-8 string from packet.");
        }

        return s;
    }

    public ReadOnlySpan<byte> ReadBytes(int count)
    {
        if (count < 0 || Remaining < count)
        {
            throw new EndOfStreamException($"Cannot read {count} bytes; only {Remaining} remaining.");
        }

        ReadOnlySpan<byte> slice = _buffer.Slice(_position, count);
        _position += count;
        return slice;
    }
}
