using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.Handlers;

internal static class VeinMinerHandler
{
    private const byte KillTileAction = 0;
    private const int MaxVeinSize = 1000;

    private static readonly (int Dx, int Dy)[] NeighborOffsets =
    [
        (1, 0), (-1, 0), (0, 1), (0, -1),
        (1, 1), (1, -1), (-1, 1), (-1, -1)
    ];

    public static void OnTileEdit(ChallengerRuntime runtime, TileEditEvent evt)
    {
        if (evt.IsCancelled || !runtime.Config.EnableChallenge || evt.Action != KillTileAction || evt.Data != 0)
        {
            return;
        }

        ITile? tile = GetTileSafe(runtime, evt.TileX, evt.TileY);
        if (tile is null || !tile.active() || Array.IndexOf(runtime.Config.VeinMinerTileIds, tile.type) < 0)
        {
            return;
        }

        int playerIndex = evt.Player.Index;
        if ((uint)playerIndex >= (uint)runtime.CPlayers.Length)
        {
            return;
        }

        if (runtime.CPlayers[playerIndex] is not { IsActive: true, VeinMinerOpen: true })
        {
            return;
        }

        evt.Cancel();
        MineVein(runtime, evt.Player, evt.TileX, evt.TileY, tile.type);
    }

    private static void MineVein(ChallengerRuntime runtime, IBoulderPlayer player, int x, int y, int tileType)
    {
        List<Point> vein = CollectVein(runtime, x, y, tileType);
        if (vein.Count == 0 || (uint)player.Index >= (uint)Main.player.Length)
        {
            return;
        }

        Item drop = GetItemFromTile(runtime, x, y);
        Player native = Main.player[player.Index];
        if (HasInventorySpace(native, drop.type, vein.Count))
        {
            if (drop.type > 0)
            {
                player.GiveItem(drop.type, vein.Count);
            }

            KillTilesAndSync(runtime, vein, noItem: true);
            string itemName = drop.type == 0 ? "Unknown" : drop.Name;
            player.SendMessage($"[c/95CFA6:<Challenger: Mining Set>] Vein-mined [c/95CFA6: {vein.Count} {itemName}].", RgbaColor.White);
        }
        else
        {
            player.SendInfo($"[c/95CFA6:<Challenger: Mining Set>] Inventory is full; need [c/95CFA6:{vein.Count}] more space for [c/95CFA6:{drop.Name}].");
        }
    }

    private static void KillTilesAndSync(ChallengerRuntime runtime, List<Point> vein, bool noItem)
    {
        int minX = vein[0].X;
        int minY = vein[0].Y;
        int maxX = minX;
        int maxY = minY;

        foreach (Point pt in vein)
        {
            if (pt.X < minX) minX = pt.X;
            if (pt.X > maxX) maxX = pt.X;
            if (pt.Y < minY) minY = pt.Y;
            if (pt.Y > maxY) maxY = pt.Y;

            WorldGen.KillTile(pt.X, pt.Y, fail: false, effectOnly: false, noItem: noItem);
            runtime.SendNetMessage((int)PacketId.TileEdit, number: 4, number2: pt.X, number3: pt.Y, number4: 0f);
        }

        int width = maxX - minX + 1;
        int height = maxY - minY + 1;
        if (runtime.Engine is not null)
        {
            runtime.Engine.SendTileSquare(-1, minX, minY, width, height, TileChangeType.None);
        }
        else
        {
            NetMessage.SendTileSquare(-1, minX, minY, width, height, TileChangeType.None);
        }
    }

    private static List<Point> CollectVein(ChallengerRuntime runtime, int startX, int startY, int tileType)
    {
        var result = new List<Point>();
        var visited = new HashSet<Point>();
        var stack = new Stack<Point>();
        stack.Push(new Point(startX, startY));

        while (stack.Count > 0 && result.Count <= MaxVeinSize)
        {
            Point current = stack.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            ITile? tile = GetTileSafe(runtime, current.X, current.Y);
            if (tile is null || !tile.active() || tile.type != tileType)
            {
                continue;
            }

            result.Add(current);
            foreach ((int dx, int dy) in NeighborOffsets)
            {
                int nx = current.X + dx;
                int ny = current.Y + dy;
                if (IsInBounds(runtime, nx, ny))
                {
                    stack.Push(new Point(nx, ny));
                }
            }
        }

        return result;
    }

    private static Item GetItemFromTile(ChallengerRuntime runtime, int x, int y)
    {
        ITile? tile = GetTileSafe(runtime, x, y);
        var item = new Item();
        if (tile is null)
        {
            return item;
        }

        WorldGen.KillTile_GetItemDrops(x, y, tile, out int id, out int stack, out _, out _, out _);
        item.SetDefaults(id);
        item.stack = stack;
        return item;
    }

    private static bool HasInventorySpace(Player player, int itemType, int requiredStack)
    {
        if (itemType <= 0)
        {
            return true;
        }

        var sample = new Item();
        sample.SetDefaults(itemType);
        int available = 0;

        for (int i = 0; i < 50 && available < requiredStack; i++)
        {
            Item slot = player.inventory[i];
            if (slot.type == itemType)
            {
                available += slot.maxStack - slot.stack;
            }
            else if (slot.type == 0)
            {
                available += sample.maxStack;
            }
        }

        return available >= requiredStack;
    }

    private static ITile? GetTileSafe(ChallengerRuntime runtime, int x, int y)
    {
        if (runtime.Engine is not null)
        {
            return runtime.Engine.Tiles.GetTile(x, y);
        }

        return x >= 0 && x < Main.maxTilesX && y >= 0 && y < Main.maxTilesY ? Main.tile[x, y] : null;
    }

    private static bool IsInBounds(ChallengerRuntime runtime, int x, int y)
    {
        return runtime.Engine is not null
            ? runtime.Engine.Tiles.InBounds(x, y)
            : x >= 0 && x < Main.maxTilesX && y >= 0 && y < Main.maxTilesY;
    }
}
