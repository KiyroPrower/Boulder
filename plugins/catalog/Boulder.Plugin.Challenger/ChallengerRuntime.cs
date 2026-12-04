using System.Buffers.Binary;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;

namespace Boulder.Plugin.Challenger;

public sealed class ChallengerRuntime
{
    private const long PendingHurtExpiryMs = 250;
    private const int MinPlayerHurtV2PayloadLength = 7;

    private readonly record struct PendingHurt(int SourceNpcIndex, int SourceProjectileType, long TimestampMs);

    private static readonly PendingHurt EmptyPendingHurt = new(-1, -1, 0);

    public static readonly HashSet<int> NoLifeScaleNpcIds = [115, 116, 488];

    private readonly Lock _hurtSync = new();
    private readonly PendingHurt[] _pendingHurts = new PendingHurt[Main.maxPlayers + 1];
    private readonly int[] _projectilePlayerOwners = new int[Main.maxProjectiles + 1];

    public IPluginContext Context { get; }
    public IBoulderServer Server => Context.Server;
    public IBoulderEngineAccess? Engine { get; }
    public ILogger Logger => Context.Logger;
    public Version PluginVersion { get; }

    public ChallengerConfig Config { get; set; }
    public long Timer { get; set; }
    public int WorldEvent { get; set; }
    public int EaterOfWorldsState { get; set; }
    public bool SpawningCrystalLeaf { get; set; }

    public CProjectile?[] CProjs { get; } = new CProjectile?[1000];
    public CNPC?[] CNpcs { get; } = new CNPC?[200];
    public CPlayer?[] CPlayers { get; } = new CPlayer?[255];
    public Dictionary<int, int> Honey { get; } = new();

    public ChallengerRuntime(IPluginContext context, IBoulderEngineAccess? engine, ChallengerConfig config, Version pluginVersion)
    {
        Context = context;
        Engine = engine;
        Config = config;
        PluginVersion = pluginVersion;
        Array.Fill(_pendingHurts, EmptyPendingHurt);
        Array.Fill(_projectilePlayerOwners, 255);
    }

    public int GetProjectileOwnerPlayerIndex(int slot, int fallback = 255) =>
        (uint)slot < (uint)_projectilePlayerOwners.Length ? _projectilePlayerOwners[slot] : fallback;

    public void SaveConfig()
    {
        Context.SaveConfig(Config);
    }

    public bool OnPacketFilter(
        int clientId,
        PacketDirection direction,
        PacketId packetId,
        ReadOnlySpan<byte> payload,
        out string? rejectReason)
    {
        rejectReason = null;
        if (direction == PacketDirection.Inbound
            && packetId == PacketId.PlayerHurtV2
            && TryReadHurtSource(payload, out int targetIndex, out int sourceNpcIndex, out int sourceProjectileType)
            && targetIndex == clientId)
        {
            SetPendingHurt(targetIndex, new PendingHurt(sourceNpcIndex, sourceProjectileType, Environment.TickCount64));
        }

        return true;
    }

    public (int SourceNpcIndex, int SourceProjectileType) ConsumePendingHurt(int playerIndex)
    {
        if ((uint)playerIndex >= (uint)_pendingHurts.Length)
        {
            return (-1, -1);
        }

        PendingHurt entry;
        lock (_hurtSync)
        {
            entry = _pendingHurts[playerIndex];
            _pendingHurts[playerIndex] = EmptyPendingHurt;
        }

        if (Environment.TickCount64 - entry.TimestampMs > PendingHurtExpiryMs)
        {
            return (-1, -1);
        }

        return (entry.SourceNpcIndex, entry.SourceProjectileType);
    }

    public void ClearPendingHurt(int playerIndex) => SetPendingHurt(playerIndex, EmptyPendingHurt);

    private void SetPendingHurt(int playerIndex, PendingHurt pending)
    {
        if ((uint)playerIndex >= (uint)_pendingHurts.Length)
        {
            return;
        }

        lock (_hurtSync)
        {
            _pendingHurts[playerIndex] = pending;
        }
    }

    internal static bool TryReadHurtSource(
        ReadOnlySpan<byte> payload,
        out int targetIndex,
        out int sourceNpcIndex,
        out int sourceProjectileType)
    {
        targetIndex = -1;
        sourceNpcIndex = -1;
        sourceProjectileType = -1;
        if (payload.Length < MinPlayerHurtV2PayloadLength)
        {
            return false;
        }

        targetIndex = payload[0];
        byte reasonBits = payload[1];
        int limit = payload.Length - 5;
        int offset = 2;

        if ((reasonBits & 0x01) != 0)
        {
            offset += 2;
        }

        if ((reasonBits & 0x02) != 0)
        {
            if (offset + 2 > limit)
            {
                return false;
            }

            sourceNpcIndex = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(offset, 2));
            offset += 2;
        }

        if ((reasonBits & 0x04) != 0)
        {
            offset += 2;
        }

        if ((reasonBits & 0x08) != 0)
        {
            offset += 1;
        }

        if ((reasonBits & 0x10) != 0)
        {
            if (offset + 2 > limit)
            {
                return false;
            }

            sourceProjectileType = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(offset, 2));
        }

        return true;
    }

    public int SpawnCustomProjectile(
        IEntitySource? spawnSource,
        Vector2 position,
        Vector2 velocity,
        int type,
        int damage,
        float knockBack,
        int owner = -1,
        float ai0 = 0f,
        float ai1 = 0f,
        float ai2 = 0f)
    {
        return SpawnCustomProjectile(spawnSource, position.X, position.Y, velocity.X, velocity.Y, type, damage, knockBack, owner, ai0, ai1, ai2);
    }

    public int SpawnCustomProjectile(
        IEntitySource? spawnSource,
        float x,
        float y,
        float speedX,
        float speedY,
        int type,
        int damage,
        float knockBack,
        int owner = 255,
        float ai0 = 0f,
        float ai1 = 0f,
        float ai2 = 0f)
    {
        int logicalPlayerOwner = owner is >= 0 and < 255 ? owner : 255;
        if (owner == -1)
        {
            owner = Main.myPlayer;
        }
        else if (logicalPlayerOwner < 255 && (Main.netMode == 2 || Engine is not null))
        {
            // Terraria 1.4.6.1 clients reject Packet 27 (SyncProjectile) when key.Spawner == Main.myPlayer,
            // and servers only run Projectile.Damage() for owner == Main.myPlayer (255).
            owner = 255;
        }

        int slot = FindProjectileSlot();
        Projectile proj = Main.projectile[slot];
        proj.SetDefaults(type);
        if (logicalPlayerOwner < 255 && damage > 0 && proj.hostile && !proj.friendly)
        {
            proj.friendly = true;
            proj.hostile = false;
        }
        if ((uint)slot < (uint)_projectilePlayerOwners.Length)
        {
            _projectilePlayerOwners[slot] = logicalPlayerOwner;
        }
        proj.position.X = x - (proj.width * 0.5f);
        proj.position.Y = y - (proj.height * 0.5f);
        proj.owner = owner;
        proj.velocity.X = speedX;
        proj.velocity.Y = speedY;
        proj.damage = damage;
        proj.knockBack = knockBack;
        proj.key = new ProjectileKey(owner, slot, ++Projectile.slotGenerations[slot]);
        proj.whoAmI = slot;
        proj.gfxOffY = 0f;
        proj.stepSpeed = 1f;
        proj.wet = !proj.ignoreWater && Collision.WetCollision(proj.position, proj.width, proj.height);
        proj.honeyWet = Collision.honey;
        proj.shimmerWet = Collision.shimmer;
        Projectile.keyToIndex[owner, slot] = slot;
        proj.FindBannerToAssociateTo(spawnSource);
        ApplyProjectileTypeTweaks(proj, type, ai0, ai1, ai2);
        return slot;
    }

    private static int FindProjectileSlot()
    {
        for (int i = 899; i >= 0; i--)
        {
            if (!Main.projectile[i].active)
            {
                return i;
            }
        }

        return Projectile.FindOldestProjectile();
    }

    private static void ApplyProjectileTypeTweaks(Projectile proj, int type, float ai0, float ai1, float ai2)
    {
        if (proj.aiStyle == 1)
        {
            while (proj.velocity.X >= 16f || proj.velocity.X <= -16f || proj.velocity.Y >= 16f || proj.velocity.Y < -16f)
            {
                proj.velocity.X *= 0.97f;
                proj.velocity.Y *= 0.97f;
            }
        }

        if (type == 434)
        {
            proj.ai[0] = proj.position.X;
            proj.ai[1] = proj.position.Y;
        }

        if (type == 249)
        {
            proj.frame = Main.rand.Next(5);
        }

        proj.ai[0] = ai0;
        proj.ai[1] = ai1;
        proj.ai[2] = ai2;
    }

    public void SyncProjectile(int index)
    {
        if ((uint)index >= (uint)Main.projectile.Length)
        {
            return;
        }

        SendNetMessage((int)PacketId.ProjectileNew, number: index);
    }

    public void KillProjectile(int index)
    {
        if ((uint)index >= (uint)Main.projectile.Length)
        {
            return;
        }

        Projectile? proj = Main.projectile[index];
        if (proj is null || !proj.active)
        {
            return;
        }

        proj.timeLeft = 0;
        TriggerGoodWorldBombExplosion(proj);
        proj.active = false;
        SendNetMessage((int)PacketId.ProjectileDestroy, number: (int)proj.key, number2: proj.position.X, number3: proj.position.Y);

        if ((uint)index < (uint)CProjs.Length && CProjs[index] is { } cproj)
        {
            cproj.IsActive = false;
        }
    }

    private static void TriggerGoodWorldBombExplosion(Projectile proj)
    {
        if (!Main.getGoodWorld || proj.aiStyle != 16)
        {
            return;
        }

        proj.PrepareBombToBlow();
        Rectangle hitbox = proj.Damage_GetHitbox();
        if (proj.hostile)
        {
            proj.Damage_EVP(hitbox);
        }
        else if (proj.friendly && !proj.npcProj
            && !ProjectileID.Sets.RocketsSkipDamageForPlayers[proj.type]
            && (proj.owner == Main.myPlayer || Main.getGoodWorld))
        {
            proj.SelfHurtPlayers();
        }
    }

    public void SendNetMessage(
        int msgType,
        int remoteClient = -1,
        int ignoreClient = -1,
        NetworkText? text = null,
        int number = 0,
        float number2 = 0f,
        float number3 = 0f,
        float number4 = 0f,
        int number5 = 0,
        int number6 = 0,
        int number7 = 0)
    {
        if (Engine is not null)
        {
            Engine.SendNetMessage(msgType, remoteClient, ignoreClient, text, number, number2, number3, number4, number5, number6, number7);
        }
        else
        {
            NetMessage.SendData(msgType, remoteClient, ignoreClient, text, number, number2, number3, number4, number5, number6, number7);
        }
    }

    public void SetPlayerBuff(int playerIndex, int buffId, int durationTicks)
    {
        IBoulderPlayer? player = Server.GetPlayer(playerIndex);
        if (player is { IsConnected: true })
        {
            player.AddBuff(buffId, durationTicks);
        }
    }

    public void SyncPlayerHp(int playerIndex)
    {
        SendNetMessage((int)PacketId.PlayerHp, text: NetworkText.Empty, number: playerIndex);
    }

    public void SyncPlayerMana(int playerIndex)
    {
        SendNetMessage((int)PacketId.PlayerMana, text: NetworkText.Empty, number: playerIndex);
    }

    public void Broadcast(string message, Color color)
    {
        Server.Broadcast(message, new RgbaColor(color.R, color.G, color.B, color.A));
    }

    public void SendCombatText(IBoulderPlayer player, string text, Color color, Vector2 position)
    {
        SendNetMessage(
            (int)PacketId.CreateCombatTextExtended,
            remoteClient: player.Index,
            text: NetworkText.FromLiteral(text),
            number: (int)color.PackedValue,
            number2: position.X,
            number3: position.Y);
    }

    public void SendCombatText(string text, Color color, Vector2 position)
    {
        SendNetMessage(
            (int)PacketId.CreateCombatTextExtended,
            text: NetworkText.FromLiteral(text),
            number: (int)color.PackedValue,
            number2: position.X,
            number3: position.Y);
    }

    public void SendCombatNumber(int number, Color color, Vector2 position)
    {
        SendNetMessage(
            (int)PacketId.CreateCombatText,
            number: (int)color.PackedValue,
            number2: position.X,
            number3: position.Y,
            number4: number);
    }

    public void HealPlayer(Player? player, int amount, bool visible = true)
    {
        if (player is null || amount <= 0)
        {
            return;
        }

        player.statLife = Math.Min(player.statLifeMax2, player.statLife + amount);
        if (visible)
        {
            var rect = new Rectangle((int)player.position.X, (int)player.position.Y, player.width, player.height);
            SendCombatNumber(amount, CombatText.HealLife, new Vector2(rect.Center.X, rect.Center.Y));
        }

        SyncPlayerHp(player.whoAmI);
        SendNetMessage((int)PacketId.PlayerHealOther, number: player.whoAmI, number2: amount);
    }

    public void HealPlayerMana(Player? player, int amount, bool visible = true)
    {
        if (player is null || amount <= 0)
        {
            return;
        }

        player.statMana = Math.Min(player.statManaMax2, player.statMana + amount);
        if (visible)
        {
            var rect = new Rectangle((int)player.position.X, (int)player.position.Y, player.width, player.height);
            SendCombatNumber(amount, CombatText.HealMana, new Vector2(rect.Center.X, rect.Center.Y));
        }

        SyncPlayerMana(player.whoAmI);
    }

    public NPC? NearestHostileNpc(Vector2 pos, float distanceSquared)
    {
        NPC? result = null;
        NPC[] npcs = Engine?.Npcs ?? Main.npc;
        foreach (NPC npc in npcs)
        {
            if (npc is not { active: true } || !npc.CanBeChasedBy(null, false))
            {
                continue;
            }

            float distSq = (npc.Center - pos).LengthSquared();
            if (distSq < distanceSquared)
            {
                distanceSquared = distSq;
                result = npc;
            }
        }

        return result;
    }

    public NPC? NearestWeakestNpc(Vector2 pos, float distanceSquared)
    {
        NPC? best = null;
        bool foundBoss = false;
        float bestBossValue = 0f;
        float lowestLifeRatio = 1000f;
        float bestFullHpDistSq = distanceSquared;
        int fullHpIndex = -1;

        NPC[] npcs = Engine?.Npcs ?? Main.npc;
        foreach (NPC npc in npcs)
        {
            if (npc is not { active: true })
            {
                continue;
            }

            float distSq = (npc.Center - pos).LengthSquared();
            if (distSq >= distanceSquared)
            {
                continue;
            }

            UpdateWeakestSelection(npc, distSq, ref best, ref foundBoss, ref bestBossValue, ref lowestLifeRatio, ref bestFullHpDistSq, ref fullHpIndex);
        }

        return best is null && (uint)fullHpIndex < (uint)npcs.Length ? npcs[fullHpIndex] : best;
    }

    private static void UpdateWeakestSelection(
        NPC npc,
        float distSq,
        ref NPC? best,
        ref bool foundBoss,
        ref float bestBossValue,
        ref float lowestLifeRatio,
        ref float bestFullHpDistSq,
        ref int fullHpIndex)
    {
        if (npc.boss && npc.value >= bestBossValue)
        {
            bestBossValue = npc.value;
            best = npc;
            foundBoss = true;
            return;
        }

        if (foundBoss || !npc.CanBeChasedBy(null, false) || npc.lifeMax <= 0)
        {
            return;
        }

        float ratio = npc.life / (float)npc.lifeMax;
        if (ratio > lowestLifeRatio)
        {
            return;
        }

        if (npc.lifeMax - npc.life > 1)
        {
            lowestLifeRatio = ratio;
            best = npc;
        }
        else if (distSq < bestFullHpDistSq)
        {
            bestFullHpDistSq = distSq;
            fullHpIndex = npc.whoAmI;
        }
    }

    public NPC[] NearAllHostileNpcs(Vector2 pos, float distanceSquared)
    {
        var list = new List<NPC>();
        NPC[] npcs = Engine?.Npcs ?? Main.npc;
        foreach (NPC npc in npcs)
        {
            if (npc is { active: true } && npc.CanBeChasedBy(null, false) && (npc.Center - pos).LengthSquared() < distanceSquared)
            {
                list.Add(npc);
            }
        }

        return list.ToArray();
    }

    public Player? NearWeakestPlayer(Vector2 pos, float distanceSquared, Player? excludePlayer = null)
    {
        Player? result = null;
        int largestMissing = 0;
        Player[] players = Engine?.Players ?? Main.player;
        int limit = Math.Min(players.Length, Main.maxPlayers);

        for (int i = 0; i < limit; i++)
        {
            Player? player = players[i];
            if (player is not { active: true, dead: false })
            {
                continue;
            }

            if (excludePlayer is not null && excludePlayer.whoAmI == player.whoAmI)
            {
                continue;
            }

            int missing = player.statLifeMax - player.statLife;
            if ((player.Center - pos).LengthSquared() < distanceSquared && missing > largestMissing)
            {
                result = player;
                largestMissing = missing;
            }
        }

        return result;
    }

    public void KillAllCustomProjectiles()
    {
        for (int i = 0; i < CProjs.Length; i++)
        {
            CProjectile? cproj = CProjs[i];
            if (cproj is not null)
            {
                cproj.Kill();
                cproj.IsActive = false;
                CProjs[i] = null;
            }
        }

        Honey.Clear();
    }

    public void DeactivateAllBosses()
    {
        for (int i = 0; i < CNpcs.Length; i++)
        {
            if (CNpcs[i] is { } cnpc)
            {
                cnpc.IsActive = false;
                CNpcs[i] = null;
            }
        }

        EaterOfWorldsState = 0;
    }

    public void RestoreAndDeactivatePlayer(int playerIndex)
    {
        if ((uint)playerIndex >= (uint)CPlayers.Length)
        {
            return;
        }

        CPlayer? cp = CPlayers[playerIndex];
        if (cp is null)
        {
            return;
        }

        Player[] players = Engine?.Players ?? Main.player;
        if ((uint)playerIndex < (uint)players.Length && players[playerIndex] is { } native)
        {
            if (cp.ExtraLife > 0)
            {
                native.statLifeMax -= cp.ExtraLife;
                cp.ExtraLife = 0;
                SyncPlayerHp(playerIndex);
            }

            if (cp.ExtraMana > 0)
            {
                native.statManaMax -= cp.ExtraMana;
                cp.ExtraMana = 0;
                SyncPlayerMana(playerIndex);
            }
        }

        for (int i = 0; i < CProjs.Length; i++)
        {
            if (CProjs[i] is { IsActive: true } cproj && cproj.Proj is not null && cproj.Proj.owner == playerIndex)
            {
                cproj.Kill();
            }
        }

        cp.IsActive = false;
    }

    public void RestoreAllPlayers()
    {
        for (int i = 0; i < CPlayers.Length; i++)
        {
            RestoreAndDeactivatePlayer(i);
            CPlayers[i] = null;
        }
    }

    public void InitializeOnlinePlayers()
    {
        foreach (IBoulderPlayer player in Server.OnlinePlayers)
        {
            if (player.IsConnected && (uint)player.Index < (uint)CPlayers.Length)
            {
                CPlayers[player.Index] = new CPlayer(player, tips: true);
            }
        }
    }
}
