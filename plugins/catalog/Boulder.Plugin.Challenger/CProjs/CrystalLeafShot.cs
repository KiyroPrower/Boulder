using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CProjs;

public sealed class CrystalLeafShot : CProjectile
{
    public CrystalLeafShot(ChallengerRuntime runtime, Projectile projectile)
        : base(runtime, projectile)
    {
    }

    public CrystalLeafShot(ChallengerRuntime runtime, Projectile projectile, float[] ai, int label)
        : base(runtime, projectile, ai, label)
    {
    }

    public override void MyEffect()
    {
        if (Label != 0 || Proj.type != 227)
        {
            return;
        }

        SpawnExtraShots(Runtime, OwnerPlayerIndex, Proj.velocity);
    }

    public static void SpawnExtraShots(ChallengerRuntime runtime, int owner, Vector2 velocity)
    {
        if (runtime.SpawningCrystalLeaf || (uint)owner >= (uint)Main.player.Length)
        {
            return;
        }

        Player? player = Main.player[owner];
        if (player is not { active: true })
        {
            return;
        }

        runtime.SpawningCrystalLeaf = true;
        try
        {
            Vector2 origin = player.Center + new Vector2(0f, -60f);
            SpawnAngledLeaf(runtime, origin, velocity.RotatedBy(-0.05), owner);
            SpawnAngledLeaf(runtime, origin, velocity.RotatedBy(0.05), owner);
        }
        catch (Exception ex)
        {
            runtime.Logger.LogError(ex, "[Challenger] CrystalLeafShot.SpawnExtraShots failed.");
        }
        finally
        {
            runtime.SpawningCrystalLeaf = false;
        }
    }

    private static void SpawnAngledLeaf(ChallengerRuntime runtime, Vector2 origin, Vector2 velocity, int owner)
    {
        int slot = runtime.SpawnCustomProjectile(Projectile.GetNoneSource(), origin, velocity, 227, 75, 5f, owner);
        runtime.CProjs[slot] = new CrystalLeafShot(runtime, Main.projectile[slot], Array.Empty<float>(), 1);
        runtime.SyncProjectile(slot);
    }
}
