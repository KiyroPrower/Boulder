using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Models;
using Boulder.Sdk.Services;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Chat;
using Terraria.Localization;

namespace Boulder.Engine.Otapi;

/// <summary>
/// Wraps a native Terraria 1.4.5 player slot and RemoteClient behind Boulder's clean IBoulderPlayer contract.
/// </summary>
public sealed class OtapiPlayerAdapter : IBoulderPlayer
{
    private readonly IPermissionService _permissions;
    private readonly Action<Action> _runOnMainThread;
    private readonly Func<int, string, bool>? _legacyPermissionFallback;

    public OtapiPlayerAdapter(
        int index,
        string defaultGroup,
        string ipAddress,
        string clientUuid,
        IPermissionService permissions,
        Action<Action> runOnMainThread,
        Func<int, string, bool>? legacyPermissionFallback = null)
    {
        Index = index;
        GroupName = defaultGroup;
        IpAddress = ipAddress;
        ClientUuid = clientUuid;
        _permissions = permissions;
        _runOnMainThread = runOnMainThread;
        _legacyPermissionFallback = legacyPermissionFallback;
    }

    public int Index { get; }
    public bool IsConsole => false;

    public Player? NativePlayer =>
        Main.player is not null && Index >= 0 && Index < Main.player.Length ? Main.player[Index] : null;

    public RemoteClient? NativeClient =>
        Netplay.Clients is not null && Index >= 0 && Index < Netplay.Clients.Length ? Netplay.Clients[Index] : null;

    public string Name => NativePlayer?.name ?? $"Player#{Index}";
    public bool IsConnected => NativeClient is { IsActive: true };
    public bool IsAuthenticated => AccountId.HasValue;
    public long? AccountId { get; private set; }
    public string? AccountName { get; private set; }
    public string GroupName { get; private set; }
    public string IpAddress { get; internal set; }
    public string ClientUuid { get; internal set; }

    public int TileX => NativePlayer is not null ? (int)(NativePlayer.Center.X / 16f) : 0;
    public int TileY => NativePlayer is not null ? (int)(NativePlayer.Center.Y / 16f) : 0;
    public int Health => NativePlayer?.statLife ?? 0;
    public int MaxHealth => NativePlayer?.statLifeMax2 ?? 0;
    public int Mana => NativePlayer?.statMana ?? 0;
    public int MaxMana => NativePlayer?.statManaMax2 ?? 0;
    public bool IsDead => NativePlayer?.dead ?? false;

    public bool HasPermission(string permission) =>
        _permissions.HasPermission(GroupName, permission) ||
        (_legacyPermissionFallback?.Invoke(Index, permission) ?? false);

    public void SetAuthentication(long accountId, string accountName, string groupName)
    {
        AccountId = accountId;
        AccountName = accountName;
        GroupName = groupName;
    }

    public void SetGroup(string groupName) => GroupName = groupName;

    public void SendMessage(string message, RgbaColor? color = null)
    {
        Color xna = ToXnaColor(color ?? RgbaColor.White);
        _runOnMainThread(() =>
        {
            if (IsConnected)
            {
                ChatHelper.SendChatMessageToClient(NetworkText.FromLiteral(message), xna, Index);
            }
        });
    }

    public void Kick(string reason)
    {
        _runOnMainThread(() =>
        {
            if (Index >= 0 && Index < Main.maxPlayers)
            {
                NetMessage.BootPlayer(Index, NetworkText.FromLiteral(reason));
            }
        });
    }

    public void Heal(int amount)
    {
        if (amount <= 0)
        {
            return;
        }

        _runOnMainThread(() =>
        {
            Player? p = NativePlayer;
            if (p is null || !IsConnected)
            {
                return;
            }

            p.statLife = Math.Min(p.statLifeMax2, p.statLife + amount);
            // Packet 66 updates vanilla client HP cleanly in both SSC and non-SSC
            NetMessage.SendData((int)PacketId.PlayerHealOther, -1, -1, null, Index, amount);
            NetMessage.SendData((int)PacketId.PlayerHp, -1, -1, null, Index);
        });
    }

    public void Teleport(int tileX, int tileY)
    {
        _runOnMainThread(() =>
        {
            Player? p = NativePlayer;
            if (p is null || !IsConnected)
            {
                return;
            }

            float px = tileX * 16f;
            float py = tileY * 16f;
            p.position = new Vector2(px, py);
            NetMessage.SendData((int)PacketId.Teleport, -1, -1, null, 0, Index, px, py, 1);
        });
    }

    public void SendRawPacket(byte[] framedPacket)
    {
        if (framedPacket is null || framedPacket.Length < 3)
        {
            return;
        }

        _runOnMainThread(() =>
        {
            RemoteClient? client = NativeClient;
            if (client is not { IsActive: true } || client.Socket is null)
            {
                return;
            }

            try
            {
                client.Socket.AsyncSend(framedPacket, 0, framedPacket.Length, client.ServerWriteCallBack);
            }
            catch { }
        });
    }

    public void SendNpcBuff(int npcIndex, int buffId, int durationTicks)
    {
        if (npcIndex < 0 || npcIndex >= Main.maxNPCs || buffId <= 0 || durationTicks <= 0)
        {
            return;
        }

        _runOnMainThread(() =>
        {
            if (!IsConnected)
            {
                return;
            }

            // Packet 53 (NpcAddBuff) sent exclusively to this player — zero side effect on other players
            NetMessage.SendData((int)PacketId.NpcAddBuff, Index, -1, null, npcIndex, buffId, durationTicks);
        });
    }

    public void SendWorldInfoOverride(bool? remixWorld = null, bool? tenthAnniversaryWorld = null)
    {
        _runOnMainThread(() =>
        {
            if (!IsConnected)
            {
                return;
            }

            bool origRemix = Main.remixWorld;
            bool origAnniv = Main.tenthAnniversaryWorld;
            try
            {
                if (remixWorld.HasValue) Main.remixWorld = remixWorld.Value;
                if (tenthAnniversaryWorld.HasValue) Main.tenthAnniversaryWorld = tenthAnniversaryWorld.Value;
                NetMessage.SendData((int)PacketId.WorldInfo, Index);
            }
            finally
            {
                Main.remixWorld = origRemix;
                Main.tenthAnniversaryWorld = origAnniv;
            }
        });
    }

    public void SyncWorldInfo()
    {
        _runOnMainThread(() =>
        {
            if (IsConnected)
            {
                NetMessage.SendData((int)PacketId.WorldInfo, Index);
            }
        });
    }

    public SscCharacterSnapshot CaptureSscSnapshot()
    {
        Player? p = NativePlayer;
        if (p is null)
        {
            return new SscCharacterSnapshot(
                AccountId ?? 0, Main.worldName ?? string.Empty, 0,
                100, 100, 20, 20, 0,
                Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(),
                Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(),
                Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(),
                DateTimeOffset.UtcNow);
        }

        return new SscCharacterSnapshot(
            AccountId ?? 0,
            Main.worldName ?? string.Empty,
            0,
            p.statLife,
            p.statLifeMax,
            p.statMana,
            p.statManaMax,
            p.anglerQuestsFinished,
            CaptureItems(p.inventory, 58),
            CaptureItems(p.armor, 20),
            CaptureItems(p.dye, 10),
            CaptureItems(p.miscEquips, 5),
            CaptureItems(p.miscDyes, 5),
            CaptureItems(p.bank?.item, 40),
            CaptureItems(p.bank2?.item, 40),
            CaptureItems(p.bank3?.item, 40),
            CaptureItems(p.bank4?.item, 40),
            DateTimeOffset.UtcNow);
    }

    public void ApplySscSnapshot(SscCharacterSnapshot snapshot)
    {
        _runOnMainThread(() =>
        {
            Player? p = NativePlayer;
            if (p is null || !IsConnected)
            {
                return;
            }

            p.statLife = snapshot.Health;
            p.statLifeMax = snapshot.MaxHealth;
            p.statMana = snapshot.Mana;
            p.statManaMax = snapshot.MaxMana;
            p.anglerQuestsFinished = snapshot.QuestsCompleted;

            ApplyAndSyncItems(p.inventory, snapshot.Inventory, slotOffset: 0);
            ApplyAndSyncItems(p.armor, snapshot.Armor, slotOffset: 59);
            ApplyAndSyncItems(p.dye, snapshot.Dye, slotOffset: 79);
            ApplyAndSyncItems(p.miscEquips, snapshot.MiscEquips, slotOffset: 89);
            ApplyAndSyncItems(p.miscDyes, snapshot.MiscDyes, slotOffset: 94);
            ApplyAndSyncItems(p.bank?.item, snapshot.PiggyBank, slotOffset: 99);
            ApplyAndSyncItems(p.bank2?.item, snapshot.Safe, slotOffset: 139);
            ApplyAndSyncItems(p.bank3?.item, snapshot.DefendersForge, slotOffset: 180);
            ApplyAndSyncItems(p.bank4?.item, snapshot.VoidVault, slotOffset: 220);

            NetMessage.SendData((int)PacketId.PlayerHp, Index, -1, null, Index);
            NetMessage.SendData((int)PacketId.PlayerMana, Index, -1, null, Index);
        });
    }

    private static SscItemSlot[] CaptureItems(Item[]? source, int count)
    {
        if (source is null)
        {
            return Array.Empty<SscItemSlot>();
        }

        int len = Math.Min(count, source.Length);
        var result = new SscItemSlot[len];
        for (int i = 0; i < len; i++)
        {
            Item? item = source[i];
            result[i] = item is null ? default : new SscItemSlot(item.type, item.stack, item.prefix);
        }

        return result;
    }

    private void ApplyAndSyncItems(Item[]? target, SscItemSlot[] source, int slotOffset)
    {
        if (target is null || source.Length == 0)
        {
            return;
        }

        int len = Math.Min(target.Length, source.Length);
        for (int i = 0; i < len; i++)
        {
            Item slot = target[i] ??= new Item();
            slot.SetDefaults(source[i].NetId);
            slot.stack = source[i].Stack;
            slot.Prefix(source[i].Prefix);
            NetMessage.SendData((int)PacketId.PlayerSlot, Index, -1, null, Index, slotOffset + i, slot.prefix);
        }
    }

    internal static Color ToXnaColor(RgbaColor c) => new(c.R, c.G, c.B, c.A);
}
