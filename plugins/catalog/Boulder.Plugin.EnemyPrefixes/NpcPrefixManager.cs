using System.Buffers.Binary;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.EnemyPrefixes;

internal sealed class NpcPrefixManager
{
    private const long PendingHurtExpiryMs = 250;
    private const int MinPlayerHurtV2PayloadLength = 7;

    private sealed class Tracked
    {
        public required NPC Npc { get; init; }
        public required int Slot { get; init; }
        public required CompiledPrefix Prefix { get; init; }
        public bool NamePending { get; set; }
    }

    private readonly record struct PendingHurt(int SourceNpcIndex, long TimestampMs);

    private static readonly PendingHurt EmptyPendingHurt = new(-1, 0);

    private readonly IBoulderEngineAccess? _engine;
    private readonly ILogger _logger;
    private readonly Lock _sync = new();
    private readonly Lock _hurtSync = new();
    private readonly List<Tracked> _list = new();
    private readonly Tracked?[] _bySlot = new Tracked?[Main.maxNPCs + 1];
    private readonly PendingHurt[] _pendingHurts = new PendingHurt[Main.maxPlayers + 1];

    private volatile CompiledConfig _cc;
    private long _tick;

    public CompiledConfig Config => _cc;

    public NpcPrefixManager(IBoulderEngineAccess? engine, ILogger logger, CompiledConfig config)
    {
        _engine = engine;
        _logger = logger;
        _cc = config;
        Array.Fill(_pendingHurts, EmptyPendingHurt);
    }

    public void SetConfig(CompiledConfig config) => _cc = config;

    public void Clear()
    {
        lock (_sync)
        {
            _list.Clear();
            Array.Clear(_bySlot);
        }

        lock (_hurtSync)
        {
            Array.Fill(_pendingHurts, EmptyPendingHurt);
        }
    }

    public void ClearPendingHurt(int playerIndex) => SetPendingHurt(playerIndex, EmptyPendingHurt);

    public List<KeyValuePair<string, int>> Stats()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        NPC[]? npcs = _engine?.Npcs;
        if (npcs is null)
        {
            return new List<KeyValuePair<string, int>>();
        }

        Tracked[] snapshot;
        lock (_sync)
        {
            snapshot = _list.ToArray();
        }

        foreach (Tracked tracked in snapshot)
        {
            if (IsLive(tracked, npcs))
            {
                counts[tracked.Prefix.Name] = counts.GetValueOrDefault(tracked.Prefix.Name) + 1;
            }
        }

        return counts.OrderByDescending(kv => kv.Value).ToList();
    }

    public void OnNpcSpawn(NpcSpawnEvent evt)
    {
        try
        {
            if (evt.IsCancelled)
            {
                return;
            }

            IBoulderEngineAccess? engine = _engine;
            CompiledConfig cc = _cc;
            PrefixConfig cfg = cc.Config;
            if (engine is null || !cfg.Enabled || cc.Prefixes.Count == 0)
            {
                return;
            }

            NPC? npc = TryGetSpawnNpc(engine.Npcs, evt.NpcIndex);
            if (npc is null || !IsEligible(npc, cc.Excluded))
            {
                return;
            }

            Func<double> nextDouble = Main.rand is not null ? Main.rand.NextDouble : Random.Shared.NextDouble;
            double chance = PrefixRoller.Chance(cfg.BaseChance, cfg.HardmodeChanceBonus, Main.hardMode);
            if (!PrefixRoller.Passes(chance, nextDouble))
            {
                return;
            }

            BiomeFlags biomes = BiomeNear(npc, engine.Players, cfg.BiomePlayerRangeTiles);
            var spawnContext = new SpawnContext(biomes, npc.type, npc.netID, Main.hardMode);
            int picked = PrefixRoller.Pick(cc.Entries, spawnContext, nextDouble);
            if (picked >= 0)
            {
                ApplyPrefix(npc, evt.NpcIndex, cc.Prefixes[picked], cfg);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[EnemyPrefixes] Spawn handler failed.");
        }
    }

    public void OnServerTick(ServerTickEvent _)
    {
        IBoulderEngineAccess? engine = _engine;
        if (engine is null || engine.GameInstance is null || Main.gameMenu)
        {
            return;
        }

        _tick++;
        try
        {
            int syncInterval = _cc.Config.SpeedSyncIntervalTicks;
            NPC[] npcs = engine.Npcs;
            lock (_sync)
            {
                for (int i = _list.Count - 1; i >= 0; i--)
                {
                    Tracked tracked = _list[i];
                    if (!IsLive(tracked, npcs))
                    {
                        RemoveAtLocked(i, tracked);
                        continue;
                    }

                    TickTracked(engine, tracked, syncInterval);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[EnemyPrefixes] Update failed.");
        }
    }

    public void OnNpcKilled(NpcKilledEvent evt)
    {
        int slot = evt.NpcIndex;
        if ((uint)slot >= (uint)_bySlot.Length)
        {
            return;
        }

        lock (_sync)
        {
            Tracked? tracked = _bySlot[slot];
            if (tracked is null)
            {
                return;
            }

            NPC[]? npcs = _engine?.Npcs;
            if (npcs is null || (uint)slot >= (uint)npcs.Length || ReferenceEquals(tracked.Npc, npcs[slot]))
            {
                _bySlot[slot] = null;
                _list.Remove(tracked);
            }
        }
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
            && TryReadSourceNpcIndex(payload, out int targetIndex, out int sourceNpcIndex)
            && targetIndex == clientId)
        {
            SetPendingHurt(targetIndex, new PendingHurt(sourceNpcIndex, Environment.TickCount64));
        }

        return true;
    }

    public void OnPlayerHurt(PlayerHurtEvent evt)
    {
        try
        {
            int pendingNpcIndex = ConsumePendingHurt(evt.Player.Index);
            if (evt.IsCancelled)
            {
                return;
            }

            int sourceNpcIndex = evt.SourceNpcIndex >= 0 ? evt.SourceNpcIndex : pendingNpcIndex;
            Tracked? tracked = TryGetLiveTracked(sourceNpcIndex);
            if (tracked is null)
            {
                return;
            }

            ApplyOnHitEffects(evt.Player, evt.Damage, tracked.Npc, tracked.Prefix);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[EnemyPrefixes] Player damage handler failed.");
        }
    }

    private NPC? TryGetSpawnNpc(NPC[] npcs, int slot) =>
        (uint)slot < (uint)npcs.Length && (uint)slot < (uint)_bySlot.Length ? npcs[slot] : null;

    private Tracked? TryGetLiveTracked(int slot)
    {
        NPC[]? npcs = _engine?.Npcs;
        if (npcs is null || (uint)slot >= (uint)_bySlot.Length)
        {
            return null;
        }

        lock (_sync)
        {
            Tracked? tracked = _bySlot[slot];
            return tracked is not null && IsLive(tracked, npcs) ? tracked : null;
        }
    }

    private void RemoveAtLocked(int index, Tracked tracked)
    {
        if (ReferenceEquals(_bySlot[tracked.Slot], tracked))
        {
            _bySlot[tracked.Slot] = null;
        }

        _list.RemoveAt(index);
    }

    private void TickTracked(IBoulderEngineAccess engine, Tracked tracked, int speedSyncIntervalTicks)
    {
        NPC npc = tracked.Npc;
        CompiledPrefix prefix = tracked.Prefix;

        if (tracked.NamePending && !npc.spawnNeedsSyncing)
        {
            tracked.NamePending = false;
            engine.SendNetMessage((int)PacketId.UpdateNpcName, -1, -1, null, tracked.Slot);
        }

        if (MathF.Abs(prefix.Speed - 1f) > 0.001f)
        {
            ApplySpeedStep(npc, tracked.Slot, prefix.Speed, speedSyncIntervalTicks);
        }

        if (prefix.RegenFraction > 0f && (_tick + tracked.Slot) % 30 == 0L && npc.life > 0 && npc.life < npc.lifeMax)
        {
            ApplyRegenStep(npc, prefix.RegenFraction);
        }
    }

    private void ApplySpeedStep(NPC npc, int slot, float speedMultiplier, int syncIntervalTicks)
    {
        Vector2 extra = npc.velocity * (speedMultiplier - 1f);
        npc.position += npc.noTileCollide
            ? extra
            : Collision.TileCollision(npc.position, extra, npc.width, npc.height, false, false, 1, false, false, true);

        if ((_tick + slot) % syncIntervalTicks == 0L)
        {
            npc.netUpdate = true;
        }
    }

    private static void ApplyRegenStep(NPC npc, float regenFraction)
    {
        int heal = Math.Max(1, (int)(npc.lifeMax * regenFraction * 0.5f));
        npc.life = Math.Min(npc.lifeMax, npc.life + heal);
        npc.netUpdate = true;
    }

    private void ApplyPrefix(NPC npc, int slot, CompiledPrefix prefix, PrefixConfig cfg)
    {
        if (MathF.Abs(prefix.Strength - 1f) > 0.001f)
        {
            Rescale(npc, prefix.Strength);
        }

        if (MathF.Abs(prefix.Coin - 1f) > 0.001f)
        {
            npc.value *= prefix.Coin;
        }

        if (cfg.ShowNameOnClients)
        {
            npc.GivenName = PrefixNames.Format(cfg.NameFormat, prefix.Name, npc.TypeName);
        }

        var tracked = new Tracked
        {
            Npc = npc,
            Slot = slot,
            Prefix = prefix,
            NamePending = cfg.ShowNameOnClients
        };

        lock (_sync)
        {
            Tracked? previous = _bySlot[slot];
            if (previous is not null)
            {
                _list.Remove(previous);
            }

            _bySlot[slot] = tracked;
            _list.Add(tracked);
        }
    }

    private static void Rescale(NPC npc, float multiplier)
    {
        float difficulty = MathF.Min(GameDifficultyLevel.Legendary, Main.Difficulty * multiplier);
        Vector2 bottom = npc.Bottom;
        float ai0 = npc.ai[0];
        float ai1 = npc.ai[1];
        float ai2 = npc.ai[2];
        float ai3 = npc.ai[3];
        int target = npc.target;
        int timeLeft = npc.timeLeft;
        bool wet = npc.wet;

        npc.SetDefaults(npc.netID, new NPCSpawnParams
        {
            difficultyOverride = difficulty
        });

        npc.Bottom = bottom;
        npc.active = true;
        npc.timeLeft = timeLeft;
        npc.wet = wet;
        npc.target = target;
        npc.ai[0] = ai0;
        npc.ai[1] = ai1;
        npc.ai[2] = ai2;
        npc.ai[3] = ai3;
    }

    private static bool IsLive(Tracked tracked, NPC[] npcs) =>
        (uint)tracked.Slot < (uint)npcs.Length
        && ReferenceEquals(npcs[tracked.Slot], tracked.Npc)
        && tracked.Npc.active;

    private static bool IsEligible(NPC npc, HashSet<int> excluded) =>
        npc.active
        && !npc.boss
        && !npc.townNPC
        && !npc.isLikeATownNPC
        && !npc.friendly
        && npc.damage > 0
        && npc.lifeMax > 5
        && npc.realLife < 0
        && !npc.TreatedAsABossForRainbowBoulders
        && (uint)npc.type < (uint)Main.npcCatchable.Length
        && !Main.npcCatchable[npc.type]
        && (uint)npc.type < (uint)NPCID.Sets.ProjectileNPC.Length
        && !NPCID.Sets.ProjectileNPC[npc.type]
        && !excluded.Contains(npc.type)
        && !excluded.Contains(npc.netID);

    private static BiomeFlags BiomeNear(NPC npc, Player[] players, int rangeTiles)
    {
        float maxDist = rangeTiles * 16f;
        float bestDistSq = maxDist * maxDist;
        Player? nearest = null;
        int limit = Math.Min(players.Length, Main.maxPlayers);

        for (int i = 0; i < limit; i++)
        {
            Player? player = players[i];
            if (player is null || !player.active || player.dead)
            {
                continue;
            }

            float distSq = Vector2.DistanceSquared(player.Center, npc.Center);
            if (distSq <= bestDistSq)
            {
                bestDistSq = distSq;
                nearest = player;
            }
        }

        return nearest is not null ? BiomesOf(nearest) : BiomeFlags.None;
    }

    private static BiomeFlags BiomesOf(Player player)
    {
        BiomeFlags flags = BiomeFlags.None;
        if (player.ZoneJungle) flags |= BiomeFlags.Jungle;
        if (player.ZoneSnow) flags |= BiomeFlags.Snow;
        if (player.ZoneDesert) flags |= BiomeFlags.Desert;
        if (player.ZoneCorrupt) flags |= BiomeFlags.Corruption;
        if (player.ZoneCrimson) flags |= BiomeFlags.Crimson;
        if (player.ZoneHallow) flags |= BiomeFlags.Hallow;
        if (player.ZoneDungeon) flags |= BiomeFlags.Dungeon;
        if (player.ZoneUnderworldHeight) flags |= BiomeFlags.Underworld;
        if (player.ZoneRockLayerHeight) flags |= BiomeFlags.Cavern;
        if (player.ZoneGlowshroom) flags |= BiomeFlags.Glowshroom;
        if (player.ZoneBeach) flags |= BiomeFlags.Ocean;
        return flags;
    }

    private static bool TryReadSourceNpcIndex(ReadOnlySpan<byte> payload, out int targetIndex, out int sourceNpcIndex)
    {
        targetIndex = -1;
        sourceNpcIndex = -1;
        if (payload.Length < MinPlayerHurtV2PayloadLength)
        {
            return false;
        }

        targetIndex = payload[0];
        byte reasonBits = payload[1];
        if ((reasonBits & 0x02) == 0)
        {
            return true;
        }

        int offset = 2 + ((reasonBits & 0x01) != 0 ? 2 : 0);
        if (offset + 2 > payload.Length - 5)
        {
            return false;
        }

        sourceNpcIndex = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(offset, 2));
        return true;
    }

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

    private int ConsumePendingHurt(int playerIndex)
    {
        if ((uint)playerIndex >= (uint)_pendingHurts.Length)
        {
            return -1;
        }

        PendingHurt entry;
        lock (_hurtSync)
        {
            entry = _pendingHurts[playerIndex];
            _pendingHurts[playerIndex] = EmptyPendingHurt;
        }

        if (entry.SourceNpcIndex < 0 || Environment.TickCount64 - entry.TimestampMs > PendingHurtExpiryMs)
        {
            return -1;
        }

        return entry.SourceNpcIndex;
    }

    private static void ApplyOnHitEffects(IBoulderPlayer player, int damage, NPC npc, CompiledPrefix prefix)
    {
        if (prefix.BuffId > 0 && prefix.BuffTicks > 0 && player.IsConnected)
        {
            player.AddBuff(prefix.BuffId, prefix.BuffTicks);
        }

        if (prefix.Lifesteal > 0f && damage > 0 && npc.life > 0)
        {
            int heal = Math.Min((int)MathF.Round(damage * prefix.Lifesteal), npc.lifeMax - npc.life);
            if (heal > 0)
            {
                npc.life += heal;
                npc.HealEffect(heal, true);
                npc.netUpdate = true;
            }
        }
    }
}
