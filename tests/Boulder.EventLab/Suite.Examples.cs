using Boulder.Protocol;
using Boulder.Sdk.Networking;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.EventLab;

/// <summary>
/// Behaviour of the six example plugins, loaded together as shipped. This suite registers no event handlers or
/// rules of its own, so every observed difference comes from an example. Where possible the same action is
/// repeated after unloading the plugin to show what vanilla does.
/// </summary>
public sealed partial class LabPlugin
{
    private Task Reload(string id) => Command($"bplugins reload {id}");

    private async Task<bool> Unload(string id) => (await Command($"bplugins unload {id}")).Contains("Unloaded");

    private Task LoadExample(string project) => Command($"bplugins load {project}/{project}.dll");

    private void WriteConfig(string pluginId, string json)
    {
        string directory = Path.Combine(Path.GetDirectoryName(_context.DataDirectory)!, pluginId);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "config.json"), json);
    }

    private async Task RunExampleSuiteAsync()
    {
        bool joined = await JoinBots();
        Record("lab", "two clients joined", joined);
        if (!joined)
        {
            return;
        }

        (_ox, _oy) = await Game(() => (Main.spawnTileX + 25, Main.spawnTileY - 50));
        await ResetArea();
        await Section("AdvancedCombat", CombatExample);
        await Section("CustomNpcAi", NpcAiExample);
        await Section("PacketInspector", PacketExample);
        await Section("WorldModification", WorldExample);
        await Section("GameplayRules", RulesExample);
        await Section("AdvancedHook", HookExample);
        _a.Dispose();
        _b.Dispose();
    }

    // ---- AdvancedCombat ----

    private async Task CombatExample()
    {
        const string name = "AdvancedCombat";
        // Isolate CombatExample in the sky test box above spawn so Town NPCs (e.g. the Guide, whose wooden
        // arrow deals 12 base damage) cannot shoot the test zombie during the settle window.
        await Game(() =>
        {
            PlayerA.position = new Vector2((_ox + 10) * 16, (_oy + 10) * 16 - PlayerA.height);
            PlayerA.dead = false;
            PlayerA.statLife = PlayerA.statLifeMax2 = 400;
        });

        // The path a real client takes: packet 28, which makes the server run NPC.StrikeNPC for that player.
        // A fresh NPC next to the attacker each time, so despawn (which also zeroes life) cannot interfere.
        async Task<int> ClientStrike(int damage, bool crit)
        {
            await ClearHostiles();
            (int zombie, byte generation) = await Game(() =>
            {
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Main.projectile[i].active = false;
                }

                int index = NPC.NewNPC(new EntitySource_WorldEvent(), (int)PlayerA.position.X + 64, (int)PlayerA.position.Y, NPCID.Zombie);
                NPC npc = Main.npc[index];
                npc.life = npc.lifeMax = 100000;
                npc.defense = 0;
                return (index, (byte)npc.generation);
            });
            _a.Send(28, w =>
            {
                w.Write((byte)zombie);
                w.Write(generation);
                w.Write((short)damage);
                w.Write(0f);
                w.Write((byte)2);
                w.Write((byte)(crit ? 1 : 0));
            });
            await Settle(20);
            return await Game(() => Main.npc[zombie].active ? 100000 - Main.npc[zombie].life : -1);
        }

        async Task<int> Pvp(short damage)
        {
            await Game(() =>
            {
                PlayerA.hostile = PlayerB.hostile = true;
                PlayerB.statLife = PlayerB.statLifeMax = PlayerB.statLifeMax2 = 400;
                PlayerB.immune = false;
                PlayerB.immuneTime = 0;
                Array.Clear(PlayerB.hurtCooldowns);
            });
            _b.Forget();
            Hurt(_a, _b.Slot, damage, true);
            await Settle(20);
            byte[]? received = _b.Last(117);
            return received is null ? -1 : S16(received, received.Length - 5);
        }

        int normal = await ClientStrike(100, false);
        int critical = await ClientStrike(100, true);
        int duel = await Pvp(90);
        int capped = await Pvp(400);
        string stats = await Command("combatstats");
        Record(name, "PvE hit from a client is multiplied by 1.25 on the server", normal == 125, $"dealt={normal}");
        Record(name, "PvE critical applies the extra 1.5 (then vanilla doubling)", critical == 376, $"dealt={critical}, expected 188*2");
        Record(name, "PvP damage delivered to the victim is halved", duel == 45, $"victim received {duel} of 90");
        Record(name, "PvP damage is capped at 150 before halving", capped == 75, $"victim received {capped} of 400");
        Record(name, "/combatstats counts evaluated hits", stats.Contains("evaluated") && !stats.Contains(" 0 hit"), stats);

        await Unload("boulder.example.combat");
        int vanillaStrike = await ClientStrike(100, false);
        int vanillaDuel = await Pvp(90);
        Record(name, "after unload the same actions are vanilla", vanillaStrike == 100 && vanillaDuel == 90, $"strike={vanillaStrike} pvp={vanillaDuel}");
        await ClearHostiles();
    }

    // ---- CustomNpcAi ----

    private async Task NpcAiExample()
    {
        const string name = "CustomNpcAi";
        await ResetArea();

        // Real server ticks (players are online): the engine runs NPC.AI itself.
        async Task<(float Speed, float Travelled, bool Synced)> Run(int type, bool wounded)
        {
            await ClearHostiles();
            int index = await Game(() =>
            {
                PlayerA.position = new Vector2((_ox + 30) * 16, (_oy + 10) * 16 - PlayerA.height);
                PlayerA.dead = false;
                PlayerA.statLife = PlayerA.statLifeMax2 = 400;
                PlayerB.position = new Vector2((_ox - 400) * 16, PlayerA.position.Y);
                int i = NPC.NewNPC(new EntitySource_WorldEvent(), (_ox + 2) * 16, (_oy + 10) * 16, type);
                Main.npc[i].lifeMax = 1000;
                Main.npc[i].life = wounded ? 100 : 1000;
                Main.npc[i].target = PlayerA.whoAmI;
                return i;
            });
            await Settle(15);
            float startX = await Game(() => Main.npc[index].position.X);
            _a.Forget();
            float fastest = 0f;
            for (int sample = 0; sample < 12; sample++)
            {
                await Settle(3);
                fastest = Math.Max(fastest, await Game(() => Main.npc[index].velocity.X));
            }

            float travelled = await Game(() => Main.npc[index].position.X) - startX;
            return (fastest, travelled, _a.Got(23, p => p[0] == index));
        }

        var healthy = await Run(NPCID.Zombie, false);
        var wounded = await Run(NPCID.Zombie, true);
        var otherType = await Run(NPCID.Skeleton, true);
        Record(name, "wounded zombie reaches the configured speed toward its target", wounded.Speed >= 3.4f, $"maxVx={wounded.Speed:0.00} (config 3.5)");
        Record(name, "wounded zombie covers clearly more ground than a healthy one", wounded.Travelled > healthy.Travelled * 1.8f,
            $"healthy={healthy.Travelled:0}px (maxVx={healthy.Speed:0.00}) wounded={wounded.Travelled:0}px");
        Record(name, "other NPC types are untouched", otherType.Speed < 3.4f, $"skeleton maxVx={otherType.Speed:0.00}");
        Record(name, "mutated NPC is synced to clients", wounded.Synced, $"packet23={wounded.Synced}");

        await Unload("boulder.example.npcai");
        var vanilla = await Run(NPCID.Zombie, true);
        Record(name, "after unload a wounded zombie behaves like vanilla", vanilla.Speed < 3.4f, $"maxVx={vanilla.Speed:0.00} travelled={vanilla.Travelled:0}px");
        await ClearHostiles();
    }

    // ---- PacketInspector ----

    private async Task PacketExample()
    {
        const string name = "PacketInspector";
        async Task<(long Inbound, long Rejected, string Text)> Stats()
        {
            string text = await Command("packetstats");
            long Number(string line) => long.Parse(new string(line.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray()));
            string? heal = text.Split('\n').FirstOrDefault(l => l.Contains("Inbound EffectHeal"));
            string rejected = text.Split('\n').First(l => l.Contains("Rejected packets"));
            return (heal is null ? 0 : Number(heal.Split(':')[1]), Number(rejected.Split(':')[1]), text);
        }

        var before = await Stats();
        for (int i = 0; i < 300; i++)
        {
            Heal(_a, 1);
            if (i % 50 == 49)
            {
                await Settle(10);
            }
        }

        await Settle(30);
        var after = await Stats();
        Record(name, "counts real inbound packets", after.Inbound - before.Inbound == 300, $"EffectHeal inbound +{after.Inbound - before.Inbound} for 300 sent");
        Record(name, "reports outbound traffic too", after.Text.Contains("Outbound"), after.Text.Split('\n').Skip(1).FirstOrDefault() ?? "");

        _b.Forget();
        Heal(_a, 30000);
        await Settle(20);
        bool clamped = _b.Got(35, p => S16(p, 1) == 500);
        bool leaked = _b.Got(35, p => S16(p, 1) == 30000);
        Record(name, "typed handler clamps an impossible heal before it is relayed", clamped && !leaked, $"observer got500={clamped} got30000={leaked}");

        _context.PacketService!.RegisterFilter(Metadata.Id,
            (int _, PacketDirection direction, PacketId id, ReadOnlySpan<byte> payload, out string? reason) =>
            {
                reason = "lab";
                return !(direction == PacketDirection.Inbound && id == PacketId.EffectHeal && payload.Length >= 3 && payload[1] == 13);
            });
        Heal(_a, 13);
        await Settle(20);
        var rejectedAfter = await Stats();
        Record(name, "logs and counts rejected packets", rejectedAfter.Rejected == after.Rejected + 1, $"rejected {after.Rejected} -> {rejectedAfter.Rejected}");

        await Unload("boulder.example.packets");
        _b.Forget();
        Heal(_a, 30000);
        await Settle(20);
        Record(name, "after unload the clamp is gone", _b.Got(35, p => S16(p, 1) == 30000), "observer received 30000");
    }

    // ---- WorldModification ----

    private async Task WorldExample()
    {
        const string name = "WorldModification";
        await ResetArea();
        await Game(() => PlayerA.position = new Vector2((_ox + 15) * 16, (_oy - 2) * 16));
        (int px, int py) = await Game(() => (_context.Server.GetPlayer(_a.Slot)!.TileX, _context.Server.GetPlayer(_a.Slot)!.TileY));
        int x0 = px - 10, y0 = py + 3;
        int Stones() => Enumerable.Range(x0, 20).Count(x => Main.tile[x, y0].active() && Main.tile[x, y0].type == TileID.Stone);

        async Task RunPlatform()
        {
            await Game(() => PlayerA.position = new Vector2((_ox + 15) * 16, (_oy - 2) * 16));
            _a.Forget();
            _b.Forget();
            Chat(_a, "/platform");
            await Settle(40);
        }

        await RunPlatform();
        int refused = await Game(Stones);
        Record(name, "a player without permission is refused", refused == 0, $"stone tiles={refused}");

        _context.Server.GetPlayer(_a.Slot)!.SetGroup("owner");
        await RunPlatform();
        (int stones, int walls, int water) = await Game(() => (
            Stones(),
            Enumerable.Range(x0, 20).Count(x => Main.tile[x, y0 - 3].wall == WallID.Stone),
            Enumerable.Range(x0, 20).Count(x => Main.tile[x, y0 - 1].liquid > 0)));
        Record(name, "/platform places the stone row in the real world", stones == 20, $"stone={stones}/20");
        Record(name, "places the walls above it", walls == 20, $"walls={walls}/20");
        Record(name, "places water", water >= 1, $"wet cells={water} (liquid settles after placement)");
        bool Covers(byte[] p) => p.Length >= 4 && Math.Abs(S16(p, 0) - x0) <= 50 && Math.Abs(S16(p, 2) - y0) <= 50;
        Record(name, "syncs the region to the acting client and to another client", _a.Got(20, Covers) && _b.Got(20, Covers),
            $"actor={_a.Got(20, Covers)} observer={_b.Got(20, Covers)}");
        _context.Server.GetPlayer(_a.Slot)!.SetGroup("guest");
    }

    // ---- GameplayRules ----

    private async Task RulesExample()
    {
        const string name = "GameplayRules";
        (int sx, int sy) = await Game(() => (Main.spawnTileX, Main.spawnTileY));
        int nearX = sx + 8, nearY = sy - 12;

        async Task<bool> Mine(int x, int y)
        {
            await Game(() =>
            {
                Main.tile[x, y].ClearEverything();
                SetSolid(x, y, TileID.Stone);
            });
            _a.Forget();
            Tile(_a, 0, x, y);
            await Settle(20);
            return await Game(() => !Main.tile[x, y].active());
        }

        bool minedNear = await Mine(nearX, nearY);
        bool resynced = _a.Got(20);
        bool minedFar = await Mine(sx + 45, sy - 50);
        Record(name, "mining next to spawn is refused and the tile is resent", !minedNear && resynced, $"mined={minedNear} resync={resynced}");
        Record(name, "mining outside the radius is allowed", minedFar, $"mined={minedFar}");
        _context.Server.GetPlayer(_a.Slot)!.SetGroup("owner");
        Record(name, "the bypass permission lifts spawn protection", await Mine(nearX, nearY), "owner group");
        _context.Server.GetPlayer(_a.Slot)!.SetGroup("guest");

        async Task<bool> EnablePvp(bool hardmode)
        {
            await Game(() => { Main.hardMode = hardmode; PlayerA.hostile = false; });
            Pvp(_a, true);
            await Settle(20);
            bool hostile = await Game(() => PlayerA.hostile);
            await Game(() => Main.hardMode = false);
            return hostile;
        }

        bool early = await EnablePvp(false);
        bool late = await EnablePvp(true);
        Record(name, "PvP is refused before hardmode and allowed in hardmode", !early && late, $"preHardmode={early} hardmode={late}");

        WriteConfig("boulder.example.rules", """{ "BossSummonsOnlyInHardmode": true, "BonusDropItemId": 22, "BonusDropStack": 5 }""");
        await Reload("boulder.example.rules");
        await Game(() => { Main.dayTime = false; Main.time = 100; });
        _a.Send(61, w =>
        {
            w.Write((short)_a.Slot);
            w.Write((short)NPCID.EyeofCthulhu);
        });
        await Settle(30);
        bool summoned = await Game(() => NPC.AnyNPCs(NPCID.EyeofCthulhu));
        Record(name, "boss summon is refused before hardmode when configured", !summoned, $"eyeSpawned={summoned}");

        async Task<bool> SlimeDropsBonus()
        {
            await ClearHostiles();
            await ClearWorldItems();
            return await Game(() =>
            {
                int slime = NPC.NewNPC(new EntitySource_WorldEvent(), (int)SkyPoint.X, (int)SkyPoint.Y, NPCID.BlueSlime);
                Main.npc[slime].StrikeNPC(100000, 0f, 0);
                return Enumerable.Range(0, Main.maxItems).Any(i => Main.item[i] is { IsAir: false } it && it.type == ItemID.IronBar && it.stack >= 5);
            });
        }

        Record(name, "the loot rule adds the configured bonus drop", await SlimeDropsBonus(), "5 iron bars");
        await Unload("boulder.example.rules");
        bool vanillaNear = await Mine(nearX, nearY);
        bool vanillaBonus = await SlimeDropsBonus();
        Record(name, "after unload spawn can be mined and there is no bonus drop", vanillaNear && !vanillaBonus, $"mined={vanillaNear} bonus={vanillaBonus}");
        await ClearWorldItems();
    }

    // ---- AdvancedHook ----

    private async Task HookExample()
    {
        const string name = "AdvancedHook";
        string hooked = await Game(() => Lang.GetNPCNameValue(NPCID.Zombie));
        Record(name, "postfix changes a real return value", hooked.EndsWith(ExampleSuffix, StringComparison.Ordinal), hooked);

        // Natural spawning around a surface player at night, driven by the engine's own spawner.
        Task<int> SpawnPasses() => Game(() =>
        {
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                if (!Main.npc[i].townNPC)
                {
                    Main.npc[i].active = false;
                }
            }

            Main.dayTime = false;
            Main.time = 100;
            PlayerA.position = new Vector2((Main.spawnTileX + 300) * 16, (Main.spawnTileY - 3) * 16);
            PlayerA.active = true;
            PlayerA.townNPCs = 0;
            for (int pass = 0; pass < 4000; pass++)
            {
                NPC.SpawnNPC();
            }

            return Enumerable.Range(0, Main.maxNPCs).Count(i => Main.npc[i].active && !Main.npc[i].friendly && !Main.npc[i].townNPC);
        });

        int normal = await SpawnPasses();
        await Command("peaceful");
        int peaceful = await SpawnPasses();
        await Command("peaceful");
        int again = await SpawnPasses();
        Record(name, "peaceful mode prefix stops the engine's natural spawning", normal > 0 && peaceful == 0, $"normal={normal} peaceful={peaceful}");
        Record(name, "turning it off restores spawning", again > 0, $"spawned={again}");

        await Unload("boulder.example.hook");
        string restored = await Game(() => Lang.GetNPCNameValue(NPCID.Zombie));
        Record(name, "unload restores the original method", !restored.EndsWith(ExampleSuffix, StringComparison.Ordinal) && _hooks.GetAllHooks().Count == 0, restored);
        await ClearHostiles();
    }
}
