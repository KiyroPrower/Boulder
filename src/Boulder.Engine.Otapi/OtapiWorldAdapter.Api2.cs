using Boulder.Protocol;
using Boulder.Sdk.Engine;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;

namespace Boulder.Engine.Otapi;

/// <summary>API 2.0 world operations: walls, liquids, regions, time, weather, events, progression, chests.</summary>
public sealed partial class OtapiWorldAdapter
{
    private const int SyncChunk = 50;

    private static bool InWorld(int x, int y) =>
        Main.tile is not null && x >= 0 && x < Main.maxTilesX && y >= 0 && y < Main.maxTilesY;

    private bool MutateCell(int x, int y, Action<ITile> mutate, bool sync)
    {
        if (!InWorld(x, y))
        {
            return false;
        }

        _runOnMainThread(() =>
        {
            if (Main.tile[x, y] is not { } tile)
            {
                return;
            }

            mutate(tile);
            WorldGen.SquareTileFrame(x, y);
            WorldGen.SquareWallFrame(x, y);
            if (sync)
            {
                NetMessage.SendTileSquare(-1, x, y, 3);
            }
        });
        return true;
    }

    public bool SetWall(int x, int y, ushort wallType, bool sync = true) => MutateCell(x, y, t => t.wall = wallType, sync);

    public bool ClearWall(int x, int y, bool sync = true) => SetWall(x, y, 0, sync);

    public bool SetLiquid(int x, int y, byte amount, byte liquidType, bool sync = true) =>
        MutateCell(x, y, t =>
        {
            t.liquid = amount;
            t.liquidType(liquidType);
        }, sync);

    /// <summary>
    /// Fills a rectangle. A null <paramref name="tileType"/> or <paramref name="wallType"/> leaves that layer
    /// untouched. Returns the number of in-world cells covered.
    /// </summary>
    public int FillRegion(int startX, int startY, int width, int height, ushort? tileType, ushort? wallType = null, bool sync = true)
    {
        if (Main.tile is null || width <= 0 || height <= 0)
        {
            return 0;
        }

        int x0 = Math.Max(0, startX);
        int y0 = Math.Max(0, startY);
        int x1 = (int)Math.Min(Main.maxTilesX, (long)startX + width);
        int y1 = (int)Math.Min(Main.maxTilesY, (long)startY + height);
        if (x1 <= x0 || y1 <= y0)
        {
            return 0;
        }

        _runOnMainThread(() =>
        {
            for (int x = x0; x < x1; x++)
            {
                for (int y = y0; y < y1; y++)
                {
                    if (Main.tile[x, y] is not { } tile)
                    {
                        continue;
                    }

                    if (tileType is { } type)
                    {
                        tile.active(true);
                        tile.type = type;
                    }

                    if (wallType is { } wall)
                    {
                        tile.wall = wall;
                    }
                }
            }

            WorldGen.RangeFrame(x0, y0, x1 - 1, y1 - 1);
            if (sync)
            {
                SyncArea(x0, y0, x1 - x0, y1 - y0);
            }
        });
        return (x1 - x0) * (y1 - y0);
    }

    public void SyncSectionToAll(int tileX, int tileY, int width, int height) =>
        _runOnMainThread(() => SyncArea(tileX, tileY, width, height));

    private static void SyncArea(int x, int y, int width, int height)
    {
        for (int cx = x; cx < x + width; cx += SyncChunk)
        {
            for (int cy = y; cy < y + height; cy += SyncChunk)
            {
                NetMessage.SendTileSquare(-1, cx, cy, Math.Min(SyncChunk, x + width - cx), Math.Min(SyncChunk, y + height - cy), TileChangeType.None);
            }
        }
    }

    private static void SyncWorldInfo(bool sync)
    {
        if (sync)
        {
            NetMessage.SendData((int)PacketId.WorldInfo);
        }
    }

    public void SetTime(double time, bool isDayTime, bool sync = true) => _runOnMainThread(() =>
    {
        Main.dayTime = isDayTime;
        Main.time = Math.Max(0, time);
        SyncWorldInfo(sync);
    });

    public void SetSpawn(int tileX, int tileY, bool sync = true) => _runOnMainThread(() =>
    {
        if (InWorld(tileX, tileY))
        {
            Main.spawnTileX = tileX;
            Main.spawnTileY = tileY;
            SyncWorldInfo(sync);
        }
    });

    public WeatherSnapshot GetWeather() =>
        new(Main.raining, Main.rainTime, Main.maxRaining, Main.windSpeedCurrent, Main.windSpeedTarget, Sandstorm.Happening);

    public void SetRain(bool enabled, double durationTicks = 18000, bool sync = true) => _runOnMainThread(() =>
    {
        if (enabled)
        {
            Main.StartRain();
            Main.rainTime = (int)Math.Clamp(durationTicks, 1, int.MaxValue);
        }
        else
        {
            Main.StopRain();
        }

        SyncWorldInfo(sync);
    });

    public WorldEventState GetWorldEvents() => new(Main.bloodMoon, Main.eclipse, Main.pumpkinMoon, Main.snowMoon,
        Main.slimeRain, Main.invasionType, Main.invasionSize, LanternNight.LanternsUp);

    public WorldProgressionSnapshot GetProgression() => new(Main.hardMode, NPC.downedBoss1, NPC.downedBoss2,
        NPC.downedBoss3, NPC.downedQueenBee, NPC.downedSlimeKing, NPC.downedMechBossAny, NPC.downedPlantBoss,
        NPC.downedGolemBoss, NPC.downedAncientCultist, NPC.downedMoonlord);

    /// <summary>Sets the hardmode flag only; it does not run hardmode world generation.</summary>
    public void SetHardmode(bool enabled, bool sync = true) => _runOnMainThread(() =>
    {
        Main.hardMode = enabled;
        SyncWorldInfo(sync);
    });

    /// <summary>Returns true when the invasion is active. Off the main thread it only reports that the request was queued.</summary>
    public bool StartInvasion(int invasionType)
    {
        if (invasionType <= 0)
        {
            return false;
        }

        bool ran = false;
        bool started = false;
        _runOnMainThread(() =>
        {
            Main.StartInvasion(invasionType);
            started = Main.invasionType == invasionType;
            ran = true;
        });
        return !ran || started;
    }

    public void StopInvasion() => _runOnMainThread(() =>
    {
        Main.invasionType = 0;
        Main.invasionSize = 0;
        SyncWorldInfo(true);
    });

    public IReadOnlyList<ChestSnapshot> GetChests()
    {
        if (Main.chest is null)
        {
            return Array.Empty<ChestSnapshot>();
        }

        var list = new List<ChestSnapshot>();
        for (int i = 0; i < Main.chest.Length; i++)
        {
            if (GetChest(i) is { } chest)
            {
                list.Add(chest);
            }
        }

        return list;
    }

    public ChestSnapshot? GetChest(int chestIndex)
    {
        if (Main.chest is null || (uint)chestIndex >= (uint)Main.chest.Length || Main.chest[chestIndex] is not { } chest)
        {
            return null;
        }

        var items = new List<ItemSlotSnapshot>();
        for (int slot = 0; slot < chest.item.Length; slot++)
        {
            if (chest.item[slot] is { IsAir: false } item)
            {
                items.Add(OtapiSnapshots.Slot(slot, item));
            }
        }

        return new ChestSnapshot(chestIndex, chest.x, chest.y, chest.name ?? string.Empty, items);
    }

    public bool SetChestItem(int chestIndex, int slot, int itemType, int stack = 1, byte prefix = 0)
    {
        if (Main.chest is null || (uint)chestIndex >= (uint)Main.chest.Length || Main.chest[chestIndex] is not { } chest ||
            (uint)slot >= (uint)chest.item.Length || itemType < 0 || itemType >= ItemID.Count)
        {
            return false;
        }

        _runOnMainThread(() =>
        {
            Item item = chest.item[slot] ??= new Item();
            item.SetDefaults(itemType);
            if (itemType > 0)
            {
                item.stack = Math.Max(1, stack);
                item.Prefix(prefix);
            }

            NetMessage.SendData((int)PacketId.ChestItem, -1, -1, null, chestIndex, slot);
        });
        return true;
    }

    /// <summary>Approximate biome and depth label from nearby blocks. Not Terraria's per-player zone logic.</summary>
    public string GetBiomeSummaryAt(int tileX, int tileY)
    {
        if (!InWorld(tileX, tileY))
        {
            return "Unknown";
        }

        var counts = new Dictionary<string, int>();
        for (int x = Math.Max(0, tileX - 40); x < Math.Min(Main.maxTilesX, tileX + 40); x++)
        {
            for (int y = Math.Max(0, tileY - 25); y < Math.Min(Main.maxTilesY, tileY + 25); y++)
            {
                if (Main.tile[x, y] is { } tile && tile.active() && BiomeOf(tile.type) is { } biome)
                {
                    counts[biome] = counts.GetValueOrDefault(biome) + 1;
                }
            }
        }

        string depth = tileY < Main.worldSurface * 0.35 ? "Sky"
            : tileY < Main.worldSurface ? "Surface"
            : tileY < Main.rockLayer ? "Underground"
            : tileY < Main.maxTilesY - 200 ? "Cavern"
            : "Underworld";
        string name = counts.Where(c => c.Value >= 80).OrderByDescending(c => c.Value).Select(c => c.Key).FirstOrDefault() ?? "Forest";
        return $"{name} ({depth})";
    }

    private static string? BiomeOf(ushort type) => type switch
    {
        TileID.CorruptGrass or TileID.Ebonstone or TileID.Ebonsand => "Corruption",
        TileID.CrimsonGrass or TileID.Crimstone or TileID.Crimsand => "Crimson",
        TileID.HallowedGrass or TileID.Pearlstone or TileID.Pearlsand => "Hallow",
        TileID.JungleGrass => "Jungle",
        TileID.MushroomGrass => "Mushroom",
        TileID.SnowBlock or TileID.IceBlock => "Snow",
        TileID.Sand or TileID.HardenedSand or TileID.Sandstone => "Desert",
        _ => null
    };
}
