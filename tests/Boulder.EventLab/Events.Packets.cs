using System.Buffers.Binary;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Net;

namespace Boulder.EventLab;

/// <summary>Events whose source is a client packet. A is the acting client, B observes what the server relays.</summary>
public sealed partial class LabPlugin
{
    private LabBot _a = null!;
    private LabBot _b = null!;
    private bool _botsExpected;

    private Player PlayerA => Main.player[_a.Slot];
    private Player PlayerB => Main.player[_b.Slot];

    private static short S16(byte[] data, int offset) => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(offset));

    private void Chat(LabBot bot, string text) => bot.Send(82, w =>
    {
        w.Write(NetManager.Instance.GetId<NetTextModule>());
        w.Write("Say");
        w.Write(text);
    });

    private static void Tile(LabBot bot, byte action, int x, int y, int data = 0, byte style = 0) => bot.Send(17, w =>
    {
        w.Write(action);
        w.Write((short)x);
        w.Write((short)y);
        w.Write((short)data);
        w.Write(style);
    });

    private static void Slot(LabBot bot, short slot, short type, short stack, byte prefix = 0) => bot.Send(5, w =>
    {
        w.Write((byte)bot.Slot);
        w.Write(slot);
        w.Write(stack);
        w.Write(prefix);
        w.Write(type);
        w.Write((byte)0);
    });

    private static void Heal(LabBot bot, short amount) => bot.Send(35, w =>
    {
        w.Write((byte)bot.Slot);
        w.Write(amount);
    });

    private static void Pvp(LabBot bot, bool on) => bot.Send(30, w =>
    {
        w.Write((byte)bot.Slot);
        w.Write(on);
    });

    private static void Team(LabBot bot, byte team) => bot.Send(45, w =>
    {
        w.Write((byte)bot.Slot);
        w.Write(team);
    });

    private static void Move(LabBot bot, Vector2 position, bool useItem = false, byte selected = 0) => bot.Send(13, w =>
    {
        w.Write((byte)bot.Slot);
        w.Write((byte)((useItem ? 0x20 : 0) | 0x40));
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write(selected);
        w.Write(position.X);
        w.Write(position.Y);
    });

    private static void Hurt(LabBot from, int target, short damage, bool pvp) => from.Send(117, w =>
    {
        w.Write((byte)target);
        PlayerDeathReason.ByCustomReason("lab").WriteSelfTo(w);
        w.Write(damage);
        w.Write((byte)2);
        w.Write((byte)(pvp ? 0x02 : 0));
        w.Write((sbyte)-1);
    });

    private async Task<bool> JoinBots()
    {
        _a = new LabBot("LabAlpha");
        if (!await _a.JoinAsync(_port, Release))
        {
            return false;
        }

        _b = new LabBot("LabBeta");
        bool joined = await _b.JoinAsync(_port, Release);
        _botsExpected = true;
        await Settle(30);
        return joined && _context.Server.GetPlayer(_a.Slot) is not null && _context.Server.GetPlayer(_b.Slot) is not null;
    }

    /// <summary>Standard observe + cancel pair for a packet event, checked against one piece of engine state.</summary>
    private async Task ObserveAndCancel<T>(string name, Func<Task> arrange, Action send, Func<bool> applied) where T : CancellableBoulderEvent
    {
        await Case(name, "observe", async () =>
        {
            await arrange();
            T? seen = await Fire<T>(() => { send(); return Task.CompletedTask; });
            bool effect = await Game(applied);
            return Verdict(seen is not null && effect, $"event={(seen is not null)} vanillaApplied={effect}");
        });
        await Case(name, "cancel", async () =>
        {
            await arrange();
            When<T>(e => e.Cancel("lab"));
            T? seen = await Fire<T>(() => { send(); return Task.CompletedTask; });
            await Settle(12);
            bool effect = await Game(applied);
            return Verdict(seen is not null && !effect, $"event={(seen is not null)} appliedDespiteCancel={effect}");
        });
    }

    private async Task Mutate<T>(string name, string property, Func<Task> arrange, Action<T> change, Action send, Func<(bool, string)> verify)
        where T : BoulderEvent
    {
        await Case(name, $"mutate:{property}", async () =>
        {
            await arrange();
            When(change);
            T? seen = await Fire<T>(() => { send(); return Task.CompletedTask; });
            await Settle(12);
            (bool ok, string note) = await Game(verify);
            return Verdict(seen is not null && ok, $"event={(seen is not null)} {note}");
        });
    }

    private async Task RunConnectionCases()
    {
        await Case(nameof(ConnectionAttemptEvent), "cancel", async () =>
        {
            When<ConnectionAttemptEvent>(e => e.Cancel("lab"));
            using var bot = new LabBot("Refused");
            bool joined = await bot.JoinAsync(_port, Release);
            return Verdict(!joined && !bot.Got(3), $"joined={joined}");
        });

        await Case(nameof(ProtocolValidationEvent), "cancel", async () =>
        {
            When<ProtocolValidationEvent>(e => e.Cancel("lab"));
            using var bot = new LabBot("BadProtocol");
            bool joined = await bot.JoinAsync(_port, Release);
            return Verdict(!joined && !bot.Got(3), $"joined={joined} disconnectPacket={bot.Got(2)}");
        });
        await Settle(60);

        await Case(nameof(PlayerConnectingEvent), "cancel", async () =>
        {
            When<PlayerConnectingEvent>(e => e.Cancel("lab"));
            using var bot = new LabBot("Rejected");
            bool joined = await bot.JoinAsync(_port, Release);
            return Verdict(!joined && !bot.Got(3), $"joined={joined} disconnectPacket={bot.Got(2)}");
        });
        await Settle(60);

        await Case(nameof(PlayerJoiningEvent), "cancel", async () =>
        {
            When<PlayerJoiningEvent>(e => e.Cancel("lab"));
            Clear<PlayerJoinedEvent>();
            using var bot = new LabBot("Kicked");
            await bot.JoinAsync(_port, Release);
            await Settle(30);
            return Verdict(bot.Got(2) && Count<PlayerJoinedEvent>() == 0, $"kickPacket={bot.Got(2)} joinedEvents={Count<PlayerJoinedEvent>()}");
        });
        await Settle(90);

        Type[] connectTypes =
        {
            typeof(ConnectionAttemptEvent), typeof(ConnectionEstablishedEvent), typeof(ProtocolValidationEvent),
            typeof(PlayerConnectingEvent), typeof(PlayerJoiningEvent), typeof(PlayerJoinedEvent),
            typeof(PlayerConnectedEvent), typeof(PlayerInitializedEvent), typeof(PlayerSpawnEvent)
        };
        foreach (Type type in connectTypes)
        {
            while (_taps[type].Seen.TryDequeue(out _))
            {
            }
        }

        bool joinedBots = await JoinBots();
        Record("lab", "two clients joined", joinedBots);
        if (!joinedBots)
        {
            return;
        }

        foreach (Type type in connectTypes)
        {
            int count = _taps[type].Seen.Count;
            Record(type.Name, "observe", count >= 2, $"fired {count} time(s) for 2 joins");
        }
    }

    private async Task RunNetworkCases()
    {
        Task ready()
        {
            _a.Forget();
            _b.Forget();
            return Task.CompletedTask;
        }

        bool relayed(short amount) => _b.Got(35, p => p[0] == _a.Slot && S16(p, 1) == amount);

        await ObserveAndCancel<PacketReceivedEvent>(nameof(PacketReceivedEvent), ready, () => Heal(_a, 41), () => relayed(41));
        await Mutate<PacketReceivedEvent>(nameof(PacketReceivedEvent), "ModifiedPayload", ready,
            e => { if (e.RawPacketId == 35) e.ModifiedPayload = new byte[] { (byte)_a.Slot, 7, 0 }; },
            () => Heal(_a, 42), () => (relayed(7), "observer received 7"));

        await Case(nameof(PacketSendingEvent), "observe", async () =>
        {
            await ready();
            PacketSendingEvent? seen = await Fire<PacketSendingEvent>(() => { Heal(_a, 43); return Task.CompletedTask; }, e => e.RawPacketId == 35);
            return Verdict(seen is not null && relayed(43), $"event={(seen is not null)}");
        });
        await Case(nameof(PacketSendingEvent), "cancel", async () =>
        {
            await ready();
            When<PacketSendingEvent>(e => { if (e.RawPacketId == 35) e.Cancel("lab"); });
            PacketSendingEvent? seen = await Fire<PacketSendingEvent>(() => { Heal(_a, 44); return Task.CompletedTask; }, e => e.RawPacketId == 35);
            await Settle(12);
            return Verdict(seen is not null && !relayed(44), $"event={(seen is not null)} delivered={relayed(44)}");
        });
        await Mutate<PacketSendingEvent>(nameof(PacketSendingEvent), "ModifiedPayload", ready,
            e => { if (e.RawPacketId == 35) e.ModifiedPayload = new byte[] { (byte)_a.Slot, 9, 0 }; },
            () => Heal(_a, 45), () => (relayed(9), "observer received 9"));

        await Case(nameof(PacketSentEvent), "observe", async () =>
        {
            PacketSentEvent? seen = await Fire<PacketSentEvent>(() => { Heal(_a, 46); return Task.CompletedTask; }, e => (byte)e.PacketId == 35);
            return Verdict(seen is { ByteLength: 6 }, $"bytes={seen?.ByteLength}");
        });

        await Case(nameof(PacketRejectedEvent), "observe", async () =>
        {
            When<PacketReceivedEvent>(e => { if (e.RawPacketId == 35) e.Cancel("lab-reason"); });
            PacketRejectedEvent? seen = await Fire<PacketRejectedEvent>(() => { Heal(_a, 47); return Task.CompletedTask; }, e => e.RawPacketId == 35);
            return Verdict(seen is { Reason: "lab-reason" }, $"reason={seen?.Reason} by={seen?.RejectedBy}");
        });
    }

    /// <summary>Runs last: a flood can make an anti-cheat disable the client for everything after it.</summary>
    private async Task RunFloodCases()
    {
        await Case(nameof(PacketRateLimitedEvent), "observe", async () =>
        {
            PacketRateLimitedEvent? seen = await Fire<PacketRateLimitedEvent>(() =>
            {
                for (int i = 0; i < 900; i++)
                {
                    Heal(_a, 1);
                }

                return Task.CompletedTask;
            }, timeoutMs: 6000);
            return Verdict(seen is not null && seen.PacketsInWindow > seen.Limit, $"limit={seen?.Limit} count={seen?.PacketsInWindow} action={seen?.ActionTaken}");
        });
    }

    private async Task RunPlayerCases()
    {
        Vector2 home = await Game(() => PlayerA.position);

        // ---- health, healing, buffs ----
        Task healReady() { _b.Forget(); return Task.CompletedTask; }
        await ObserveAndCancel<PlayerHealEvent>(nameof(PlayerHealEvent), healReady, () => Heal(_a, 55), () => _b.Got(35, p => S16(p, 1) == 55));
        await Mutate<PlayerHealEvent>(nameof(PlayerHealEvent), "Amount", healReady, e => e.Amount = 3, () => Heal(_a, 56),
            () => (_b.Got(35, p => S16(p, 1) == 3), "relayed amount 3"));

        Task fullHealth() => Game(() =>
        {
            PlayerA.statLife = PlayerA.statLifeMax = PlayerA.statLifeMax2 = 400;
            PlayerA.dead = false;
            PlayerA.immune = false;
            PlayerA.immuneTime = 0;
            Array.Clear(PlayerA.hurtCooldowns);
        });
        await ObserveAndCancel<PlayerHurtEvent>(nameof(PlayerHurtEvent), fullHealth, () => Hurt(_a, _a.Slot, 60, false), () => PlayerA.statLife < 400);
        await Mutate<PlayerHurtEvent>(nameof(PlayerHurtEvent), "Damage", fullHealth, e => e.Damage = 1, () => Hurt(_a, _a.Slot, 200, false),
            () => (PlayerA.statLife is >= 398 and < 400, $"serverLife={PlayerA.statLife}"));

        Task duel() => Game(() =>
        {
            PlayerA.hostile = PlayerB.hostile = true;
            PlayerB.statLife = PlayerB.statLifeMax = PlayerB.statLifeMax2 = 400;
            PlayerB.dead = false;
            PlayerB.immune = false;
            PlayerB.immuneTime = 0;
            Array.Clear(PlayerB.hurtCooldowns);
            _b.Forget();
        });
        await Mutate<PlayerHurtEvent>(nameof(PlayerHurtEvent), "Damage(PvP, victim receives it)", duel, e => e.Damage = 5,
            () => Hurt(_a, _b.Slot, 90, true),
            () => (_b.Got(117, p => p[0] == _b.Slot && S16(p, p.Length - 5) == 5), "victim client received damage 5"));
        await Mutate<PlayerHurtEvent>(nameof(PlayerHurtEvent), "IsCritical", duel, e => e.IsCritical = true, () => Hurt(_a, _b.Slot, 30, true),
            () => (_b.Got(117, p => (p[^2] & 0x01) != 0), "victim client received crit flag"));

        Task buffReady() => Game(() =>
        {
            PlayerA.hostile = PlayerB.hostile = true;
            _b.Forget();
        });
        int pvpBuff = await Game(() => Array.IndexOf(Main.pvpBuff, true, 1));
        void sendBuff(int ticks) => _a.Send(55, w =>
        {
            w.Write((byte)_b.Slot);
            w.Write((ushort)pvpBuff);
            w.Write(ticks);
        });
        await ObserveAndCancel<PlayerBuffApplyEvent>(nameof(PlayerBuffApplyEvent), buffReady, () => sendBuff(300), () => _b.Got(55));
        await Mutate<PlayerBuffApplyEvent>(nameof(PlayerBuffApplyEvent), "DurationTicks", buffReady, e => e.DurationTicks = 77, () => sendBuff(900),
            () => (_b.Got(55, p => BinaryPrimitives.ReadInt32LittleEndian(p.AsSpan(3)) == 77), "victim received 77 ticks"));

        void buffList(params ushort[] buffs) => _a.Send(50, w =>
        {
            w.Write((byte)_a.Slot);
            foreach (ushort buff in buffs)
            {
                w.Write(buff);
            }

            w.Write((ushort)0);
        });
        async Task withBuff()
        {
            await Game(() => Array.Clear(PlayerA.buffType));
            buffList(5);
            await Settle(20);
        }

        await ObserveAndCancel<PlayerBuffRemoveEvent>(nameof(PlayerBuffRemoveEvent), withBuff, () => buffList(), () => !PlayerA.buffType.Contains(5));

        // ---- PvP, team, teleport, movement ----
        async Task peaceful()
        {
            await AntiSpamPause();
            await Game(() => { PlayerA.hostile = false; });
        }

        await ObserveAndCancel<PlayerPvpToggleEvent>(nameof(PlayerPvpToggleEvent), peaceful, () => Pvp(_a, true), () => PlayerA.hostile);
        await Mutate<PlayerPvpToggleEvent>(nameof(PlayerPvpToggleEvent), "Enabled", peaceful, e => e.Enabled = false, () => Pvp(_a, true),
            () => (!PlayerA.hostile, $"hostile={PlayerA.hostile}"));

        async Task noTeam()
        {
            await AntiSpamPause();
            await Game(() => { PlayerA.team = 0; });
        }

        await ObserveAndCancel<PlayerTeamChangeEvent>(nameof(PlayerTeamChangeEvent), noTeam, () => Team(_a, 2), () => PlayerA.team == 2);
        await Mutate<PlayerTeamChangeEvent>(nameof(PlayerTeamChangeEvent), "NewTeam", noTeam, e => e.NewTeam = 4, () => Team(_a, 2),
            () => (PlayerA.team == 4, $"team={PlayerA.team}"));

        Vector2 destination = home + new Vector2(160, -64);
        Task atHome() => Game(() => { PlayerA.position = home; PlayerA.unacknowledgedTeleports = 0; });
        void teleport() => _a.Send(65, w =>
        {
            w.Write((byte)0);
            w.Write((short)_a.Slot);
            w.Write(destination.X);
            w.Write(destination.Y);
            w.Write((byte)0);
        });
        bool near(Vector2 target) => Vector2.Distance(PlayerA.position, target) < 40f;
        await ObserveAndCancel<PlayerTeleportEvent>(nameof(PlayerTeleportEvent), atHome, teleport, () => near(destination));
        Vector2 redirected = home + new Vector2(-160, -64);
        await Mutate<PlayerTeleportEvent>(nameof(PlayerTeleportEvent), "TargetX", atHome, e => e.TargetX = redirected.X, teleport,
            () => (Math.Abs(PlayerA.position.X - redirected.X) < 40f, $"x={PlayerA.position.X:0} wanted={redirected.X:0}"));

        await ObserveAndCancel<PlayerMoveEvent>(nameof(PlayerMoveEvent), atHome, () => Move(_a, destination), () => near(destination));

        // ---- item use ----
        async Task holdingWood()
        {
            await Game(() => { PlayerA.controlUseItem = false; });
            Slot(_a, 0, ItemID.Wood, 20);
            await Settle(10);
        }

        await ObserveAndCancel<PlayerItemUseEvent>(nameof(PlayerItemUseEvent), holdingWood, () => Move(_a, home, useItem: true), () => PlayerA.controlUseItem);
        await ObserveAndCancel<ItemUseEvent>(nameof(ItemUseEvent), holdingWood, () => Move(_a, home, useItem: true), () => PlayerA.controlUseItem);

        // ---- spawn and respawn ----
        Task spawnReady() => Game(() => { PlayerA.SpawnX = -1; PlayerA.SpawnY = -1; });
        await ObserveAndCancel<PlayerSpawnEvent>(nameof(PlayerSpawnEvent), spawnReady, () => _a.Spawn(2, 50, 60), () => PlayerA.SpawnX == 50);
        await Mutate<PlayerSpawnEvent>(nameof(PlayerSpawnEvent), "SpawnX", spawnReady, e => e.SpawnX = 90, () => _a.Spawn(2, 50, 60),
            () => (PlayerA.SpawnX == 90, $"serverSpawnX={PlayerA.SpawnX}"));
        await Case(nameof(PlayerRespawnEvent), "observe", async () =>
        {
            PlayerRespawnEvent? seen = await Fire<PlayerRespawnEvent>(() => { _a.Spawn(0, 50, 60); return Task.CompletedTask; });
            return Verdict(seen is not null);
        });
        await Mutate<PlayerRespawnEvent>(nameof(PlayerRespawnEvent), "SpawnX", spawnReady, e => e.SpawnX = 91, () => _a.Spawn(0, 50, 60),
            () => (PlayerA.SpawnX == 91, $"serverSpawnX={PlayerA.SpawnX}"));
        await Game(() => { PlayerA.SpawnX = -1; PlayerA.SpawnY = -1; PlayerA.position = home; });

        // ---- death ----
        void die(short damage) => _a.Send(118, w =>
        {
            w.Write((byte)_a.Slot);
            PlayerDeathReason.ByCustomReason("lab").WriteSelfTo(w);
            w.Write(damage);
            w.Write((byte)2);
            w.Write((byte)0);
        });
        async Task alive()
        {
            await fullHealth();
            _b.Forget();
        }

        await ObserveAndCancel<PlayerDeathEvent>(nameof(PlayerDeathEvent), alive, () => die(500), () => PlayerA.dead);
        await Mutate<PlayerDeathEvent>(nameof(PlayerDeathEvent), "Damage", alive, e => e.Damage = 123, () => die(500),
            () => (_b.Got(118, p => S16(p, p.Length - 4) == 123), "observer received damage 123"));
        await fullHealth();

        // ---- inventory ----
        async Task emptySlot()
        {
            await Game(() => PlayerA.inventory[3].TurnToAir());
        }

        await ObserveAndCancel<PlayerInventoryUpdateEvent>(nameof(PlayerInventoryUpdateEvent), emptySlot,
            () => Slot(_a, 3, ItemID.Wood, 25), () => PlayerA.inventory[3].type == ItemID.Wood);
        await Mutate<PlayerInventoryUpdateEvent>(nameof(PlayerInventoryUpdateEvent), "Stack", emptySlot, e => e.Stack = 2,
            () => Slot(_a, 3, ItemID.Wood, 25), () => (PlayerA.inventory[3].stack == 2, $"stack={PlayerA.inventory[3].stack}"));
        await Mutate<PlayerInventoryUpdateEvent>(nameof(PlayerInventoryUpdateEvent), "ItemType", emptySlot, e => e.ItemType = ItemID.StoneBlock,
            () => Slot(_a, 3, ItemID.Wood, 25), () => (PlayerA.inventory[3].type == ItemID.StoneBlock, $"type={PlayerA.inventory[3].type}"));
        await Case(nameof(PlayerInventoryChangeEvent), "observe", async () =>
        {
            PlayerInventoryChangeEvent? seen = await Fire<PlayerInventoryChangeEvent>(() => { Slot(_a, 3, ItemID.Wood, 11); return Task.CompletedTask; }, e => e.Slot == 3);
            return Verdict(seen is { Stack: 11 });
        });

        Task bareHead() => Game(() => PlayerA.armor[0].TurnToAir());
        await ObserveAndCancel<PlayerEquipmentChangeEvent>(nameof(PlayerEquipmentChangeEvent), bareHead,
            () => Slot(_a, (short)PlayerItemSlotID.Armor0, ItemID.CopperHelmet, 1), () => PlayerA.armor[0].type == ItemID.CopperHelmet);

        async Task tenPotions()
        {
            Slot(_a, 4, ItemID.LesserHealingPotion, 10);
            await Settle(10);
        }

        await ObserveAndCancel<ItemConsumeEvent>(nameof(ItemConsumeEvent), tenPotions,
            () => Slot(_a, 4, ItemID.LesserHealingPotion, 9), () => PlayerA.inventory[4].stack == 9);

        async Task plainSword()
        {
            Slot(_a, 5, ItemID.CopperBroadsword, 1);
            await Settle(10);
        }

        await ObserveAndCancel<ItemPrefixChangeEvent>(nameof(ItemPrefixChangeEvent), plainSword,
            () => Slot(_a, 5, ItemID.CopperBroadsword, 1, PrefixID.Large), () => PlayerA.inventory[5].prefix == PrefixID.Large);
        await Mutate<ItemPrefixChangeEvent>(nameof(ItemPrefixChangeEvent), "NewPrefix", plainSword, e => e.NewPrefix = PrefixID.Massive,
            () => Slot(_a, 5, ItemID.CopperBroadsword, 1, PrefixID.Large),
            () => (PlayerA.inventory[5].prefix == PrefixID.Massive, $"prefix={PlayerA.inventory[5].prefix}"));

        await RunItemEntityCases(home);
        await RunChatCases();
        await RunNpcPacketCases(home);
    }

    private async Task RunItemEntityCases(Vector2 home)
    {
        Vector2 dropAt = home + new Vector2(640, -320);
        const short Dropped = ItemID.CopperBar;
        void drop() => _a.Send(21, w =>
        {
            w.Write((short)400);
            w.Write(dropAt.X);
            w.Write(dropAt.Y);
            w.Write(0f);
            w.Write(0f);
            w.Write((short)7);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write(Dropped);
        });
        Task clearItems() => Game(() =>
        {
            for (int i = 0; i < Main.maxItems; i++)
            {
                Main.item[i].TurnToAir();
            }
        });
        bool landedAtDropPoint() => Enumerable.Range(0, Main.maxItems).Any(i =>
            Main.item[i] is { IsAir: false } item && item.type == Dropped && Math.Abs(item.position.X - dropAt.X) < 120);

        foreach (bool playerEvent in new[] { true, false })
        {
            if (playerEvent)
            {
                await ObserveAndCancel<PlayerItemDropEvent>(nameof(PlayerItemDropEvent), clearItems, drop, landedAtDropPoint);
                await Mutate<PlayerItemDropEvent>(nameof(PlayerItemDropEvent), "Stack", clearItems, e => e.Stack = 2, drop,
                    () => (Enumerable.Range(0, Main.maxItems).Any(i => Main.item[i] is { IsAir: false } it && it.type == Dropped && it.stack == 2), "world stack 2"));
            }
            else
            {
                await ObserveAndCancel<ItemDropEvent>(nameof(ItemDropEvent), clearItems, drop, landedAtDropPoint);
            }
        }

        await Case(nameof(PlayerItemDropEvent), "cancel returns the stack", async () =>
        {
            await clearItems();
            When<PlayerItemDropEvent>(e => e.Cancel("lab"));
            await Fire<PlayerItemDropEvent>(() => { drop(); return Task.CompletedTask; });
            await Settle(5);
            (bool back, string where) = await Game(() =>
            {
                for (int i = 0; i < Main.maxItems; i++)
                {
                    if (Main.item[i] is { IsAir: false } item && item.type == Dropped && item.stack == 7)
                    {
                        return (Vector2.Distance(item.position, PlayerA.position) < 200, $"distance={Vector2.Distance(item.position, PlayerA.position):0}");
                    }
                }

                return (PlayerA.inventory.Any(it => it.type == Dropped), "not found in the world");
            });
            return Verdict(back, where);
        });

        await Case(nameof(PlayerItemPickupEvent), "observe", async () =>
        {
            await clearItems();
            int index = await Game(() =>
            {
                int created = Item.NewItem(new EntitySource_WorldEvent(), home + new Vector2(2000, -400), ItemID.IronBar, 3);
                Main.item[created].playerIndexTheItemIsReservedFor = _a.Slot;
                Main.timeItemSlotCannotBeReusedFor[created] = 0;
                return created;
            });
            Clear<ItemPickupEvent>();
            PlayerItemPickupEvent? seen = await Fire<PlayerItemPickupEvent>(() =>
            {
                _a.Send(151, w => w.Write((short)index));
                return Task.CompletedTask;
            });
            Record(nameof(ItemPickupEvent), "observe", Count<ItemPickupEvent>() > 0);
            return Verdict(seen is not null && seen.ItemType == ItemID.IronBar, $"event={(seen is not null)}");
        });
    }

    private async Task RunChatCases()
    {
        bool bobHeard(string text) => _b.Got(82, p => System.Text.Encoding.UTF8.GetString(p).Contains(text, StringComparison.Ordinal));
        Task ready()
        {
            _a.Forget();
            _b.Forget();
            return Task.CompletedTask;
        }

        await ObserveAndCancel<PlayerChatEvent>(nameof(PlayerChatEvent), ready, () => Chat(_a, "labhello"), () => bobHeard("labhello"));
        await Mutate<PlayerChatEvent>(nameof(PlayerChatEvent), "Message", ready, e => e.Message = "rewritten-by-lab", () => Chat(_a, "labsecond"),
            () => (bobHeard("rewritten-by-lab") && !bobHeard("labsecond"), "observer got the rewritten text"));

        bool replied() => _a.Got(82, p => System.Text.Encoding.UTF8.GetString(p).Contains("Boulder Commands", StringComparison.Ordinal));
        await ObserveAndCancel<PlayerCommandEvent>(nameof(PlayerCommandEvent), ready, () => Chat(_a, "/help"), replied);
        await Mutate<PlayerCommandEvent>(nameof(PlayerCommandEvent), "RawCommand", ready, e => e.RawCommand = "definitely-not-a-command",
            () => Chat(_a, "/help"),
            () => (_a.Got(82, p => System.Text.Encoding.UTF8.GetString(p).Contains("definitely-not-a-command", StringComparison.Ordinal)), "the rewritten command ran"));
    }

    private async Task RunNpcPacketCases(Vector2 home)
    {
        int guide = await Game(() =>
        {
            int existing = NPC.FindFirstNPC(NPCID.Guide);
            return existing >= 0 ? existing : NPC.NewNPC(new EntitySource_WorldEvent(), (int)home.X, (int)home.Y, NPCID.Guide);
        });
        Task notTalking() => Game(() => PlayerA.SetTalkNPC(-1));
        void talk() => _a.Send(40, w =>
        {
            w.Write((byte)_a.Slot);
            w.Write((short)guide);
        });
        await ObserveAndCancel<NpcInteractionEvent>(nameof(NpcInteractionEvent), notTalking, talk, () => PlayerA.talkNPC == guide);

        int released = await Game(() => NPC.CountNPCS(NPCID.Bunny));
        await Case(nameof(NpcInteractionEvent), "cancel:release", async () =>
        {
            When<NpcInteractionEvent>(e => e.Cancel("lab"));
            int before = await Game(() => NPC.CountNPCS(NPCID.Bunny));
            NpcInteractionEvent? seen = await Fire<NpcInteractionEvent>(() =>
            {
                _a.Send(71, w =>
                {
                    w.Write((int)home.X);
                    w.Write((int)home.Y);
                    w.Write((short)NPCID.Bunny);
                    w.Write((byte)0);
                });
                return Task.CompletedTask;
            });
            int after = await Game(() => NPC.CountNPCS(NPCID.Bunny));
            return Verdict(seen is { InteractionKind: "release" } && after == before, $"bunnies {before}->{after}");
        });
    }
}
