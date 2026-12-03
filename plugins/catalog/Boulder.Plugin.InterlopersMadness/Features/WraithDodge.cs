using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.Localization;

namespace Boulder.Plugin.InterlopersMadness;

public enum DodgeResult
{
    Hit,
    Dodged,
    Immune
}

public static class DodgeRules
{
    public static DodgeResult Decide(long now, long immuneUntil, int chancePercent, int roll)
    {
        if (now < immuneUntil)
        {
            return DodgeResult.Immune;
        }

        return roll < chancePercent ? DodgeResult.Dodged : DodgeResult.Hit;
    }
}

internal sealed class WraithDodge : IFeature
{
    private const int SmokeProjectileType = 196;

    private readonly IBoulderEngineAccess? _engine;
    private readonly long[] _immuneUntil = new long[Main.maxNPCs + 1];
    private readonly long[] _dashUntil = new long[Main.maxNPCs + 1];
    private readonly Vector2[] _dashVelocity = new Vector2[Main.maxNPCs + 1];
    private WraithDodgeConfig _config = new();
    private IEntitySource? _spawnSource;
    private long _now;

    public string Name => "WraithDodge";
    public bool Enabled => _config.Enabled;

    public WraithDodge(IBoulderEngineAccess? engine)
    {
        _engine = engine;
    }

    public void Reload(MadnessConfig config) => _config = config.WraithDodge;

    public void Clear()
    {
        Array.Clear(_immuneUntil);
        Array.Clear(_dashUntil);
        Array.Clear(_dashVelocity);
        _spawnSource = null;
    }

    public void Update(long tick)
    {
        _now = tick;
        IBoulderEngineAccess? engine = _engine;
        if (engine is null || !Enabled)
        {
            return;
        }

        NPC[] npcs = engine.Npcs;
        int limit = Math.Min(Main.maxNPCs, npcs.Length);
        for (int i = 0; i < limit; i++)
        {
            if (tick >= _dashUntil[i])
            {
                continue;
            }

            NPC npc = npcs[i];
            if (npc is null || !npc.active || npc.type != _config.NpcId || npc.life <= 0)
            {
                _dashUntil[i] = 0L;
                continue;
            }

            npc.velocity = _dashVelocity[i];
            if (tick % 2 == 0L)
            {
                npc.netUpdate = true;
                engine.SendNetMessage((int)PacketId.NpcUpdate, -1, -1, null, i);
            }
        }
    }

    public void OnNpcHurt(NpcHurtEvent evt)
    {
        IBoulderEngineAccess? engine = _engine;
        if (engine is null
            || !Enabled
            || evt.IsCancelled
            || (uint)evt.NpcIndex >= (uint)Main.maxNPCs
            || (uint)evt.NpcIndex >= (uint)engine.Npcs.Length)
        {
            return;
        }

        NPC npc = engine.Npcs[evt.NpcIndex];
        if (npc is null || !npc.active || npc.type != _config.NpcId)
        {
            return;
        }

        DodgeResult result = DodgeRules.Decide(_now, _immuneUntil[evt.NpcIndex], _config.DodgeChancePercent, Random.Shared.Next(100));
        if (result == DodgeResult.Hit)
        {
            return;
        }

        evt.Cancel();
        if (result == DodgeResult.Immune)
        {
            engine.SendNetMessage((int)PacketId.NpcUpdate, -1, -1, null, evt.NpcIndex);
            return;
        }

        TriggerDodge(engine, npc, evt);
    }

    private void TriggerDodge(IBoulderEngineAccess engine, NPC npc, NpcHurtEvent evt)
    {
        _immuneUntil[evt.NpcIndex] = _now + _config.ImmunityTicks;
        if (_config.DashSpeed > 0 && _config.DashDurationTicks > 0)
        {
            StartDash(engine, npc, evt);
        }

        engine.SendNetMessage((int)PacketId.NpcUpdate, -1, -1, null, evt.NpcIndex);
        if (_config.Effect && _config.SmokeBurstCount > 0)
        {
            SpawnSmokeBurst(engine, npc.Center, _config.SmokeBurstCount);
        }

        if (!string.IsNullOrWhiteSpace(_config.DodgeText))
        {
            engine.SendNetMessage(
                (int)PacketId.CreateCombatTextExtended,
                -1,
                -1,
                NetworkText.FromLiteral(_config.DodgeText),
                (int)Color.LightGray.PackedValue,
                npc.Center.X,
                npc.Top.Y);
        }
    }

    private void StartDash(IBoulderEngineAccess engine, NPC npc, NpcHurtEvent evt)
    {
        float deltaX = ResolveAwayDeltaX(engine, npc, evt.Attacker, evt.HitDirection);
        float dir = deltaX >= 0f ? 1f : -1f;
        Vector2 velocity = new(dir * _config.DashSpeed, Random.Shared.Next(-2, 3));

        _dashVelocity[evt.NpcIndex] = velocity;
        _dashUntil[evt.NpcIndex] = _now + _config.DashDurationTicks;
        npc.velocity = velocity;
        npc.direction = dir >= 0f ? 1 : -1;
        npc.spriteDirection = npc.direction;
        npc.netUpdate = true;
    }

    private static float ResolveAwayDeltaX(
        IBoulderEngineAccess engine,
        NPC npc,
        IBoulderPlayer? attacker,
        int hitDirection)
    {
        if (attacker is not null && (uint)attacker.Index < (uint)engine.Players.Length)
        {
            Player nativeAttacker = engine.Players[attacker.Index];
            if (nativeAttacker is not null)
            {
                return npc.Center.X - nativeAttacker.Center.X;
            }
        }

        return hitDirection == 0 ? 1f : hitDirection;
    }

    private void SpawnSmokeBurst(IBoulderEngineAccess engine, Vector2 center, int count)
    {
        IEntitySource source = _spawnSource ??= NPC.GetSpawnSourceForNaturalSpawn();
        Projectile[] projectiles = engine.Projectiles;

        for (int i = 0; i < count; i++)
        {
            float dx = Random.Shared.Next(-16, 17);
            float dy = Random.Shared.Next(-20, 21);
            int projIdx = engine.VersionAdapter.SpawnProjectile(
                source,
                center.X + dx,
                center.Y + dy,
                0f,
                0f,
                SmokeProjectileType,
                0,
                0f,
                Main.myPlayer);

            if ((uint)projIdx < (uint)projectiles.Length && projIdx < Main.maxProjectiles)
            {
                projectiles[projIdx].timeLeft = 1;
                engine.SendNetMessage((int)PacketId.ProjectileNew, -1, -1, null, projIdx);
            }
        }
    }
}
