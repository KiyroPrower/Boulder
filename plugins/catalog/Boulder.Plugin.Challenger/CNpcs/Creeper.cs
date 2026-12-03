using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class Creeper : CNPC
{
    public Creeper(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void OnKilled()
    {
        int count = Main.rand.Next(2, 6);
        for (int i = 0; i < count; i++)
        {
            float vx = (float)Main.rand.NextDouble() - 0.5f;
            float vy = -0.25f * (float)Math.Cos(Math.PI * vx);
            Projectile.NewProjectile(null, Npc.position, new Vector2(vx, vy) * 17f, 811, 15, 5f, -1);
        }
    }
}
