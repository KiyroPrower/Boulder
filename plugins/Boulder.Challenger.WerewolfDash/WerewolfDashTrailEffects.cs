using System.Buffers.Binary;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Net;

namespace Boulder.Challenger.WerewolfDash;

/// <summary>
/// Emits vanilla-client-compatible shadow afterimage bursts, continuous Shadowflame streak dust,
/// launch smoke puffs, and zero-damage volumetric smoke projectiles during Werewolf dashes using Boulder API 2.0.
/// </summary>
internal static class WerewolfDashTrailEffects
{
    private const ushort DefaultParticlesModuleId = 9;
    private const int ShadowbeamStepMillipixels = 10000;
    private const float SmokeProjectileAi1Start = 115f;
    private static readonly int FrenzyCrimsonPacked = unchecked((int)new Color(220, 40, 75, 0).PackedValue);

    public static bool EmitDashTrail(
        IPluginContext? context,
        IBoulderEngineAccess? engine,
        WerewolfDashConfig config,
        WerewolfNpcState state,
        in WerewolfStepTransition transition,
        float centerX,
        float centerY,
        float velocityX,
        float velocityY)
    {
        if (!config.EnableAfterimageTrail || !transition.EmitAfterimage)
        {
            return false;
        }

        Vector2 currentCenter = new(centerX, centerY);
        Vector2 previousCenter = state.HasPreviousTrailPosition
            ? new Vector2(state.LastTrailX, state.LastTrailY)
            : new Vector2(centerX - velocityX * 1.5f, centerY - velocityY * 0.5f);

        Vector2 trailOrigin = state.HasPreviousTrailPosition ? previousCenter : currentCenter;
        if (transition.EndedDash)
        {
            state.HasPreviousTrailPosition = false;
        }
        else
        {
            state.LastTrailX = centerX;
            state.LastTrailY = centerY;
            state.HasPreviousTrailPosition = true;
        }

        bool emitted = false;

        // 1. Dark afterimage burst at the trailing echo position
        emitted |= EmitParticle(
            context,
            ParticleOrchestraType.BlackLightningSmall,
            trailOrigin,
            new Vector2(-velocityX * 0.25f, -0.3f),
            uniqueInfoPiece: 0);

        // 2. Continuous Shadowflame streak connecting previous -> current position
        float distSq = Vector2.DistanceSquared(previousCenter, currentCenter);
        if (distSq is >= 16f and <= 40000f)
        {
            emitted |= EmitParticle(
                context,
                ParticleOrchestraType.ShadowbeamHostile,
                currentCenter,
                previousCenter,
                ShadowbeamStepMillipixels);
        }

        // 3. Lunar Frenzy crimson energy afterimage glint during Full Moon / Blood Moon / Enrage
        if (transition.IsFrenzy)
        {
            emitted |= EmitParticle(
                context,
                ParticleOrchestraType.StormlightningWindup,
                trailOrigin,
                new Vector2(-velocityX * 0.2f, -0.25f),
                FrenzyCrimsonPacked);
        }

        // 4. Tabi-style smoke poof on initial dash launch + short-lived zero-damage BlowupSmoke projectile
        if (engine is not null)
        {
            if (transition.LaunchedDash)
            {
                engine.SendNetMessage(
                    (int)PacketId.PoofOfSmoke,
                    number: (int)MathF.Round(trailOrigin.X),
                    number2: trailOrigin.Y);
                emitted = true;
            }

            if (config.EnableAfterimageSmokeProjectiles)
            {
                emitted |= SpawnZeroDamageSmokeTrail(engine, trailOrigin, velocityX);
            }
        }

        return emitted;
    }

    internal static byte[] BuildParticleModulePacket(
        ParticleOrchestraType particleType,
        Vector2 position,
        Vector2 movement,
        int uniqueInfoPiece,
        byte invokingPlayer = 255)
    {
        byte[] packet = new byte[27];
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0, 2), (ushort)packet.Length);
        packet[2] = (byte)PacketId.LoadNetModule;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(3, 2), ResolveParticlesModuleId());
        packet[5] = (byte)particleType;
        BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(6, 4), position.X);
        BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(10, 4), position.Y);
        BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(14, 4), movement.X);
        BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(18, 4), movement.Y);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(22, 4), uniqueInfoPiece);
        packet[26] = invokingPlayer;
        return packet;
    }

    private static bool EmitParticle(
        IPluginContext? context,
        ParticleOrchestraType type,
        Vector2 position,
        Vector2 movement,
        int uniqueInfoPiece)
    {
        if (context?.PacketService is { } packetService)
        {
            byte[] framed = BuildParticleModulePacket(type, position, movement, uniqueInfoPiece);
            packetService.BroadcastRawPacket(framed);
            return true;
        }

        if (Main.dedServ)
        {
            ParticleOrchestrator.BroadcastParticleSpawn(type, new ParticleOrchestraSettings
            {
                PositionInWorld = position,
                MovementVector = movement,
                UniqueInfoPiece = uniqueInfoPiece
            });
            return true;
        }

        return false;
    }

    private static bool SpawnZeroDamageSmokeTrail(IBoulderEngineAccess engine, Vector2 origin, float velocityX)
    {
        int projIdx = engine.VersionAdapter.SpawnProjectile(
            source: null,
            x: origin.X,
            y: origin.Y - 6f,
            vx: -velocityX * 0.14f,
            vy: -0.35f,
            type: ProjectileID.BlowupSmoke,
            damage: 0,
            knockBack: 0f,
            owner: 255,
            ai0: 0f,
            ai1: SmokeProjectileAi1Start);

        if ((uint)projIdx >= (uint)Main.maxProjectiles)
        {
            return false;
        }

        Projectile[]? projectiles = engine.Projectiles;
        if (projectiles is not null && (uint)projIdx < (uint)projectiles.Length && projectiles[projIdx] is { } spawned)
        {
            spawned.tileCollide = false;
            spawned.netUpdate = true;
        }

        engine.SendNetMessage((int)PacketId.ProjectileNew, number: projIdx);
        return true;
    }

    private static ushort ResolveParticlesModuleId()
    {
        NetManager net = NetManager.Instance;
        return net._moduleCount > 0
            ? net.GetId<NetParticlesModule>()
            : DefaultParticlesModuleId;
    }
}
