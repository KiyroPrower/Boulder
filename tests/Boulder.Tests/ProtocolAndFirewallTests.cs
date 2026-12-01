using Boulder.Core.Configuration;
using Boulder.Core.Firewall;
using Boulder.Protocol;
using Boulder.Protocol.Packets;
using Xunit;

namespace Boulder.Tests;

public sealed class ProtocolAndFirewallTests
{
    [Fact]
    public void SpanPacketWriter_And_Reader_RoundTrip_FramedTerrariaPacket()
    {
        using var writer = new SpanPacketWriter(PacketId.TileEdit);
        writer.WriteByte(1);      // PlaceTile
        writer.WriteInt16(420);   // X
        writer.WriteInt16(256);   // Y
        writer.WriteInt16(30);    // Wood block
        writer.WriteByte(0);      // Flags

        byte[] framed = writer.ToFramedArray();
        Assert.Equal(framed.Length, BitConverter.ToUInt16(framed, 0));
        Assert.Equal((byte)PacketId.TileEdit, framed[2]);

        ReadOnlySpan<byte> payload = framed.AsSpan(3);
        Assert.True(CommonPacketParsers.TryParseTileEdit(payload, out TileEditPacket parsed));
        Assert.Equal((byte)1, parsed.Action);
        Assert.Equal((short)420, parsed.TileX);
        Assert.Equal((short)256, parsed.TileY);
        Assert.Equal((short)30, parsed.Data);
        Assert.Equal((byte)0, parsed.Flags);
    }

    [Fact]
    public void SpanPacketReader_Reads7BitPrefixedUtf8Strings()
    {
        using var writer = new SpanPacketWriter(PacketId.ConnectRequest);
        writer.WriteString("Terraria279");
        byte[] framed = writer.ToFramedArray();

        Assert.True(CommonPacketParsers.TryParseConnectRequest(framed.AsSpan(3), out ConnectRequestPacket req));
        Assert.Equal("Terraria279", req.VersionString);
    }

    [Fact]
    public void PacketFirewall_DropsFloodAndTriggersAutoKick()
    {
        var settings = new BoulderConfig.FirewallSettings
        {
            Enabled = true,
            MaxPacketsPerSecond = 5,
            MaxTileEditsPerSecond = 3,
            MaxPayloadBytes = 64,
            ViolationsBeforeKick = 3,
            AutoKickFlooders = true
        };

        int? kickedClient = null;
        string? kickReason = null;

        var pipeline = new PacketPipeline();
        var firewall = new PacketFirewallMiddleware(() => settings, (cid, reason) =>
        {
            kickedClient = cid;
            kickReason = reason;
        });
        pipeline.Register(firewall);

        byte[] small = new byte[8];
        for (int i = 0; i < 5; i++)
        {
            Assert.True(pipeline.Execute(7, PacketDirection.Inbound, (byte)PacketId.PlayerUpdate, small, out _));
        }

        // Next 3 packets exceed 5/s -> dropped & trigger auto-kick on 3rd violation
        for (int i = 0; i < 3; i++)
        {
            Assert.False(pipeline.Execute(7, PacketDirection.Inbound, (byte)PacketId.PlayerUpdate, small, out string? reason));
            Assert.NotNull(reason);
        }

        Assert.Equal(7, kickedClient);
        Assert.Contains("Packet flood", kickReason);

        // Oversized payload is immediately dropped
        byte[] huge = new byte[128];
        Assert.False(pipeline.Execute(2, PacketDirection.Inbound, (byte)PacketId.PlayerUpdate, huge, out string? sizeReason));
        Assert.Contains("Oversized", sizeReason);
    }
}
