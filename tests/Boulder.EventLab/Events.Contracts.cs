using System.Text.Json;
using Boulder.Sdk.Events;
using Terraria;
using Terraria.ID;

namespace Boulder.EventLab;

public sealed partial class LabPlugin
{
    /// <summary>
    /// What every public event type promises, read by reflection. The matrix generator compares these promises
    /// with the checks that actually ran, so an untested cancel or setter cannot be reported as verified.
    /// </summary>
    private void WriteContractInventory()
    {
        var contracts = typeof(BoulderEvent).Assembly.GetExportedTypes()
            .Where(t => !t.IsAbstract && typeof(BoulderEvent).IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => new
            {
                name = t.Name,
                declaredIn = t.Namespace,
                cancellable = typeof(ICancellableEvent).IsAssignableFrom(t),
                mutable = t.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.DeclaredOnly)
                    .Where(p => p.SetMethod is { IsPublic: true })
                    .Select(p => p.Name).ToArray(),
                data = t.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.DeclaredOnly)
                    .Select(p => p.Name).ToArray(),
                neverRaised = t.GetCustomAttributes(typeof(ObsoleteAttribute), false).Length > 0,
                subscribedByLab = _taps.ContainsKey(t)
            })
            .ToArray();

        string path = Path.Combine(Path.GetDirectoryName(_output)!, $"contracts-{Main.versionNumber.TrimStart('v')}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(contracts, new JsonSerializerOptions { WriteIndented = true }));
        Record("lab", "every public event is observed by the lab",
            contracts.All(c => c.subscribedByLab || c.neverRaised),
            string.Join(",", contracts.Where(c => !c.subscribedByLab && !c.neverRaised).Select(c => c.name)));
    }

    /// <summary>Setters that the scenario sections do not cover.</summary>
    private async Task RunRemainingMutationCases()
    {
        var home = await Game(() => PlayerA.position);

        Task spawnReady() => Game(() => { PlayerA.SpawnX = -1; PlayerA.SpawnY = -1; });
        await Mutate<PlayerSpawnEvent>(nameof(PlayerSpawnEvent), "SpawnY", spawnReady, e => e.SpawnY = 95, () => _a.Spawn(2, 50, 60),
            () => (PlayerA.SpawnY == 95, $"serverSpawnY={PlayerA.SpawnY}"));
        await Mutate<PlayerRespawnEvent>(nameof(PlayerRespawnEvent), "SpawnY", spawnReady, e => e.SpawnY = 96, () => _a.Spawn(0, 50, 60),
            () => (PlayerA.SpawnY == 96, $"serverSpawnY={PlayerA.SpawnY}"));
        await Game(() => { PlayerA.SpawnX = -1; PlayerA.SpawnY = -1; PlayerA.position = home; PlayerA.dead = false; });

        // Open air inside the cleared lab box, so no tile collision can move the player afterwards.
        await ResetArea();
        var air = new Microsoft.Xna.Framework.Vector2((_ox + 10) * 16, (_oy - 4) * 16);
        float wantedY = air.Y - 96;
        Task atHome() => Game(() => { PlayerA.position = home; PlayerA.unacknowledgedTeleports = 0; _b.Forget(); });
        await Mutate<PlayerTeleportEvent>(nameof(PlayerTeleportEvent), "TargetY", atHome, e => e.TargetY = wantedY, () => _a.Send(65, w =>
        {
            w.Write((byte)0);
            w.Write((short)_a.Slot);
            w.Write(air.X);
            w.Write(air.Y);
            w.Write((byte)0);
        }), () =>
        {
            // The server keeps simulating gravity, so check the exact position it relays to the other client.
            byte[]? relay = _b.Last(65);
            float relayed = relay is null ? float.NaN : BitConverter.ToSingle(relay, 7);
            return (Math.Abs(relayed - wantedY) < 0.5f, $"relayedY={relayed:0} wanted={wantedY:0}");
        });
        await atHome();

        Task emptySlot() => Game(() => PlayerA.inventory[6].TurnToAir());
        await Mutate<PlayerInventoryUpdateEvent>(nameof(PlayerInventoryUpdateEvent), "Prefix", emptySlot, e => e.Prefix = PrefixID.Massive,
            () => Slot(_a, 6, ItemID.CopperBroadsword, 1), () => (PlayerA.inventory[6].prefix == PrefixID.Massive, $"prefix={PlayerA.inventory[6].prefix}"));

        int pvpBuff = await Game(() => Array.IndexOf(Main.pvpBuff, true, 1));
        int otherBuff = await Game(() => Array.IndexOf(Main.pvpBuff, true, pvpBuff + 1));
        await Mutate<PlayerBuffApplyEvent>(nameof(PlayerBuffApplyEvent), "BuffType",
            () => Game(() => { PlayerA.hostile = PlayerB.hostile = true; _b.Forget(); }), e => e.BuffType = otherBuff, () => _a.Send(55, w =>
            {
                w.Write((byte)_b.Slot);
                w.Write((ushort)pvpBuff);
                w.Write(300);
            }), () => (_b.Got(55, p => BitConverter.ToUInt16(p, 1) == otherBuff), $"victim received buff {otherBuff}"));

        void drop() => _a.Send(21, w =>
        {
            w.Write((short)400);
            w.Write(home.X + 640);
            w.Write(home.Y - 320);
            w.Write(0f);
            w.Write(0f);
            w.Write((short)1);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((short)ItemID.CopperBroadsword);
        });
        bool worldItem(Func<WorldItem, bool> match) =>
            Enumerable.Range(0, Main.maxItems).Any(i => Main.item[i] is { IsAir: false } item && match(item));

        await Mutate<PlayerItemDropEvent>(nameof(PlayerItemDropEvent), "ItemType", ClearWorldItems, e => e.ItemType = ItemID.IronBar, drop,
            () => (worldItem(i => i.type == ItemID.IronBar), "world item replaced"));
        await Mutate<PlayerItemDropEvent>(nameof(PlayerItemDropEvent), "Prefix", ClearWorldItems, e => e.Prefix = PrefixID.Massive, drop,
            () => (worldItem(i => i.prefix == PrefixID.Massive), "world item prefix"));
        await Mutate<ItemDropEvent>(nameof(ItemDropEvent), "ItemType", ClearWorldItems, e => e.ItemType = ItemID.IronBar, drop,
            () => (worldItem(i => i.type == ItemID.IronBar), "world item replaced"));
        await Mutate<ItemDropEvent>(nameof(ItemDropEvent), "Stack", ClearWorldItems, e => { e.ItemType = ItemID.IronBar; e.Stack = 4; }, drop,
            () => (worldItem(i => i.type == ItemID.IronBar && i.stack == 4), "world stack 4"));
        await Mutate<ItemDropEvent>(nameof(ItemDropEvent), "Prefix", ClearWorldItems, e => e.Prefix = PrefixID.Massive, drop,
            () => (worldItem(i => i.prefix == PrefixID.Massive), "world item prefix"));

        await Mutate<WorldTilePlaceEvent>(nameof(WorldTilePlaceEvent), "Style", ResetArea, e => e.Style = 1,
            () => Tile(_a, 1, _ox, _oy + 9, TileID.Torches),
            () => (Main.tile[_ox, _oy + 9].active() && Main.tile[_ox, _oy + 9].frameY == 22, $"frameY={Main.tile[_ox, _oy + 9].frameY} (torch style 1 is 22)"));

        await Case(nameof(WorldTimeUpdateEvent), "mutate:IsDayTime", async () =>
        {
            When<WorldTimeUpdateEvent>(e => e.IsDayTime = true);
            await Fire<WorldTimeUpdateEvent>(() => Game(() => { Main.dayTime = true; Main.time = Main.dayLength - 0.5; }));
            bool day = await Game(() => Main.dayTime);
            return Verdict(day, $"day={day}");
        });
        await Case(nameof(WorldWeatherUpdateEvent), "mutate:IsRaining", async () =>
        {
            await Game(() => Main.raining = false);
            await Settle(5);
            When<WorldWeatherUpdateEvent>(e => e.IsRaining = false);
            WorldWeatherUpdateEvent? seen = await Fire<WorldWeatherUpdateEvent>(() => Game(() => { Main.rainTime = 20000; Main.raining = true; }));
            bool raining = await Game(() => Main.raining);
            return Verdict(seen is not null && !raining, $"raining={raining}");
        });

        await EngineCase<WorldInvasionEvent>(nameof(WorldInvasionEvent), "mutate:InvasionType", e => e.InvasionType = 3, () =>
        {
            Main.invasionType = 0;
            Main.invasionDelay = 0;
            PlayerA.statLifeMax = PlayerA.statLifeMax2 = 400;
            Main.StartInvasion(1);
            int type = Main.invasionType;
            Main.invasionType = 0;
            return (type == 3, $"type={type}");
        });

        await ClearHostiles();
        await EngineCase<NpcSpawnAttemptEvent>(nameof(NpcSpawnAttemptEvent), "mutate:X", e => e.X = (_ox + 5) * 16, () =>
        {
            int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_WorldEvent(), (int)SkyPoint.X, (int)SkyPoint.Y, NPCID.Zombie);
            return (Math.Abs(Main.npc[i].Bottom.X - (_ox + 5) * 16) < 1, $"x={Main.npc[i].Bottom.X}");
        });
        await EngineCase<NpcSpawnAttemptEvent>(nameof(NpcSpawnAttemptEvent), "mutate:Y", e => e.Y = (_oy - 3) * 16, () =>
        {
            int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_WorldEvent(), (int)SkyPoint.X, (int)SkyPoint.Y, NPCID.Zombie);
            return (Math.Abs(Main.npc[i].Bottom.Y - (_oy - 3) * 16) < 1, $"y={Main.npc[i].Bottom.Y}");
        });
        await ClearHostiles();

        (bool, string) killSlimeThen(Func<bool> verify, string note)
        {
            int slime = NPC.NewNPC(new Terraria.DataStructures.EntitySource_WorldEvent(), (int)SkyPoint.X, (int)SkyPoint.Y, NPCID.BlueSlime);
            Main.npc[slime].StrikeNPC(100000, 0f, 0);
            return (verify(), note);
        }

        await ClearWorldItems();
        await EngineCase<NpcLootEvent>(nameof(NpcLootEvent), "mutate:Stack", e => { if (e.ItemType == ItemID.Gel) e.Stack = 30; },
            () => killSlimeThen(() => worldItem(i => i.type == ItemID.Gel && i.stack == 30), "gel stack 30"));
        await ClearWorldItems();
        await EngineCase<NpcLootEvent>(nameof(NpcLootEvent), "mutate:Prefix", e => { if (e.ItemType == ItemID.Gel) { e.ItemType = ItemID.CopperBroadsword; e.Stack = 1; e.Prefix = PrefixID.Massive; } },
            () => killSlimeThen(() => worldItem(i => i.type == ItemID.CopperBroadsword && i.prefix == PrefixID.Massive), "prefixed drop"));
        await ClearWorldItems();
        await EngineCase<NpcDropEvent>(nameof(NpcDropEvent), "mutate:Stack", e => { if (e.ItemType == ItemID.Gel) e.Stack = 31; },
            () => killSlimeThen(() => worldItem(i => i.type == ItemID.Gel && i.stack == 31), "gel stack 31"));
        await ClearWorldItems();
    }
}
