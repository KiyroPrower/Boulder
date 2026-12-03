using System.Buffers.Binary;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.AdditionalPylons;

internal static class PylonPacketParser
{
    private const int PlaceTileEntityPayloadLength = 5;
    private const int PlayerUpdateSelectedSlotOffset = 5;
    private const int TileRectHeaderLength = 7;
    private const byte PylonWidth = 3;
    private const byte PylonHeight = 4;

    internal static bool TryReadPlaceTileEntity(ReadOnlySpan<byte> payload, out short x, out short y, out byte entityType)
    {
        x = 0;
        y = 0;
        entityType = 0;

        if (payload.Length < PlaceTileEntityPayloadLength)
        {
            return false;
        }

        x = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0, 2));
        y = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(2, 2));
        entityType = payload[4];
        return true;
    }

    internal static bool TryReadSelectedSlot(ReadOnlySpan<byte> payload, out int selectedSlot)
    {
        if (payload.Length <= PlayerUpdateSelectedSlotOffset)
        {
            selectedSlot = -1;
            return false;
        }

        selectedSlot = payload[PlayerUpdateSelectedSlotOffset];
        return true;
    }

    /// <summary>
    /// Validates whether a Packet 20 (TileSendSquare) payload is a 3x4 rectangle composed solely of TeleportationPylon tiles.
    /// Follows Terraria 1.4.6.1 MessageBuffer.GetData case 20 wire order.
    /// </summary>
    internal static bool IsPylonTileRect(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < TileRectHeaderLength)
        {
            return false;
        }

        if (payload[4] != PylonWidth || payload[5] != PylonHeight)
        {
            return false;
        }

        int offset = TileRectHeaderLength;
        for (int i = 0; i < PylonWidth * PylonHeight; i++)
        {
            if (!TryAdvancePylonTile(payload, ref offset))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryAdvancePylonTile(ReadOnlySpan<byte> payload, ref int offset)
    {
        if (offset + 3 > payload.Length)
        {
            return false;
        }

        byte flags1 = payload[offset++];
        byte flags2 = payload[offset++];
        offset++; // flags3 (fullbright / invisible)

        if ((flags2 & 0x04) != 0)
        {
            offset += 1; // tile paint color
        }

        if ((flags2 & 0x08) != 0)
        {
            offset += 1; // wall paint color
        }

        bool isActive = (flags1 & 0x01) != 0;
        if (!isActive || offset + 2 > payload.Length)
        {
            return false;
        }

        ushort tileType = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(offset, 2));
        offset += 2;
        if (tileType != TileID.TeleportationPylon)
        {
            return false;
        }

        if (tileType < Main.tileFrameImportant.Length && Main.tileFrameImportant[tileType])
        {
            offset += 4; // frameX (2) + frameY (2)
        }

        if ((flags1 & 0x04) != 0)
        {
            offset += 2; // wall type
        }

        if ((flags1 & 0x08) != 0)
        {
            offset += 2; // liquid + liquidType
        }

        return offset <= payload.Length;
    }
}
