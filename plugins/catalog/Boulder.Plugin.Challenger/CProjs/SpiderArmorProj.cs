using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CProjs;

public sealed class SpiderArmorProj : CProjectile
{
    private SpiderArmorProj(ChallengerRuntime runtime, Projectile projectile, float[] ai, int label)
        : base(runtime, projectile, ai, label)
    {
    }

    public override void PreProjectileKilled()
    {
        if (Proj.type != 249 || Label != 2012)
        {
            return;
        }

        for (int i = 0; i < 15; i++)
        {
            Vector2 dir = Vector2.UnitY.RotatedBy((Math.PI * 2.0 / 15.0 * i) + (Math.PI / 15.0));
            int slot = Runtime.SpawnCustomProjectile(Proj.GetProjectileSource_FromThis(), Proj.Center, dir * 4f, 265, 40, 5f, OwnerPlayerIndex);
            Runtime.SyncProjectile(slot);
        }

        Label = 0;
    }

    public static SpiderArmorProj NewCProjectile(ChallengerRuntime runtime, Vector2 position, Vector2 velocity, int label, int owner, float[] ai)
    {
        int slot = runtime.SpawnCustomProjectile(Projectile.GetNoneSource(), position, velocity, 249, 20, 0f, owner);
        var proj = new SpiderArmorProj(runtime, Main.projectile[slot], ai, label)
        {
            Label = 2012
        };
        proj.Update();
        runtime.CProjs[slot] = proj;
        return proj;
    }
}
