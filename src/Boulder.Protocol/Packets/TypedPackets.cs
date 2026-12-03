using System.Buffers.Binary;

namespace Boulder.Protocol.Packets;

// Layouts verified against the Terraria.MessageBuffer.GetData reader sequence in OTAPI 3.3.15 (Terraria 1.4.6.1).

/// <summary>Packet 35. Heal effect.</summary>
public readonly record struct PlayerHealPacket(byte PlayerId, short Amount);

/// <summary>Packet 30. PvP toggle.</summary>
public readonly record struct PvpTogglePacket(byte PlayerId, bool Enabled);

/// <summary>Packets 45. Team change.</summary>
public readonly record struct PlayerTeamPacket(byte PlayerId, byte Team);

/// <summary>Packet 48. Liquid set.</summary>
public readonly record struct LiquidSetPacket(short TileX, short TileY, byte Amount, byte LiquidType);

/// <summary>Packet 55. Buff applied to a player.</summary>
public readonly record struct PlayerAddBuffPacket(byte TargetPlayerId, ushort BuffType, int DurationTicks);

/// <summary>Packets 31, 46 and 59: a single tile coordinate.</summary>
public readonly record struct TilePointPacket(short TileX, short TileY);

/// <summary>Packet 79. Multi-tile object placement.</summary>
public readonly record struct PlaceObjectPacket(short TileX, short TileY, short TileType, short Style, byte Alternate);

public delegate bool PacketParser<T>(ReadOnlySpan<byte> payload, out T packet) where T : struct;

/// <summary>Patches typed fields over the original payload, preserving every byte the struct does not model.</summary>
public delegate void PacketPatcher<T>(in T packet, Span<byte> payload) where T : struct;

/// <summary>Parser and in-place patcher for a typed packet struct.</summary>
public sealed record PacketCodec<T>(PacketId[] PacketIds, PacketParser<T> TryParse, PacketPatcher<T>? Patch) where T : struct;

/// <summary>Registry of the packet structs Boulder can read (and, when <c>Patch</c> is set, rewrite).</summary>
public static class PacketCodecs
{
    private static readonly Dictionary<Type, object> Codecs = new();

    static PacketCodecs()
    {
        Add<TileEditPacket>(CommonPacketParsers.TryParseTileEdit, static (in TileEditPacket p, Span<byte> b) =>
        {
            b[0] = p.Action;
            I16(b, 1, p.TileX);
            I16(b, 3, p.TileY);
            I16(b, 5, p.Data);
            b[7] = p.Flags;
        }, PacketId.TileEdit);

        Add<PlayerSlotPacket>(CommonPacketParsers.TryParsePlayerSlot, static (in PlayerSlotPacket p, Span<byte> b) =>
        {
            // PlayerId and Slot are identity fields and are never rewritten.
            I16(b, 3, p.Stack);
            b[5] = p.Prefix;
            I16(b, 6, p.ItemType);
        }, PacketId.PlayerSlot);

        Add<PlayerHealPacket>(
            static (ReadOnlySpan<byte> b, out PlayerHealPacket p) =>
            {
                p = b.Length >= 3 ? new(b[0], R16(b, 1)) : default;
                return b.Length >= 3;
            },
            static (in PlayerHealPacket p, Span<byte> b) => I16(b, 1, p.Amount),
            PacketId.EffectHeal);

        Add<PvpTogglePacket>(
            static (ReadOnlySpan<byte> b, out PvpTogglePacket p) =>
            {
                p = b.Length >= 2 ? new(b[0], b[1] != 0) : default;
                return b.Length >= 2;
            },
            static (in PvpTogglePacket p, Span<byte> b) => b[1] = p.Enabled ? (byte)1 : (byte)0,
            PacketId.TogglePvp);

        Add<PlayerTeamPacket>(
            static (ReadOnlySpan<byte> b, out PlayerTeamPacket p) =>
            {
                p = b.Length >= 2 ? new(b[0], b[1]) : default;
                return b.Length >= 2;
            },
            static (in PlayerTeamPacket p, Span<byte> b) => b[1] = p.Team,
            PacketId.PlayerTeam);

        Add<LiquidSetPacket>(
            static (ReadOnlySpan<byte> b, out LiquidSetPacket p) =>
            {
                p = b.Length >= 6 ? new(R16(b, 0), R16(b, 2), b[4], b[5]) : default;
                return b.Length >= 6;
            },
            static (in LiquidSetPacket p, Span<byte> b) =>
            {
                I16(b, 0, p.TileX);
                I16(b, 2, p.TileY);
                b[4] = p.Amount;
                b[5] = p.LiquidType;
            },
            PacketId.LiquidSet);

        Add<PlayerAddBuffPacket>(
            static (ReadOnlySpan<byte> b, out PlayerAddBuffPacket p) =>
            {
                p = b.Length >= 7
                    ? new(b[0], BinaryPrimitives.ReadUInt16LittleEndian(b[1..]), BinaryPrimitives.ReadInt32LittleEndian(b[3..]))
                    : default;
                return b.Length >= 7;
            },
            static (in PlayerAddBuffPacket p, Span<byte> b) =>
            {
                BinaryPrimitives.WriteUInt16LittleEndian(b[1..], p.BuffType);
                BinaryPrimitives.WriteInt32LittleEndian(b[3..], p.DurationTicks);
            },
            PacketId.PlayerAddBuff);

        Add<TilePointPacket>(
            static (ReadOnlySpan<byte> b, out TilePointPacket p) =>
            {
                p = b.Length >= 4 ? new(R16(b, 0), R16(b, 2)) : default;
                return b.Length >= 4;
            },
            static (in TilePointPacket p, Span<byte> b) =>
            {
                I16(b, 0, p.TileX);
                I16(b, 2, p.TileY);
            },
            PacketId.ChestGetContents, PacketId.SignRead, PacketId.HitSwitch);

        Add<PlaceObjectPacket>(
            static (ReadOnlySpan<byte> b, out PlaceObjectPacket p) =>
            {
                p = b.Length >= 9 ? new(R16(b, 0), R16(b, 2), R16(b, 4), R16(b, 6), b[8]) : default;
                return b.Length >= 9;
            },
            static (in PlaceObjectPacket p, Span<byte> b) =>
            {
                I16(b, 0, p.TileX);
                I16(b, 2, p.TileY);
                I16(b, 4, p.TileType);
                I16(b, 6, p.Style);
                b[8] = p.Alternate;
            },
            PacketId.PlaceObject);

        // Variable-length: read-only.
        Add<ConnectRequestPacket>(CommonPacketParsers.TryParseConnectRequest, null, PacketId.ConnectRequest);
    }

    public static PacketCodec<T>? Get<T>() where T : struct =>
        Codecs.TryGetValue(typeof(T), out object? codec) ? (PacketCodec<T>)codec : null;

    public static IReadOnlyCollection<Type> SupportedTypes => Codecs.Keys;

    private static void Add<T>(PacketParser<T> parse, PacketPatcher<T>? patch, params PacketId[] ids) where T : struct =>
        Codecs[typeof(T)] = new PacketCodec<T>(ids, parse, patch);

    private static short R16(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadInt16LittleEndian(b[offset..]);

    private static void I16(Span<byte> b, int offset, short value) => BinaryPrimitives.WriteInt16LittleEndian(b[offset..], value);
}
