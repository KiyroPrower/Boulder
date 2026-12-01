using Boulder.Protocol;
using Boulder.Sdk;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Engine.Otapi.Events;

/// <summary>Live-engine implementation of <see cref="IPacketEngineView"/>. Main thread only.</summary>
internal sealed class OtapiPacketView : IPacketEngineView
{
    private readonly Func<int, IBoulderPlayer?> _getPlayer;
    private readonly ILogger _logger;

    public OtapiPacketView(Func<int, IBoulderPlayer?> getPlayer, ILogger logger)
    {
        _getPlayer = getPlayer;
        _logger = logger;
    }

    private static Player? Native(int index) => (uint)index < (uint)Main.player.Length ? Main.player[index] : null;

    private static ItemSlotState State(Item? item) => item is null ? default : new ItemSlotState(item.type, item.stack, item.prefix);

    public IBoulderPlayer? GetPlayer(int index) => _getPlayer(index);

    public (float X, float Y) PlayerPosition(int index) =>
        Native(index) is { } p ? (p.position.X, p.position.Y) : (0f, 0f);

    public bool IsUsingItem(int index) => Native(index)?.controlUseItem ?? false;
    public bool IsHostile(int index) => Native(index)?.hostile ?? false;
    public byte Team(int index) => (byte)(Native(index)?.team ?? 0);
    public int OpenChest(int index) => Native(index)?.chest ?? -1;

    public ItemSlotState SelectedItem(int index, int selectedSlot) =>
        Native(index) is { } p && (uint)selectedSlot < (uint)p.inventory.Length ? State(p.inventory[selectedSlot]) : default;

    public ItemSlotState InventorySlot(int index, int slot)
    {
        if (Native(index) is not { } p || slot < 0)
        {
            return default;
        }

        var reference = new PlayerItemSlotID.SlotReference(p, slot);
        if (slot == PlayerItemSlotID.TrashItem)
        {
            return State(p.trashItem);
        }

        return reference.TryGetArraySlot(out Item[] array, out int i) && array is not null && (uint)i < (uint)array.Length
            ? State(array[i])
            : default;
    }

    public IReadOnlyList<int> Buffs(int index) => Native(index)?.buffType.Where(b => b > 0).ToArray() ?? Array.Empty<int>();

    public bool TryGetWorldItem(int worldItemIndex, out ItemSlotState item, out int reservedFor)
    {
        if ((uint)worldItemIndex < (uint)Main.item.Length && Main.item[worldItemIndex] is { IsAir: false } world)
        {
            item = new ItemSlotState(world.type, world.stack, world.prefix);
            reservedFor = world.playerIndexTheItemIsReservedFor;
            return true;
        }

        item = default;
        reservedFor = 255;
        return false;
    }

    public bool TryGetProjectile(int key, out int type)
    {
        if (((ProjectileKey)key).TryGet(out Projectile projectile) && projectile.active)
        {
            type = projectile.type;
            return true;
        }

        type = 0;
        return false;
    }

    public int FindChest(int tileX, int tileY) => Chest.FindChest(tileX, tileY);

    public ushort TileTypeAt(int tileX, int tileY) =>
        WorldGen.InWorld(tileX, tileY) && Main.tile[tileX, tileY] is { } tile && tile.active() ? tile.type : (ushort)0;

    public int NpcType(int npcIndex) => (uint)npcIndex < (uint)Main.npc.Length ? Main.npc[npcIndex]?.type ?? 0 : 0;

    public bool IsHardmode => Main.hardMode;

    public void ResyncTile(int clientId, int tileX, int tileY)
    {
        if (WorldGen.InWorld(tileX, tileY, 5))
        {
            NetMessage.SendTileSquare(clientId, tileX, tileY, 5);
        }
    }

    public void ResyncInventorySlot(int clientId, int slot) =>
        NetMessage.SendData((int)PacketId.PlayerSlot, clientId, -1, null, clientId, slot, InventorySlot(clientId, slot).Prefix);

    public void ResyncPosition(int clientId)
    {
        if (Native(clientId) is { } p)
        {
            NetMessage.SendData((int)PacketId.Teleport, -1, -1, null, 0, clientId, p.position.X, p.position.Y, 1);
        }
    }

    public void ResyncPvp(int clientId) => NetMessage.SendData((int)PacketId.TogglePvp, -1, -1, null, clientId);

    public void ResyncTeam(int clientId) => NetMessage.SendData((int)PacketId.PlayerTeam, -1, -1, null, clientId);

    public void DestroyClientProjectile(int clientId, int key, float x, float y) =>
        NetMessage.SendData((int)PacketId.ProjectileDestroy, clientId, -1, null, key, x, y);

    public void ReturnDroppedItem(int clientId, int itemType, int stack, int prefix)
    {
        if (Native(clientId) is { } p && itemType > 0 && stack > 0)
        {
            Vector2 center = p.Center;
            Item.NewItem(new EntitySource_WorldEvent(), center, itemType, stack, prefix);
        }
    }

    public void Warn(string message) => _logger.LogWarning("{Message}", message);
}
