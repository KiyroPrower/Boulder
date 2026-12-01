namespace Boulder.Protocol.Packets;

public readonly record struct TileEditPacket(byte Action, short TileX, short TileY, short Data, byte Flags);

public readonly record struct PlayerInfoHeader(byte PlayerId, byte SkinVariant, byte Hair, string Name);

public readonly record struct ConnectRequestPacket(string VersionString);

public readonly record struct ClientUuidPacket(string Uuid);

public readonly record struct PlayerSlotPacket(
    byte PlayerId,
    short Slot,
    short Stack,
    byte Prefix,
    short ItemType,
    bool Favorited);

public static class CommonPacketParsers
{
    public static bool TryParseTileEdit(ReadOnlySpan<byte> payload, out TileEditPacket packet)
    {
        var reader = new SpanPacketReader(payload);
        if (!reader.TryReadByte(out byte action) ||
            !reader.TryReadInt16(out short x) ||
            !reader.TryReadInt16(out short y) ||
            !reader.TryReadInt16(out short data) ||
            !reader.TryReadByte(out byte flags))
        {
            packet = default;
            return false;
        }

        packet = new TileEditPacket(action, x, y, data, flags);
        return true;
    }

    public static bool TryParseConnectRequest(ReadOnlySpan<byte> payload, out ConnectRequestPacket packet)
    {
        var reader = new SpanPacketReader(payload);
        if (!reader.TryReadString(out string version, maxByteLength: 64))
        {
            packet = default;
            return false;
        }

        packet = new ConnectRequestPacket(version);
        return true;
    }

    public static bool TryParsePlayerInfoHeader(ReadOnlySpan<byte> payload, out PlayerInfoHeader packet)
    {
        var reader = new SpanPacketReader(payload);
        if (!reader.TryReadByte(out byte playerId) ||
            !reader.TryReadByte(out byte skinVariant) ||
            !reader.TryReadByte(out byte hair) ||
            !reader.TryReadString(out string name, maxByteLength: 64))
        {
            packet = default;
            return false;
        }

        packet = new PlayerInfoHeader(playerId, skinVariant, hair, name);
        return true;
    }

    public static bool TryParseClientUuid(ReadOnlySpan<byte> payload, out ClientUuidPacket packet)
    {
        var reader = new SpanPacketReader(payload);
        if (!reader.TryReadString(out string uuid, maxByteLength: 128))
        {
            packet = default;
            return false;
        }

        packet = new ClientUuidPacket(uuid);
        return true;
    }

    public static bool TryParsePlayerSlot(ReadOnlySpan<byte> payload, out PlayerSlotPacket packet)
    {
        var reader = new SpanPacketReader(payload);
        if (!reader.TryReadByte(out byte playerId) ||
            !reader.TryReadInt16(out short slot) ||
            !reader.TryReadInt16(out short stack) ||
            !reader.TryReadByte(out byte prefix) ||
            !reader.TryReadInt16(out short itemType))
        {
            packet = default;
            return false;
        }

        bool favorited = reader.TryReadByte(out byte flags) && (flags & 1) != 0;
        packet = new PlayerSlotPacket(playerId, slot, stack, prefix, itemType, favorited);
        return true;
    }
}
