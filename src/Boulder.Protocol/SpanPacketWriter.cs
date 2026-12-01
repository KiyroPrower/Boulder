using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace Boulder.Protocol;

/// <summary>
/// ArrayPool-backed Terraria framed packet builder (2-byte LE length prefix + 1-byte PacketId + payload).
/// </summary>
public sealed class SpanPacketWriter : IDisposable
{
    private byte[] _buffer;
    private int _position;
    private bool _disposed;

    public SpanPacketWriter(PacketId packetId, int initialCapacity = 256)
    {
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(16, initialCapacity));
        _position = 3; // Reserve 2 bytes for length + 1 byte for PacketId
        _buffer[2] = (byte)packetId;
    }

    public int Length => _position;

    public void WriteByte(byte value)
    {
        EnsureCapacity(1);
        _buffer[_position++] = value;
    }

    public void WriteBoolean(bool value) => WriteByte(value ? (byte)1 : (byte)0);

    public void WriteInt16(short value)
    {
        EnsureCapacity(2);
        BinaryPrimitives.WriteInt16LittleEndian(_buffer.AsSpan(_position, 2), value);
        _position += 2;
    }

    public void WriteUInt16(ushort value)
    {
        EnsureCapacity(2);
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(_position, 2), value);
        _position += 2;
    }

    public void WriteInt32(int value)
    {
        EnsureCapacity(4);
        BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(_position, 4), value);
        _position += 4;
    }

    public void WriteSingle(float value)
    {
        EnsureCapacity(4);
        BinaryPrimitives.WriteSingleLittleEndian(_buffer.AsSpan(_position, 4), value);
        _position += 4;
    }

    public void WriteString(string value)
    {
        int byteCount = Encoding.UTF8.GetByteCount(value);
        Write7BitEncodedInt(byteCount);
        EnsureCapacity(byteCount);
        Encoding.UTF8.GetBytes(value.AsSpan(), _buffer.AsSpan(_position, byteCount));
        _position += byteCount;
    }

    public void WriteBytes(ReadOnlySpan<byte> data)
    {
        EnsureCapacity(data.Length);
        data.CopyTo(_buffer.AsSpan(_position));
        _position += data.Length;
    }

    /// <summary>
    /// Finalizes the 2-byte little-endian Terraria packet length header and returns a copy.
    /// </summary>
    public byte[] ToFramedArray()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_position > ushort.MaxValue)
        {
            throw new InvalidOperationException($"Terraria packet length {_position} exceeds maximum 65535 bytes.");
        }

        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(0, 2), (ushort)_position);
        byte[] result = new byte[_position];
        Buffer.BlockCopy(_buffer, 0, result, 0, _position);
        return result;
    }

    public ReadOnlySpan<byte> AsFramedSpan()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(0, 2), (ushort)_position);
        return _buffer.AsSpan(0, _position);
    }

    private void Write7BitEncodedInt(int value)
    {
        uint v = (uint)value;
        while (v >= 0x80)
        {
            WriteByte((byte)(v | 0x80));
            v >>= 7;
        }

        WriteByte((byte)v);
    }

    private void EnsureCapacity(int additional)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int needed = _position + additional;
        if (needed <= _buffer.Length)
        {
            return;
        }

        int newSize = Math.Max(_buffer.Length * 2, needed);
        byte[] next = ArrayPool<byte>.Shared.Rent(newSize);
        Buffer.BlockCopy(_buffer, 0, next, 0, _position);
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = next;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = Array.Empty<byte>();
    }
}
