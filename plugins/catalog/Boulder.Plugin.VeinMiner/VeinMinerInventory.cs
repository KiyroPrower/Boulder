using Boulder.Engine.Api;
using Boulder.Sdk;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.VeinMiner;

internal static class VeinMinerInventory
{
    private const int MainInventorySlots = 50;

    internal static (int ItemType, int Stack, string Name) GetItemDropFromTile(
        IBoulderEngineAccess engine,
        int x,
        int y)
    {
        ITile? tile = engine.Tiles.GetTile(x, y);
        if (tile is null)
        {
            return (0, 0, "Unknown");
        }

        WorldGen.KillTile_GetItemDrops(
            x,
            y,
            tile,
            out int dropItem,
            out int dropStack,
            out _,
            out _,
            out _,
            includeLargeObjectDrops: false);

        if (dropItem <= 0 || dropItem >= ItemID.Count)
        {
            return (0, 0, "Unknown");
        }

        Item probe = new();
        probe.SetDefaults(dropItem);
        string name = string.IsNullOrWhiteSpace(probe.Name) ? Lang.GetItemNameValue(dropItem) : probe.Name;
        return (dropItem, Math.Max(1, dropStack), string.IsNullOrWhiteSpace(name) ? "Unknown" : name);
    }

    internal static int GetBlankSlotCount(Player player)
    {
        int count = 0;
        int limit = Math.Min(MainInventorySlots, player.inventory.Length);
        for (int i = 0; i < limit; i++)
        {
            Item? slot = player.inventory[i];
            if (slot is null || slot.type == ItemID.None)
            {
                count++;
            }
        }

        return count;
    }

    internal static bool HasSpaceFor(Player player, int itemType, int requiredStack)
    {
        if (itemType <= 0 || itemType >= ItemID.Count || requiredStack <= 0)
        {
            return true;
        }

        Item probe = new();
        probe.SetDefaults(itemType);
        int maxStack = Math.Max(1, probe.maxStack);

        long available = 0;
        int limit = Math.Min(MainInventorySlots, player.inventory.Length);
        for (int i = 0; i < limit; i++)
        {
            Item? slot = player.inventory[i];
            if (slot is null || slot.type == ItemID.None)
            {
                available += maxStack;
            }
            else if (slot.type == itemType && slot.stack < slot.maxStack)
            {
                available += slot.maxStack - slot.stack;
            }

            if (available >= requiredStack)
            {
                return true;
            }
        }

        return false;
    }

    internal static void GiveItemStacked(IBoulderPlayer player, int itemType, int totalStack)
    {
        if (itemType <= 0 || itemType >= ItemID.Count || totalStack <= 0)
        {
            return;
        }

        Item probe = new();
        probe.SetDefaults(itemType);
        int maxStack = Math.Max(1, probe.maxStack);

        int remaining = totalStack;
        while (remaining > 0)
        {
            int chunk = Math.Min(remaining, maxStack);
            player.GiveItem(itemType, chunk);
            remaining -= chunk;
        }
    }
}
