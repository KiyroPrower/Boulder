using Boulder.Sdk.Engine;
using Boulder.Sdk.Models;

namespace Boulder.Sdk;

/// <summary>Immutable snapshot of an active buff or debuff on a player.</summary>
public readonly record struct PlayerBuffSnapshot(int Slot, int BuffType, int RemainingTicks);

/// <summary>Immutable snapshot of a player's visual appearance metadata.</summary>
public readonly record struct PlayerAppearanceSnapshot(
    int SkinVariant,
    int Hair,
    byte HairDye,
    RgbaColor HairColor,
    RgbaColor SkinColor,
    RgbaColor EyeColor,
    RgbaColor ShirtColor,
    RgbaColor PantsColor);

public interface ICommandSender
{
    string Name { get; }
    bool IsConsole { get; }
    string GroupName { get; }

    bool HasPermission(string permission);
    void SendMessage(string message, RgbaColor? color = null);
    void SendSuccess(string message) => SendMessage(message, RgbaColor.Success);
    void SendInfo(string message) => SendMessage(message, RgbaColor.Info);
    void SendWarning(string message) => SendMessage(message, RgbaColor.Warning);
    void SendError(string message) => SendMessage(message, RgbaColor.Error);
}

public interface IBoulderPlayer : ICommandSender
{
    int Index { get; }
    bool IsConnected { get; }
    bool IsAuthenticated { get; }
    long? AccountId { get; }
    string? AccountName { get; }
    string IpAddress { get; }
    string ClientUuid { get; }
    int TileX { get; }
    int TileY { get; }
    int Health { get; }
    int MaxHealth { get; }
    int Mana { get; }
    int MaxMana { get; }
    bool IsDead { get; }

    void SetAuthentication(long accountId, string accountName, string groupName);
    void SetGroup(string groupName);
    void Kick(string reason);
    void Heal(int amount);
    void Teleport(int tileX, int tileY);
    void SendRawPacket(byte[] framedPacket);
    void SendNpcBuff(int npcIndex, int buffId, int durationTicks);
    void SendWorldInfoOverride(bool? remixWorld = null, bool? tenthAnniversaryWorld = null);
    void SyncWorldInfo();
    SscCharacterSnapshot CaptureSscSnapshot();
    void ApplySscSnapshot(SscCharacterSnapshot snapshot);

    // --- API 2.0 additive high-level player controls & queries ---
    float PositionX => TileX * 16f;
    float PositionY => TileY * 16f;
    float VelocityX => 0f;
    float VelocityY => 0f;
    byte Team => 0;
    bool IsPvpEnabled => false;
    int Defense => 0;
    int SelectedSlot => 0;
    int RespawnTimer => 0;

    IReadOnlyList<PlayerBuffSnapshot> GetBuffs() => Array.Empty<PlayerBuffSnapshot>();
    IReadOnlyList<ItemSlotSnapshot> GetInventory() => Array.Empty<ItemSlotSnapshot>();
    IReadOnlyList<ItemSlotSnapshot> GetEquipment() => Array.Empty<ItemSlotSnapshot>();
    PlayerAppearanceSnapshot GetAppearance() => default;

    void AddBuff(int buffType, int durationTicks) { }
    void ClearBuff(int buffType) { }
    void SetPvp(bool enabled, bool sync = true) { }
    void SetTeam(byte team, bool sync = true) { }
    void Damage(int amount, string? deathReason = null, int hitDirection = 0, bool pvp = false) { }
    void Kill(string? deathReason = null) => Damage(999999, deathReason);
    void Respawn() { }
    bool GiveItem(int itemType, int stack = 1, byte prefix = 0) => false;
    void SetVelocity(float vx, float vy) { }
}
