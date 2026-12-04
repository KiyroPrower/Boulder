using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CProjs;

public sealed class FossiArmorProj : CProjectile
{
    private FossiArmorProj(ChallengerRuntime runtime, Projectile projectile, float[] ai, int label)
        : base(runtime, projectile, ai, label)
    {
    }

    public override void ProjectileAi()
    {
        ChallengerConfig cfg = Runtime.Config;
        Player owner = Main.player[OwnerPlayerIndex];
        Proj.Center = owner.Center + new Vector2(0f, -48f);
        Update();

        if (cfg.FossilArmorTime > 0f && Main.time % cfg.FossilArmorTime == 0.0)
        {
            NPC? target = Runtime.NearestHostileNpc(Proj.Center, cfg.FossilArmorDetectionRange * 100f);
            if (target is not null)
            {
                Vector2 velocity = Proj.Center.DirectionTo(target.Center) * cfg.FossilArmorProjSpeed;
                int slot = Runtime.SpawnCustomProjectile(
                    Projectile.GetNoneSource(),
                    Proj.Center,
                    velocity,
                    cfg.FossilArmorProjId,
                    cfg.FossilArmorDamage,
                    cfg.FossilArmorKnockback,
                    OwnerPlayerIndex);
                Runtime.SyncProjectile(slot);
            }
        }
    }

    public static FossiArmorProj NewCProjectile(ChallengerRuntime runtime, Vector2 position, Vector2 velocity, int owner, float[] ai, int label)
    {
        int slot = runtime.SpawnCustomProjectile(Projectile.GetNoneSource(), position, velocity, 597, 0, 0f, owner);
        var proj = new FossiArmorProj(runtime, Main.projectile[slot], ai, label);
        proj.Proj.tileCollide = false;
        runtime.CProjs[slot] = proj;
        runtime.SyncProjectile(slot);
        return proj;
    }
}
