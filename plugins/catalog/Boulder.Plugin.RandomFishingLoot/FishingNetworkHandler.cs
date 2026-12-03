using System.Buffers.Binary;
using System.Collections.Concurrent;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.RandomFishingLoot;

internal sealed class FishingNetworkHandler
{
    private const byte FlagHasAi0 = 0b0000_0001;
    private const byte FlagHasAi1 = 0b0000_0010;
    private const byte FlagHasFlags2 = 0b0000_0100;
    private const byte FlagHasBanner = 0b0000_1000;
    private const byte FlagHasDamage = 0b0001_0000;
    private const byte FlagHasKnockBack = 0b0010_0000;
    private const byte FlagHasOriginalDamage = 0b0100_0000;
    private const byte Flag2HasAi2 = 0b0000_0001;

    private static readonly HashSet<int> FishingBobberIds =
    [
        ProjectileID.BobberWooden,
        ProjectileID.BobberReinforced,
        ProjectileID.BobberFiberglass,
        ProjectileID.BobberFisherOfSouls,
        ProjectileID.BobberGolden,
        ProjectileID.BobberMechanics,
        ProjectileID.BobbersittingDuck,
        ProjectileID.BobberFleshcatcher,
        ProjectileID.BobberHotline,
        ProjectileID.BobberBloody,
        ProjectileID.BobberScarab,
        ProjectileID.FishingBobber,
        ProjectileID.FishingBobberGlowingStar,
        ProjectileID.FishingBobberGlowingLava,
        ProjectileID.FishingBobberGlowingKrypton,
        ProjectileID.FishingBobberGlowingXenon,
        ProjectileID.FishingBobberGlowingArgon,
        ProjectileID.FishingBobberGlowingViolet,
        ProjectileID.FishingBobberGlowingRainbow
    ];

    private readonly ConcurrentDictionary<uint, PendingNetworkCatch> _networkCatches = new();

    private readonly record struct BobberPacketInfo(
        uint KeyBits,
        int Owner,
        float PosX,
        float PosY,
        float VelX,
        float VelY,
        float Ai0,
        float Ai1,
        int Ai1Offset,
        bool HasAi2,
        float Ai2);

    public void Clear() => _networkCatches.Clear();

    public void OnPacketReceived(
        PacketReceivedEvent evt,
        IPluginContext context,
        LoadedFishingState state,
        bool hasEngine)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        if (evt.PacketId == PacketId.ProjectileDestroy)
        {
            RemoveDestroyedProjectile(evt.Payload.Span);
            return;
        }

        if (evt.PacketId != PacketId.ProjectileNew
            || !state.Config.Enabled
            || !state.Config.IsProgressionItemMode())
        {
            return;
        }

        IBoulderPlayer? player = context.Server.GetPlayer(evt.ClientId);
        if (player is null || !player.IsConnected)
        {
            return;
        }

        if (!TryParseBobberPacket(evt.Payload.Span, out BobberPacketInfo packet)
            || packet.Owner != player.Index)
        {
            return;
        }

        HandleBobberPacket(new BobberDispatchContext(evt, context, player, state.Config, hasEngine), packet);
    }

    public void OnProjectileKilled(int projectileIndex, bool hasEngine)
    {
        if (!hasEngine || Main.projectile is null || (uint)projectileIndex >= (uint)Main.projectile.Length)
        {
            return;
        }

        Projectile? proj = Main.projectile[projectileIndex];
        if (proj is not null)
        {
            _networkCatches.TryRemove(proj.key.bits, out _);
        }
    }

    public void OnPlayerLeft(int playerIndex)
    {
        foreach (uint keyBits in _networkCatches.Keys)
        {
            if ((int)(keyBits & 0xFF) == playerIndex)
            {
                _networkCatches.TryRemove(keyBits, out _);
            }
        }
    }

    private readonly record struct BobberDispatchContext(
        PacketReceivedEvent Event,
        IPluginContext Context,
        IBoulderPlayer Player,
        FishingLootConfig Config,
        bool HasEngine);

    private void HandleBobberPacket(BobberDispatchContext dispatch, BobberPacketInfo packet)
    {
        if (packet.Ai0 == 3f)
        {
            _networkCatches.TryRemove(packet.KeyBits, out _);
            return;
        }

        if (packet.Ai0 == 0f)
        {
            EnsureNetworkCatch(dispatch.Config, packet.KeyBits, packet.Owner);
            return;
        }

        if (packet.Ai0 != 1f || packet.Ai1 <= 0f || packet.Ai1Offset < 0)
        {
            return;
        }

        // Preserve vanilla crates reported by the client when AllowCrates is enabled.
        if (dispatch.Config.AllowCrates && QuestFishHelper.IsCrateItem((int)packet.Ai1))
        {
            _networkCatches.TryRemove(packet.KeyBits, out _);
            return;
        }

        if (!_networkCatches.TryGetValue(packet.KeyBits, out PendingNetworkCatch? pending))
        {
            return;
        }

        RewriteAi1Payload(dispatch.Event, packet.Ai1Offset, pending.Choice.ItemId);
        if (dispatch.HasEngine)
        {
            SyncCatchToOwner(dispatch.Context, packet, pending.Choice.ItemId);
        }

        GrantBonusAndAnnounce(dispatch.Player, dispatch.Config, pending);
    }

    private void EnsureNetworkCatch(FishingLootConfig config, uint keyBits, int ownerIndex)
    {
        if (_networkCatches.ContainsKey(keyBits))
        {
            return;
        }

        PendingLootChoice? choice = RollNetworkCatchChoice(config, ownerIndex);
        if (choice is null)
        {
            return;
        }

        int stack = FishingProgressionEvaluator.RollStack(choice.MinStack, choice.MaxStack, choice.ItemMaxStack);
        _networkCatches.TryAdd(keyBits, new PendingNetworkCatch(choice, stack));
    }

    private static PendingLootChoice? RollNetworkCatchChoice(FishingLootConfig config, int ownerIndex)
    {
        if (config.AllowQuestFish && QuestFishHelper.TryGetQuestFish(ownerIndex, out int questFish))
        {
            int fishingLevel = QuestFishHelper.GetFinalFishingLevel(ownerIndex);
            if (QuestFishHelper.RollVanillaQuestFishChance(fishingLevel))
            {
                return QuestFishHelper.MakeQuestFishChoice(questFish);
            }
        }

        return FishingProgressionEvaluator.RollCurrentLootChoice(config);
    }

    private static void RewriteAi1Payload(PacketReceivedEvent evt, int ai1Offset, int itemId)
    {
        byte[] rewritten = evt.Payload.ToArray();
        BinaryPrimitives.WriteSingleLittleEndian(rewritten.AsSpan(ai1Offset, sizeof(float)), itemId);
        evt.ModifiedPayload = rewritten;
    }

    private static void SyncCatchToOwner(IPluginContext context, BobberPacketInfo packet, int itemId)
    {
        ProjectileKey projKey = (ProjectileKey)packet.KeyBits;
        if (!projKey.TryGet(out Projectile? bobber)
            || bobber is null
            || !bobber.active
            || bobber.owner != packet.Owner
            || !bobber.bobber)
        {
            return;
        }

        bobber.position = new Vector2(packet.PosX, packet.PosY);
        bobber.velocity = new Vector2(packet.VelX, packet.VelY);
        bobber.ai[0] = 1f;
        bobber.ai[1] = itemId;
        if (packet.HasAi2 && bobber.ai.Length > 2)
        {
            bobber.ai[2] = packet.Ai2;
        }

        context.PacketService?.SendNetMessage(
            PacketId.ProjectileNew,
            remoteClient: packet.Owner,
            number: bobber.whoAmI);
    }

    private static void GrantBonusAndAnnounce(
        IBoulderPlayer player,
        FishingLootConfig config,
        PendingNetworkCatch pending)
    {
        if (!pending.TryMarkBonusGranted())
        {
            return;
        }

        int bonusStack = pending.Stack - 1;
        if (bonusStack > 0)
        {
            player.GiveItem(pending.Choice.ItemId, bonusStack, 0);
        }

        if (config.AnnounceToPlayer)
        {
            player.SendInfo($"Caught: {pending.Choice.DisplayName} x{pending.Stack} [{pending.Choice.StageName}]");
        }
    }

    private void RemoveDestroyedProjectile(ReadOnlySpan<byte> payload)
    {
        SpanPacketReader reader = new(payload);
        if (reader.Remaining < sizeof(int))
        {
            return;
        }

        uint keyBits = (uint)reader.ReadInt32();
        _networkCatches.TryRemove(keyBits, out _);
    }

    // Terraria 1.4.6.1 (OTAPI 3.3.15) Packet 27 layout:
    // ProjectileKey(4) pos(8) vel(8) type(2) flags(1) [flags2(1)] [ai0(4)] [ai1(4)]
    // [banner(2)] [damage(2)] [knockBack(4)] [originalDamage(2)] [ai2(4)]
    private static bool TryParseBobberPacket(ReadOnlySpan<byte> payload, out BobberPacketInfo info)
    {
        info = default;
        SpanPacketReader reader = new(payload);
        if (reader.Remaining < 23)
        {
            return false;
        }

        uint keyBits = (uint)reader.ReadInt32();
        float posX = reader.ReadSingle();
        float posY = reader.ReadSingle();
        float velX = reader.ReadSingle();
        float velY = reader.ReadSingle();
        short projType = reader.ReadInt16();

        if (!FishingBobberIds.Contains(projType))
        {
            return false;
        }

        byte flags = reader.ReadByte();
        byte flags2 = 0;
        if ((flags & FlagHasFlags2) != 0 && !reader.TryReadByte(out flags2))
        {
            return false;
        }

        if (!TryReadOptionalSingle(ref reader, (flags & FlagHasAi0) != 0, out float ai0, out _))
        {
            return false;
        }

        if (!TryReadOptionalSingle(ref reader, (flags & FlagHasAi1) != 0, out float ai1, out int ai1Offset))
        {
            return false;
        }

        bool hasAi2 = (flags2 & Flag2HasAi2) != 0;
        float ai2 = 0f;
        if (hasAi2 && !TryReadTrailingAi2(ref reader, flags, out ai2))
        {
            hasAi2 = false;
        }

        info = new BobberPacketInfo(
            keyBits,
            (int)(keyBits & 0xFF),
            posX,
            posY,
            velX,
            velY,
            ai0,
            ai1,
            ai1Offset,
            hasAi2,
            ai2);
        return true;
    }

    private static bool TryReadOptionalSingle(
        ref SpanPacketReader reader,
        bool present,
        out float value,
        out int offset)
    {
        value = 0f;
        offset = -1;
        if (!present)
        {
            return true;
        }

        if (reader.Remaining < sizeof(float))
        {
            return false;
        }

        offset = reader.Position;
        value = reader.ReadSingle();
        return true;
    }

    private static bool TryReadTrailingAi2(ref SpanPacketReader reader, byte flags, out float ai2)
    {
        ai2 = 0f;
        int skipBytes = ((flags & FlagHasBanner) != 0 ? 2 : 0)
            + ((flags & FlagHasDamage) != 0 ? 2 : 0)
            + ((flags & FlagHasKnockBack) != 0 ? 4 : 0)
            + ((flags & FlagHasOriginalDamage) != 0 ? 2 : 0);

        if (reader.Remaining < skipBytes + sizeof(float))
        {
            return false;
        }

        if (skipBytes > 0)
        {
            reader.ReadBytes(skipBytes);
        }

        ai2 = reader.ReadSingle();
        return true;
    }
}
