using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CProjs;

internal sealed class SpectreArmorProj : CProjectile
{
    private SpectreArmorProj(ChallengerRuntime runtime, Projectile projectile, float[] ai, int label)
        : base(runtime, projectile, ai, label)
    {
    }

    public override void ProjectileAi()
    {
        if (Label != 1)
        {
            return;
        }

        ChallengerConfig cfg = Runtime.Config;
        Player owner = Main.player[OwnerPlayerIndex];
        Vector2 offset = (Proj.Center - owner.Center).SafeNormalize(Vector2.UnitY * 100f);
        offset = offset.RotatedBy(1.03) * 100f;
        Proj.Center = owner.Center + offset;
        Update();

        int interval = Math.Max(1, cfg.SpectreArmorAttackInterval);
        NPC? target = Runtime.NearestHostileNpc(Proj.Center, 1000000f);
        if (Main.rand.Next(40) == 0 && target is not null && Runtime.Timer % interval == 0)
        {
            float normalizedDistSq = (target.Center - Proj.Center).LengthSquared() / 1000000f;
            int damage = (int)(40f + ((1f - normalizedDistSq) * cfg.SpectreArmorAttackDamageScale));
            Vector2 dir = (target.Center - Proj.Center).SafeNormalize(Vector2.Zero);
            int slot = Runtime.SpawnCustomProjectile(
                null,
                Proj.Center,
                dir * 4f,
                cfg.SpectreArmorAttackProjId,
                damage,
                cfg.SpectreArmorAttackKnockback,
                OwnerPlayerIndex);
            Main.projectile[slot].timeLeft = 480;
            Runtime.SyncProjectile(slot);
        }
    }

    public static SpectreArmorProj NewCProjectile(ChallengerRuntime runtime, Vector2 position, Vector2 velocity, int owner, float[] ai, int label)
    {
        ChallengerConfig cfg = runtime.Config;
        int slot = runtime.SpawnCustomProjectile(
            null,
            position,
            velocity,
            cfg.SpectreArmorOrbitProjId,
            cfg.SpectreArmorOrbitDamage,
            cfg.SpectreArmorOrbitKnockback,
            owner);
        var proj = new SpectreArmorProj(runtime, Main.projectile[slot], ai, label);
        runtime.CProjs[slot] = proj;
        runtime.SyncProjectile(slot);
        return proj;
    }
}
