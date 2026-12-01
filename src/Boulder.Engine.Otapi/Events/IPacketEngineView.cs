using Boulder.Sdk;

namespace Boulder.Engine.Otapi.Events;

internal readonly record struct ItemSlotState(int Type, int Stack, int Prefix);

/// <summary>
/// The engine state <see cref="PacketEventTranslator"/> needs. Reads reflect the server state BEFORE the
/// packet being translated is applied. Resync methods push the server's authoritative state back to clients.
/// </summary>
internal interface IPacketEngineView
{
    IBoulderPlayer? GetPlayer(int index);
    (float X, float Y) PlayerPosition(int index);
    bool IsUsingItem(int index);
    bool IsHostile(int index);
    byte Team(int index);
    int OpenChest(int index);
    ItemSlotState SelectedItem(int index, int selectedSlot);
    ItemSlotState InventorySlot(int index, int slot);
    IReadOnlyList<int> Buffs(int index);
    bool TryGetWorldItem(int worldItemIndex, out ItemSlotState item, out int reservedFor);
    bool TryGetProjectile(int key, out int type);
    int FindChest(int tileX, int tileY);
    ushort TileTypeAt(int tileX, int tileY);
    int NpcType(int npcIndex);
    bool IsHardmode { get; }

    void ResyncTile(int clientId, int tileX, int tileY);
    void ResyncInventorySlot(int clientId, int slot);
    void ResyncPosition(int clientId);
    void ResyncPvp(int clientId);
    void ResyncTeam(int clientId);
    void DestroyClientProjectile(int clientId, int key, float x, float y);
    void ReturnDroppedItem(int clientId, int itemType, int stack, int prefix);
    void Warn(string message);
}
