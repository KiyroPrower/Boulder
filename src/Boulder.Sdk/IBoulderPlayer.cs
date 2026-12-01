using Boulder.Sdk.Models;

namespace Boulder.Sdk;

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
}
