using System.Buffers.Binary;
using Boulder.Core.Events;
using Boulder.Core.Gameplay;
using Boulder.Core.Networking;
using Boulder.Core.Profiler;
using Boulder.Engine.Otapi.Events;
using Boulder.Protocol;
using Boulder.Protocol.Packets;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Gameplay;
using Boulder.Sdk.Networking;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Boulder.Tests;

public class Api2PacketTests
{
    private readonly EventBus _bus = new(new TickProfiler(), NullLogger<EventBus>.Instance);
    private readonly GameplayRulesEngine _rules = new(NullLogger<GameplayRulesEngine>.Instance);
    private readonly FakeView _view = new();

    private PacketEventTranslator Translator => new(_bus, () => _rules, _view);

    private static byte[] Bytes(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        write(writer);
        writer.Flush();
        return ms.ToArray();
    }

    private static byte[] TileEdit(byte action, short data) => Bytes(w =>
    {
        w.Write(action);
        w.Write((short)100);
        w.Write((short)200);
        w.Write(data);
        w.Write((byte)3);
    });

    [Fact]
    public void TilePlace_PluginChange_IsPatchedIntoPayload()
    {
        _bus.Subscribe<WorldTilePlaceEvent>("p", e => e.TileType = 30);
        byte[] payload = TileEdit(action: 1, data: 1);

        Assert.True(Translator.Translate(_view.Self, (byte)PacketId.TileEdit, payload));

        Assert.True(CommonPacketParsers.TryParseTileEdit(payload, out TileEditPacket parsed));
        Assert.Equal(new TileEditPacket(1, 100, 200, 30, 3), parsed);
    }

    [Fact]
    public void MineRule_Denial_DropsPacketAndResyncsTile()
    {
        _rules.RegisterWorldInteractionRule("p", new DenyKind("mine"));

        Assert.False(Translator.Translate(_view.Self, (byte)PacketId.TileEdit, TileEdit(action: 0, data: 0)));
        Assert.Contains("tile:100,200", _view.Calls);
        Assert.True(Translator.Translate(_view.Self, (byte)PacketId.TileEdit, TileEdit(action: 1, data: 1)));
    }

    // target, variable-length PlayerDeathReason, damage, direction+1, flags, cooldown
    private static byte[] Hurt(byte target, short damage) => Bytes(w =>
    {
        w.Write(target);
        w.Write((byte)0x01);
        w.Write((short)7);
        w.Write(damage);
        w.Write((byte)2);
        w.Write((byte)0x02);
        w.Write((sbyte)-1);
    });

    [Fact]
    public void PvpHurt_CombatRule_RewritesDamageAfterVariableLengthReason()
    {
        _view.Hostile = true;
        _rules.RegisterCombatRule("p", new Halve());
        int seenByEvent = 0;
        _bus.Subscribe<PlayerHurtEvent>("p", e => seenByEvent = e.Damage);
        byte[] payload = Hurt(target: 2, damage: 80);

        Assert.True(Translator.Translate(_view.Self, (byte)PacketId.PlayerHurtV2, payload));

        Assert.Equal(40, seenByEvent);
        Assert.Equal(40, BinaryPrimitives.ReadInt16LittleEndian(payload.AsSpan(payload.Length - 5)));
        Assert.Equal(Hurt(2, 80)[..4], payload[..4]);
    }

    [Fact]
    public void HurtOnNonHostileTarget_IsLeftToVanillaWithoutEvents()
    {
        bool raised = false;
        _bus.Subscribe<PlayerHurtEvent>("p", _ => raised = true);

        Assert.True(Translator.Translate(_view.Self, (byte)PacketId.PlayerHurtV2, Hurt(target: 2, damage: 80)));
        Assert.False(raised);
    }

    [Fact]
    public void CancelledItemDrop_ReturnsStackSoNothingIsLost()
    {
        _bus.Subscribe<PlayerItemDropEvent>("p", e => e.Cancel("no drops"));
        byte[] payload = Bytes(w =>
        {
            w.Write((short)400);
            w.Write(10f);
            w.Write(20f);
            w.Write(0f);
            w.Write(0f);
            w.Write((short)5);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((short)9);
        });

        Assert.False(Translator.Translate(_view.Self, (byte)PacketId.ItemDrop, payload));
        Assert.Contains("return:9x5", _view.Calls);
    }

    [Fact]
    public void ProjectileSpawn_PatchesOptionalFieldsAtFlagDependentOffsets()
    {
        _bus.Subscribe<ProjectileSpawnEvent>("p", e =>
        {
            Assert.Equal(50, e.Damage);
            e.Damage = 5;
            e.KnockBack = 9f;
        });
        // flags: ai0 | ai1 | banner | damage | knockback, plus a second flags byte.
        byte[] payload = Bytes(w =>
        {
            w.Write(1);
            w.Write(1f);
            w.Write(2f);
            w.Write(3f);
            w.Write(4f);
            w.Write((short)14);
            w.Write((byte)(0x01 | 0x02 | 0x04 | 0x08 | 0x10 | 0x20));
            w.Write((byte)0);
            w.Write(11f);
            w.Write(12f);
            w.Write((ushort)0);
            w.Write((short)50);
            w.Write(2f);
        });

        Assert.True(Translator.Translate(_view.Self, (byte)PacketId.ProjectileNew, payload));

        Assert.Equal(5, BinaryPrimitives.ReadInt16LittleEndian(payload.AsSpan(payload.Length - 6)));
        Assert.Equal(9f, BinaryPrimitives.ReadSingleLittleEndian(payload.AsSpan(payload.Length - 4)));
    }

    [Fact]
    public void CancelledItemUse_ClearsOnlyTheUseControlBit()
    {
        _bus.Subscribe<PlayerItemUseEvent>("p", e => e.Cancel());
        var payload = new byte[14];
        payload[1] = 0x20 | 0x04;

        Assert.True(Translator.Translate(_view.Self, (byte)PacketId.PlayerUpdate, payload));
        Assert.Equal(0x04, payload[1]);
    }

    [Fact]
    public void ConnectRequest_CanBeRejected()
    {
        _bus.Subscribe<PlayerConnectingEvent>("p", e => e.Cancel("closed"));
        byte[] payload = Bytes(w => w.Write("Terraria329"));

        Assert.False(Translator.TranslateConnectRequest(0, "1.2.3.4", payload, "Terraria329", out string? reason));
        Assert.Equal("closed", reason);
    }

    [Fact]
    public void PacketService_TypedHandlerPatches_FilterRejects_AndOwnerCleanupRemovesBoth()
    {
        var service = new PacketService(new NullTransport(), NullLogger<PacketService>.Instance);
        service.RegisterHandler<PlayerHealPacket>("p", PacketId.EffectHeal,
            c => c.ReplacePacket(c.Packet with { Amount = 7 }));
        byte[] heal = [1, 100, 0];

        Assert.True(service.Process(1, PacketDirection.Inbound, 35, heal, out _, out _));
        Assert.Equal(new byte[] { 1, 7, 0 }, heal);

        service.RegisterFilter("p", (int _, PacketDirection _, PacketId id, ReadOnlySpan<byte> _, out string? why) =>
        {
            why = "blocked";
            return id != PacketId.TogglePvp;
        });
        Assert.False(service.Process(1, PacketDirection.Inbound, 30, new byte[] { 1, 1 }, out string? reason, out string? by));
        Assert.Equal(("blocked", "p"), (reason, by));

        Assert.Equal(2, service.CleanupOwner("p"));
        Assert.False(service.HasEntries);
    }

    [Fact]
    public void PacketService_RejectsWrongPacketIdAndUnknownStructs()
    {
        var service = new PacketService(new NullTransport(), NullLogger<PacketService>.Instance);

        Assert.Throws<ArgumentException>(() => service.RegisterHandler<PlayerHealPacket>("p", PacketId.TileEdit, _ => { }));
        Assert.Throws<NotSupportedException>(() => service.RegisterHandler<int>("p", PacketId.TileEdit, _ => { }));
    }

    [Theory]
    [InlineData("1.0", true)]
    [InlineData("2.0", true)]
    [InlineData("3.0", false)]
    public void ManifestApiVersion_AcceptsBothSupportedMajors(string apiVersion, bool accepted)
    {
        var manifest = new PluginManifest { Id = "p", ApiVersion = apiVersion };
        var found = new Boulder.Core.Plugins.DiscoveredPlugin(manifest, typeof(Api2PacketTests).Assembly.Location, null);

        var result = Boulder.Core.Plugins.PluginDependencyResolver.Resolve(new[] { found });

        Assert.Equal(accepted, result.OrderedPlugins.Count == 1);
    }

    private sealed class DenyKind(string kind) : IWorldInteractionRuleProvider
    {
        public void EvaluateInteraction(WorldInteractionRuleContext context) => context.IsDenied = context.RuleKind == kind;
    }

    private sealed class Halve : ICombatRuleProvider
    {
        public void EvaluateDamage(CombatDamageContext context) => context.DamageMultiplier = 0.5;
    }

    private sealed class NullTransport : IPacketTransport
    {
        public void SendRawPacket(int playerIndex, byte[] framedPacket) { }
        public void BroadcastRawPacket(byte[] framedPacket, int excludePlayerIndex) { }
        public void SendNetMessage(PacketId packetId, int remoteClient, int ignoreClient, string? text, int number,
            float number2, float number3, float number4, int number5, int number6, int number7) { }
    }

    private sealed class FakeApiPlayer(int index) : IBoulderPlayer
    {
        public int Index => index;
        public string Name => $"P{index}";
        public bool IsConsole => false;
        public bool IsConnected => true;
        public bool IsAuthenticated => false;
        public long? AccountId => null;
        public string? AccountName => null;
        public string GroupName => "guest";
        public string IpAddress => "127.0.0.1";
        public string ClientUuid => string.Empty;
        public int TileX => 0;
        public int TileY => 0;
        public int Health => 100;
        public int MaxHealth => 100;
        public int Mana => 20;
        public int MaxMana => 20;
        public bool IsDead => false;
        public bool HasPermission(string permission) => false;
        public void SendMessage(string message, Boulder.Sdk.Models.RgbaColor? color = null) { }
        public void SetAuthentication(long accountId, string accountName, string groupName) { }
        public void SetGroup(string groupName) { }
        public void Kick(string reason) { }
        public void Heal(int amount) { }
        public void Teleport(int tileX, int tileY) { }
        public void SendRawPacket(byte[] framedPacket) { }
        public void SendNpcBuff(int npcIndex, int buffId, int durationTicks) { }
        public void SendWorldInfoOverride(bool? remixWorld = null, bool? tenthAnniversaryWorld = null) { }
        public void SyncWorldInfo() { }
        public Boulder.Sdk.Models.SscCharacterSnapshot CaptureSscSnapshot() => throw new NotSupportedException();
        public void ApplySscSnapshot(Boulder.Sdk.Models.SscCharacterSnapshot snapshot) { }
    }

    private sealed class FakeView : IPacketEngineView
    {
        public List<string> Calls { get; } = new();
        public FakeApiPlayer Self { get; } = new(1);
        public bool Hostile { get; set; }

        public IBoulderPlayer? GetPlayer(int index) => new FakeApiPlayer(index);
        public (float X, float Y) PlayerPosition(int index) => (0f, 0f);
        public bool IsUsingItem(int index) => false;
        public bool IsHostile(int index) => Hostile;
        public byte Team(int index) => 0;
        public int OpenChest(int index) => -1;
        public ItemSlotState SelectedItem(int index, int selectedSlot) => new(1, 1, 0);
        public ItemSlotState InventorySlot(int index, int slot) => default;
        public IReadOnlyList<int> Buffs(int index) => Array.Empty<int>();
        public bool TryGetWorldItem(int worldItemIndex, out ItemSlotState item, out int reservedFor)
        {
            item = default;
            reservedFor = 255;
            return false;
        }

        public bool TryGetProjectile(int key, out int type)
        {
            type = 0;
            return false;
        }

        public int FindChest(int tileX, int tileY) => -1;
        public ushort TileTypeAt(int tileX, int tileY) => 0;
        public int NpcType(int npcIndex) => 0;
        public bool IsHardmode => false;
        public void ResyncTile(int clientId, int tileX, int tileY) => Calls.Add($"tile:{tileX},{tileY}");
        public void ResyncInventorySlot(int clientId, int slot) => Calls.Add("slot");
        public void ResyncPosition(int clientId) => Calls.Add("position");
        public void ResyncPvp(int clientId) => Calls.Add("pvp");
        public void ResyncTeam(int clientId) => Calls.Add("team");
        public void DestroyClientProjectile(int clientId, int key, float x, float y) => Calls.Add("destroy");
        public void ReturnDroppedItem(int clientId, int itemType, int stack, int prefix) => Calls.Add($"return:{itemType}x{stack}");
        public void Warn(string message) => Calls.Add("warn");
    }
}
