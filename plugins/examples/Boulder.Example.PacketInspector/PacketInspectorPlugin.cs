using System.Collections.Concurrent;
using Boulder.Protocol;
using Boulder.Protocol.Packets;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Networking;
using Microsoft.Extensions.Logging;

namespace Boulder.Example.PacketInspector;

public sealed class InspectorConfig
{
    public short MaxHealEffect { get; set; } = 500;
}

public sealed class PacketInspectorPlugin : BoulderPluginBase
{
    private readonly ConcurrentDictionary<(PacketDirection, PacketId), (long Count, long Bytes)> _stats = new();
    private long _rejected;

    public override PluginMetadata Metadata { get; } =
        new("boulder.example.packets", "Example PacketInspector", new Version(1, 0, 0), "Boulder Team");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        InspectorConfig config = context.LoadConfig<InspectorConfig>();

        // Monitor priority: observes the final state and never changes it.
        context.Subscribe<PacketReceivedEvent>(e => Count(PacketDirection.Inbound, e.PacketId, e.Payload.Length), EventPriority.Monitor);
        context.Subscribe<PacketSentEvent>(e => Count(PacketDirection.Outbound, e.PacketId, e.ByteLength), EventPriority.Monitor);
        context.Subscribe<PacketRejectedEvent>(e =>
        {
            Interlocked.Increment(ref _rejected);
            context.Logger.LogInformation("Packet {Id} from slot {Slot} rejected by {By}: {Reason}",
                (PacketId)e.RawPacketId, e.ClientId, e.RejectedBy, e.Reason);
        });

        // Typed middleware: clamp impossible heal numbers without touching raw bytes.
        context.PacketService?.RegisterHandler<PlayerHealPacket>(Metadata.Id, PacketId.EffectHeal, packet =>
        {
            if (packet.Packet.Amount > config.MaxHealEffect)
            {
                packet.ReplacePacket(packet.Packet with { Amount = config.MaxHealEffect });
            }
        });

        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    private void Count(PacketDirection direction, PacketId id, int bytes) =>
        _stats.AddOrUpdate((direction, id), (1, bytes), (_, s) => (s.Count + 1, s.Bytes + bytes));

    [Command("packetstats", Description = "Shows the busiest packets seen by the inspector.", Usage = "/packetstats")]
    public void Stats(CommandContext ctx)
    {
        ctx.ReplyInfo($"Rejected packets: {Interlocked.Read(ref _rejected)}");
        foreach (var entry in _stats.OrderByDescending(s => s.Value.Count).Take(10))
        {
            ctx.ReplyInfo($"{entry.Key.Item1} {entry.Key.Item2}: {entry.Value.Count} packet(s), {entry.Value.Bytes} byte(s)");
        }
    }
}
