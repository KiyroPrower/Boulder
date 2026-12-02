using Boulder.Sdk.Events;
using Terraria;
using Terraria.ID;

namespace Boulder.EventLab;

/// <summary>World events: player tile edits, interactions, chests, and engine-polled world state.</summary>
public sealed partial class LabPlugin
{
    private int _ox;
    private int _oy;

    /// <summary>A cleared box above spawn (inside the sections sent to the bots) with a stone floor.</summary>
    private Task ResetArea() => Game(() =>
    {
        for (int x = _ox - 6; x < _ox + 40; x++)
        {
            for (int y = _oy - 12; y < _oy + 14; y++)
            {
                Main.tile[x, y].ClearEverything();
                if (y >= _oy + 10)
                {
                    SetSolid(x, y, TileID.Stone);
                }
            }
        }

        _a.Forget();
        _b.Forget();
        PlayerA.chest = -1;
    });

    private static void SetSolid(int x, int y, ushort type)
    {
        Main.tile[x, y].active(true);
        Main.tile[x, y].type = type;
    }

    private async Task RunTileCases()
    {
        (_ox, _oy) = await Game(() => (Main.spawnTileX + 25, Main.spawnTileY - 50));
        int x = _ox, y = _oy;

        bool active() => Main.tile[x, y].active();
        async Task empty()
        {
            await ResetArea();
            await Hold(ItemID.DirtBlock, 99);
        }

        async Task stoneThere()
        {
            await ResetArea();
            await Game(() => SetSolid(x, y, TileID.Stone));
            await Hold(ItemID.CopperPickaxe);
        }

        void place() => Tile(_a, 1, x, y, TileID.Dirt);
        void mine() => Tile(_a, 0, x, y);

        await ObserveAndCancel<TileEditEvent>(nameof(TileEditEvent), empty, place, active);
        await ObserveAndCancel<WorldTileUpdateEvent>(nameof(WorldTileUpdateEvent), empty, place, active);
        await Mutate<WorldTileUpdateEvent>(nameof(WorldTileUpdateEvent), "TileData", empty, e => e.TileData = (short)TileID.Stone, place,
            () => (active() && Main.tile[x, y].type == TileID.Stone, $"type={Main.tile[x, y].type}"));

        await ObserveAndCancel<WorldTilePlaceEvent>(nameof(WorldTilePlaceEvent), empty, place, active);
        await Mutate<WorldTilePlaceEvent>(nameof(WorldTilePlaceEvent), "TileType", empty, e => e.TileType = TileID.Stone, place,
            () => (active() && Main.tile[x, y].type == TileID.Stone, $"type={Main.tile[x, y].type}"));

        // Packet 79 (multi-tile object): a work bench standing on the floor.
        void placeBench() => _a.Send(79, w =>
        {
            w.Write((short)(x + 4));
            w.Write((short)(y + 9));
            w.Write((short)TileID.WorkBenches);
            w.Write((short)0);
            w.Write((byte)0);
            w.Write((sbyte)-1);
            w.Write(true);
        });
        async Task benchReady()
        {
            await ResetArea();
            await Hold(ItemID.WorkBench, 9);
        }

        await ObserveAndCancel<WorldTilePlaceEvent>(nameof(WorldTilePlaceEvent) + " (packet 79)", benchReady, placeBench,
            () => Main.tile[x + 4, y + 9].active() && Main.tile[x + 4, y + 9].type == TileID.WorkBenches);

        await ObserveAndCancel<WorldTileBreakEvent>(nameof(WorldTileBreakEvent), stoneThere, mine, () => !active());

        void wall() => Tile(_a, 3, x, y, WallID.Stone);
        async Task wallReady()
        {
            await ResetArea();
            await Hold(ItemID.StoneWall, 99);
        }

        await ObserveAndCancel<WorldWallUpdateEvent>(nameof(WorldWallUpdateEvent), wallReady, wall, () => Main.tile[x, y].wall == WallID.Stone);
        await Mutate<WorldWallUpdateEvent>(nameof(WorldWallUpdateEvent), "WallType", wallReady, e => e.WallType = WallID.Wood, wall,
            () => (Main.tile[x, y].wall == WallID.Wood, $"wall={Main.tile[x, y].wall}"));

        async Task cup()
        {
            await ResetArea();
            await Game(() =>
            {
                SetSolid(x - 1, y, TileID.Stone);
                SetSolid(x + 1, y, TileID.Stone);
                SetSolid(x, y + 1, TileID.Stone);
            });
            await Hold(ItemID.WaterBucket);
        }

        void pour() => _a.Send(48, w =>
        {
            w.Write((short)x);
            w.Write((short)y);
            w.Write((byte)255);
            w.Write((byte)0);
        });
        await ObserveAndCancel<WorldLiquidUpdateEvent>(nameof(WorldLiquidUpdateEvent), cup, pour, () => Main.tile[x, y].liquid > 0);
        await Mutate<WorldLiquidUpdateEvent>(nameof(WorldLiquidUpdateEvent), "Amount", cup, e => e.Amount = 64, pour,
            () => (Main.tile[x, y].liquid == 64, $"liquid={Main.tile[x, y].liquid}"));
        await Mutate<WorldLiquidUpdateEvent>(nameof(WorldLiquidUpdateEvent), "LiquidType", cup, e => e.LiquidType = 2, pour,
            () => (Main.tile[x, y].liquidType() == 2, $"liquidType={Main.tile[x, y].liquidType()}"));

        await RunInteractionCases(x, y);
        await RunChestCases(x, y);
    }

    private async Task RunInteractionCases(int x, int y)
    {
        const string name = nameof(PlayerInteractionEvent);

        async Task door()
        {
            await ResetArea();
            await Game(() =>
            {
                SetSolid(x + 8, y + 6, TileID.Stone);
                WorldGen.PlaceTile(x + 8, y + 9, TileID.ClosedDoor, true, true);
            });
        }

        await ObserveAndCancel<PlayerInteractionEvent>(name + " (door)", door, () => _a.Send(19, w =>
        {
            w.Write((byte)0);
            w.Write((short)(x + 8));
            w.Write((short)(y + 8));
            w.Write((byte)1);
        }), () => Main.tile[x + 8, y + 8].type == TileID.OpenDoor);

        short leverFrame = 0;
        async Task lever()
        {
            await ResetArea();
            leverFrame = await Game(() =>
            {
                WorldGen.PlaceTile(x + 12, y + 9, TileID.Switches, true, true);
                return Main.tile[x + 12, y + 9].frameY;
            });
        }

        await ObserveAndCancel<PlayerInteractionEvent>(name + " (switch)", lever, () => _a.Send(59, w =>
        {
            w.Write((short)(x + 12));
            w.Write((short)(y + 9));
        }), () => Main.tile[x + 12, y + 9].frameY != leverFrame);

        int signId = -1;
        async Task sign()
        {
            await ResetArea();
            signId = await Game(() =>
            {
                for (int i = 0; i < Main.sign.Length; i++)
                {
                    Main.sign[i] = null;
                }

                WorldGen.PlaceTile(x + 16, y + 9, TileID.Signs, true, true);
                return Sign.ReadSign(x + 16, y + 9);
            });
        }

        await ObserveAndCancel<PlayerInteractionEvent>(name + " (sign-read)", sign, () => _a.Send(46, w =>
        {
            w.Write((short)(x + 16));
            w.Write((short)(y + 9));
        }), () => _a.Got(47));

        await ObserveAndCancel<PlayerInteractionEvent>(name + " (sign-edit)", sign, () => _a.Send(47, w =>
        {
            w.Write((short)signId);
            w.Write((short)Main.sign[signId]!.x);
            w.Write((short)Main.sign[signId]!.y);
            w.Write("lab-sign");
            w.Write((byte)_a.Slot);
            w.Write((byte)0);
        }), () => Main.sign[signId]?.text == "lab-sign");
    }

    private async Task RunChestCases(int x, int y)
    {
        int chest = -1;
        async Task closed()
        {
            await ResetArea();
            chest = await Game(() =>
            {
                for (int i = 0; i < Main.chest.Length; i++)
                {
                    if (Main.chest[i] is { } old && old.x == x + 20)
                    {
                        Chest.DestroyChestDirect(old.x, old.y, i);
                    }
                }

                return WorldGen.PlaceChest(x + 20, y + 9);
            });
        }

        void open() => _a.Send(31, w =>
        {
            w.Write((short)Main.chest[chest]!.x);
            w.Write((short)Main.chest[chest]!.y);
        });
        await ObserveAndCancel<WorldChestOpenEvent>(nameof(WorldChestOpenEvent), closed, open, () => PlayerA.chest == chest);

        await Case(nameof(WorldChestCloseEvent), "observe", async () =>
        {
            await closed();
            open();
            await Settle(20);
            WorldChestCloseEvent? seen = await Fire<WorldChestCloseEvent>(() =>
            {
                _a.Send(33, w =>
                {
                    w.Write((short)-1);
                    w.Write((short)0);
                    w.Write((short)0);
                    w.Write((byte)0);
                });
                return Task.CompletedTask;
            });
            return Verdict(seen is not null && seen.PreviousChestIndex == chest, $"previous={seen?.PreviousChestIndex} expected={chest}");
        });
    }

    private async Task RunWorldStateCases()
    {
        // ---- time: only day/night transitions are reported ----
        Task dusk() => Game(() =>
        {
            Main.dayTime = true;
            Main.time = Main.dayLength - 0.5;
            Main.bloodMoon = false;
        });

        await Case(nameof(WorldTimeUpdateEvent), "observe", async () =>
        {
            WorldTimeUpdateEvent? seen = await Fire<WorldTimeUpdateEvent>(dusk);
            bool night = await Game(() => !Main.dayTime);
            return Verdict(seen is { IsDayTime: false } && night, $"night={night}");
        });
        await Case(nameof(WorldTimeUpdateEvent), "cancel", async () =>
        {
            When<WorldTimeUpdateEvent>(e => e.Cancel("lab"));
            WorldTimeUpdateEvent? seen = await Fire<WorldTimeUpdateEvent>(dusk);
            bool stillDay = await Game(() => Main.dayTime);
            return Verdict(seen is not null && stillDay, $"stillDay={stillDay}");
        });
        await Case(nameof(WorldTimeUpdateEvent), "mutate:Time", async () =>
        {
            When<WorldTimeUpdateEvent>(e => e.Time = 5000);
            await Fire<WorldTimeUpdateEvent>(dusk);
            double time = await Game(() => Main.time);
            return Verdict(time is >= 5000 and < 5400, $"time={time:0}");
        });

        // ---- weather (polled) ----
        async Task dry()
        {
            await Game(() => Main.raining = false);
            await Settle(5);
        }

        Func<Task> startRain = () => Game(() =>
        {
            Main.rainTime = 20000;
            Main.raining = true;
        });
        await Case(nameof(WorldWeatherUpdateEvent), "observe", async () =>
        {
            await dry();
            WorldWeatherUpdateEvent? seen = await Fire(startRain, (WorldWeatherUpdateEvent e) => e.IsRaining);
            return Verdict(seen is not null);
        });
        await Case(nameof(WorldWeatherUpdateEvent), "cancel", async () =>
        {
            await dry();
            When<WorldWeatherUpdateEvent>(e => { if (e.IsRaining) e.Cancel("lab"); });
            WorldWeatherUpdateEvent? seen = await Fire(startRain, (WorldWeatherUpdateEvent e) => e.CancelledBy is not null);
            bool raining = await Game(() => Main.raining);
            return Verdict(seen is not null && !raining, $"raining={raining}");
        });
        await Case(nameof(WorldWeatherUpdateEvent), "mutate:WindSpeedTarget", async () =>
        {
            await dry();
            When<WorldWeatherUpdateEvent>(e => e.WindSpeedTarget = 0.5f);
            await Fire<WorldWeatherUpdateEvent>(startRain);
            float wind = await Game(() => Main.windSpeedTarget);
            return Verdict(Math.Abs(wind - 0.5f) < 0.001f, $"wind={wind}");
        });
        await dry();

        // ---- global events (polled flags) ----
        async Task calmNight()
        {
            await Game(() =>
            {
                Main.dayTime = false;
                Main.time = 100;
                Main.bloodMoon = false;
            });
            await Settle(5);
        }

        Func<Task> redMoon = () => Game(() => Main.bloodMoon = true);
        await Case(nameof(WorldEventStartEvent), "observe (polled)", async () =>
        {
            await calmNight();
            WorldEventStartEvent? seen = await Fire(redMoon, (WorldEventStartEvent e) => e.EventKind == "bloodMoon");
            return Verdict(seen is not null);
        });
        await Case(nameof(WorldEventEndEvent), "observe", async () =>
        {
            WorldEventEndEvent? seen = await Fire<WorldEventEndEvent>(() => Game(() => Main.bloodMoon = false), e => e.EventKind == "bloodMoon");
            return Verdict(seen is not null);
        });
        await Case(nameof(WorldEventStartEvent), "cancel (polled)", async () =>
        {
            await calmNight();
            When<WorldEventStartEvent>(e => e.Cancel("lab"));
            WorldEventStartEvent? seen = await Fire(redMoon, (WorldEventStartEvent e) => e.EventKind == "bloodMoon");
            bool red = await Game(() => Main.bloodMoon);
            return Verdict(seen is not null && !red, $"bloodMoon={red}");
        });

        await Case(nameof(WorldEventStartEvent), "cancel (meteor)", async () =>
        {
            When<WorldEventStartEvent>(e => e.Cancel("lab"));
            Clear<WorldEventStartEvent>();
            bool dropped = await Game(() => WorldGen.dropMeteor());
            WorldEventStartEvent? seen = All<WorldEventStartEvent>().FirstOrDefault(e => e.EventKind == "meteor");
            return Verdict(seen is not null && !dropped, $"event={(seen is not null)} meteorDropped={dropped}");
        });

        void summonEye() => _a.Send(61, w =>
        {
            w.Write((short)_a.Slot);
            w.Write((short)NPCID.EyeofCthulhu);
        });
        Task noEye() => Game(() =>
        {
            Main.dayTime = false;
            Main.time = 100;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                if (Main.npc[i].type == NPCID.EyeofCthulhu)
                {
                    Main.npc[i].active = false;
                }
            }
        });
        await ObserveAndCancel<WorldEventStartEvent>(nameof(WorldEventStartEvent) + " (boss summon)", noEye, summonEye,
            () => NPC.AnyNPCs(NPCID.EyeofCthulhu));
        await noEye();

        // ---- invasion ----
        async Task noInvasion() => await Game(() =>
        {
            Main.invasionType = 0;
            Main.invasionSize = 0;
            Main.invasionDelay = 0;
            PlayerA.statLifeMax = PlayerA.statLifeMax2 = 400;
        });

        async Task invasionCase(string check, Action<WorldInvasionEvent>? act, Func<(bool, string)> verify)
        {
            await Case(nameof(WorldInvasionEvent), check, async () =>
            {
                await noInvasion();
                if (act is not null)
                {
                    When(act);
                }

                Clear<WorldInvasionEvent>();
                (bool ok, string note) = await Game(() =>
                {
                    Main.StartInvasion(1);
                    return verify();
                });
                return Verdict(Count<WorldInvasionEvent>() > 0 && ok, note);
            });
        }

        await invasionCase("observe", null, () => (Main.invasionType == 1, $"type={Main.invasionType}"));
        await invasionCase("cancel", e => e.Cancel("lab"), () => (Main.invasionType == 0, $"type={Main.invasionType}"));
        await invasionCase("mutate:InvasionSize", e => e.InvasionSize = 7, () => (Main.invasionSize == 7, $"size={Main.invasionSize}"));
        await noInvasion();

        // ---- saving ----
        await Case(nameof(WorldSavingEvent), "observe", async () =>
        {
            Clear<WorldSavingEvent>();
            Clear<WorldSavedEvent>();
            await Game(() => Terraria.IO.WorldFile.SaveWorld());
            Record(nameof(WorldSavedEvent), "observe", Count<WorldSavedEvent>() > 0);
            return Verdict(Count<WorldSavingEvent>() > 0);
        });
        await Case(nameof(WorldSavingEvent), "cancel", async () =>
        {
            string path = await Game(() => Main.worldPathName);
            DateTime before = File.GetLastWriteTimeUtc(path);
            When<WorldSavingEvent>(e => e.Cancel("lab"));
            await Game(() => Terraria.IO.WorldFile.SaveWorld());
            await Settle(20);
            return Verdict(File.GetLastWriteTimeUtc(path) == before, "world file untouched");
        });

        // ---- hardmode last: it rewrites the disposable world if the cancel fails ----
        await Case(nameof(WorldEventStartEvent), "cancel (hardmode)", async () =>
        {
            When<WorldEventStartEvent>(e => e.Cancel("lab"));
            Clear<WorldEventStartEvent>();
            await Game(() => WorldGen.StartHardmode(false));
            await Settle(30);
            bool hard = await Game(() => Main.hardMode);
            return Verdict(All<WorldEventStartEvent>().Any(e => e.EventKind == "hardmode") && !hard, $"hardMode={hard}");
        });
    }
}
