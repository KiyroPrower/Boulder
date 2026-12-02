using Boulder.Protocol;
using Boulder.Protocol.Packets;
using Boulder.Sdk.Events;
using Boulder.Sdk.Networking;
using Terraria;
using Terraria.ID;

namespace Boulder.EventLab;

/// <summary>The Packet API on live traffic: every typed struct, filters, middleware, order, and bad payloads.</summary>
public sealed partial class LabPlugin
{
    private const string PacketOwner = "lab.packets";
    private readonly List<string> _order = new();
    private volatile bool _traceOrder;

    private sealed class OrderMiddleware(LabPlugin lab) : IPacketMiddleware
    {
        public string OwnerId => PacketOwner;
        public int Priority => 0;

        public void Handle(ref PacketContext context)
        {
            if (lab._traceOrder && context.RawPacketId == 35)
            {
                lab.Step(context.Direction == PacketDirection.Inbound ? "in:middleware" : "out:middleware");
            }
        }
    }

    private void Step(string name)
    {
        lock (_order)
        {
            _order.Add(name);
        }
    }

    private async Task RunPacketApiCases()
    {
        const string subject = "PacketApi";
        var service = _context.PacketService!;
        var cleaner = (Boulder.Sdk.Diagnostics.IOwnerResourceCleaner)service;

        async Task Handler<T>(string check, PacketId id, Func<T, T>? modify, Action send, Func<bool> verify, Func<Task>? arrange = null)
            where T : struct
        {
            await Case(subject, check, async () =>
            {
                cleaner.CleanupOwner(PacketOwner);
                if (arrange is not null)
                {
                    await arrange();
                }

                T? seen = null;
                service.RegisterHandler<T>(PacketOwner, id, c =>
                {
                    seen = c.Packet;
                    if (modify is not null)
                    {
                        c.ReplacePacket(modify(c.Packet));
                    }
                });
                send();
                await Settle(20);
                bool ok = await Game(verify);
                cleaner.CleanupOwner(PacketOwner);
                return Verdict(seen is not null && ok, $"handled={(seen is not null)} effect={ok}");
            });
        }

        (int x, int y) = (_ox, _oy);
        await Handler<TileEditPacket>("typed TileEditPacket: modify reaches the tile", PacketId.TileEdit,
            p => p with { Data = (short)TileID.Stone }, () => Tile(_a, 1, x, y, TileID.Dirt),
            () => Main.tile[x, y].active() && Main.tile[x, y].type == TileID.Stone,
            async () => { await ResetArea(); await Hold(ItemID.DirtBlock, 99); });
        await Handler<PlaceObjectPacket>("typed PlaceObjectPacket: modify moves the object", PacketId.PlaceObject,
            p => p with { TileX = (short)(p.TileX + 6) }, () => _a.Send(79, w =>
            {
                w.Write((short)(x + 4)); w.Write((short)(y + 9)); w.Write((short)TileID.WorkBenches); w.Write((short)0);
                w.Write((byte)0); w.Write((sbyte)-1); w.Write(true);
            }), () => Main.tile[x + 10, y + 9].active() && !Main.tile[x + 4, y + 9].active(), ResetArea);
        await Handler<LiquidSetPacket>("typed LiquidSetPacket: modify changes the liquid", PacketId.LiquidSet,
            p => p with { Amount = 90 }, () => _a.Send(48, w => { w.Write((short)x); w.Write((short)(y + 9)); w.Write((byte)255); w.Write((byte)0); }),
            () => Main.tile[x, y + 9].liquid == 90,
            async () => { await ResetArea(); await Game(() => { SetSolid(x - 1, y + 9, TileID.Stone); SetSolid(x + 1, y + 9, TileID.Stone); }); });
        await Handler<PlayerSlotPacket>("typed PlayerSlotPacket: modify changes the server inventory", PacketId.PlayerSlot,
            p => p with { Stack = 4 }, () => Slot(_a, 7, ItemID.Wood, 30), () => PlayerA.inventory[7].stack == 4);
        await Handler<PlayerHealPacket>("typed PlayerHealPacket: modify is what others receive", PacketId.EffectHeal,
            p => p with { Amount = 21 }, () => { _b.Forget(); Heal(_a, 99); }, () => _b.Got(35, p => S16(p, 1) == 21));
        await Handler<PvpTogglePacket>("typed PvpTogglePacket: modify changes PvP state", PacketId.TogglePvp,
            p => p with { Enabled = false }, () => Pvp(_a, true), () => !PlayerA.hostile,
            async () => { await AntiSpamPause(); await Game(() => PlayerA.hostile = false); });
        await Handler<PlayerTeamPacket>("typed PlayerTeamPacket: modify changes the team", PacketId.PlayerTeam,
            p => p with { Team = 5 }, () => Team(_a, 1), () => PlayerA.team == 5,
            async () => { await AntiSpamPause(); await Game(() => PlayerA.team = 0); });
        int buff = await Game(() => Array.IndexOf(Main.pvpBuff, true, 1));
        await Handler<PlayerAddBuffPacket>("typed PlayerAddBuffPacket: modify is what the victim receives", PacketId.PlayerAddBuff,
            p => p with { DurationTicks = 55 }, () => _a.Send(55, w => { w.Write((byte)_b.Slot); w.Write((ushort)buff); w.Write(600); }),
            () => _b.Got(55, p => BitConverter.ToInt32(p, 3) == 55),
            () => Game(() => { PlayerA.hostile = PlayerB.hostile = true; _b.Forget(); }));
        int signId = -1;
        await Handler<TilePointPacket>("typed TilePointPacket: modify redirects a sign read", PacketId.SignRead,
            p => p with { TileX = (short)(x + 16) }, () => { _a.Forget(); _a.Send(46, w => { w.Write((short)(x + 30)); w.Write((short)(y + 9)); }); },
            () => _a.Got(47),
            async () =>
            {
                await ResetArea();
                signId = await Game(() =>
                {
                    for (int i = 0; i < Main.sign.Length; i++) Main.sign[i] = null;
                    WorldGen.PlaceTile(x + 16, y + 9, TileID.Signs, true, true);
                    return signId;
                });
                _a.Forget();
            });

        await Case(subject, "typed ConnectRequestPacket: read on a real handshake (read-only)", async () =>
        {
            string? version = null;
            service.RegisterHandler<ConnectRequestPacket>(PacketOwner, PacketId.ConnectRequest, c => version = c.Packet.VersionString);
            using var bot = new LabBot("Handshake");
            await bot.ConnectAsync(_port);
            bot.Send(1, w => w.Write($"Terraria{Release}"));
            await Settle(40);
            cleaner.CleanupOwner(PacketOwner);
            return Verdict(version == $"Terraria{Release}", $"version={version}");
        });

        await Case(subject, "typed handler can cancel an inbound packet", async () =>
        {
            _b.Forget();
            service.RegisterHandler<PlayerHealPacket>(PacketOwner, PacketId.EffectHeal, c => c.Cancel("lab"));
            Heal(_a, 61);
            await Settle(20);
            cleaner.CleanupOwner(PacketOwner);
            return Verdict(!_b.Got(35, p => S16(p, 1) == 61), "not relayed");
        });
        await Case(subject, "outbound typed handler modifies what the client receives", async () =>
        {
            _b.Forget();
            service.RegisterHandler<PlayerHealPacket>(PacketOwner, PacketId.EffectHeal,
                c => c.ReplacePacket(c.Packet with { Amount = 17 }), PacketDirection.Outbound);
            Heal(_a, 62);
            await Settle(20);
            cleaner.CleanupOwner(PacketOwner);
            return Verdict(_b.Got(35, p => S16(p, 1) == 17) && !_b.Got(35, p => S16(p, 1) == 62), "observer received 17 instead of 62");
        });
        await Case(subject, "outbound filter drops a packet for the client", async () =>
        {
            _b.Forget();
            service.RegisterFilter(PacketOwner, (int _, PacketDirection direction, PacketId id, ReadOnlySpan<byte> _, out string? reason) =>
            {
                reason = "lab";
                return !(direction == PacketDirection.Outbound && id == PacketId.EffectHeal);
            });
            Heal(_a, 63);
            await Settle(20);
            cleaner.CleanupOwner(PacketOwner);
            return Verdict(!_b.Got(35), "observer received no heal packet");
        });

        await Case(subject, "execution order of every stage", async () =>
        {
            lock (_order) _order.Clear();
            _context.Packets.Register(new OrderMiddleware(this));
            When<PacketReceivedEvent>(e => { if (e.RawPacketId == 35) Step("in:PacketReceivedEvent"); });
            service.RegisterHandler<PlayerHealPacket>(PacketOwner, PacketId.EffectHeal, _ => Step("in:typed handler"));
            When<PlayerHealEvent>(_ => Step("in:PlayerHealEvent"));
            When<PacketSendingEvent>(e => { if (e.RawPacketId == 35 && e.TargetClientId == _b.Slot) Step("out:PacketSendingEvent"); });
            service.RegisterHandler<PlayerHealPacket>(PacketOwner, PacketId.EffectHeal, _ => Step("out:typed handler"), PacketDirection.Outbound);
            When<PacketSentEvent>(e => { if ((byte)e.PacketId == 35 && e.TargetClientId == _b.Slot) Step("out:PacketSentEvent"); });
            _traceOrder = true;
            Heal(_a, 64);
            await Settle(20);
            _traceOrder = false;
            _context.Packets.UnregisterOwner(PacketOwner);
            cleaner.CleanupOwner(PacketOwner);
            string[] order;
            lock (_order) order = _order.ToArray();
            string text = string.Join(" > ", order);
            string[] inbound = order.Where(s => s.StartsWith("in:", StringComparison.Ordinal)).ToArray();
            return Verdict(inbound.SequenceEqual(new[] { "in:middleware", "in:PacketReceivedEvent", "in:typed handler", "in:PlayerHealEvent" }) &&
                Array.IndexOf(order, "out:middleware") >= 0 && Array.IndexOf(order, "out:middleware") < Array.IndexOf(order, "out:PacketSentEvent"), text);
        });

        // Malformed input: truncated payloads for every packet Boulder decodes. The server must survive, and a
        // typed handler must not be invoked with garbage.
        await Case(subject, "truncated payloads never reach typed handlers or break the server", async () =>
        {
            int invoked = 0;
            service.RegisterHandler<TileEditPacket>(PacketOwner, PacketId.TileEdit, _ => invoked++);
            service.RegisterHandler<PlayerHealPacket>(PacketOwner, PacketId.EffectHeal, _ => invoked++);
            service.RegisterHandler<LiquidSetPacket>(PacketOwner, PacketId.LiquidSet, _ => invoked++);
            ServerErrorEvent[] before = All<ServerErrorEvent>();
            using (var junk = new LabBot("Junk"))
            {
                await junk.JoinAsync(_port, Release);
                await Settle(60);
                foreach (byte id in new byte[] { 5, 12, 13, 17, 21, 27, 30, 31, 35, 40, 45, 48, 50, 55, 61, 65, 71, 79, 117, 118 })
                {
                    junk.Send(id, w => w.Write((byte)junk.Slot));
                }

                await Settle(40);
            }

            await Settle(60);
            cleaner.CleanupOwner(PacketOwner);
            _a.Forget();
            Chat(_a, "/help");
            await Settle(30);
            bool alive = _a.Got(82);
            int translationErrors = All<ServerErrorEvent>().Skip(before.Length).Count(e => e.Source == "packet-translation");
            return Verdict(invoked == 0 && alive, $"handlerCalls={invoked} serverStillAnswers={alive} translationErrors={translationErrors}");
        });
    }
}
