using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class Skeletron_Surrand : CNPC
{
    private int _skill0 = 240;

    public Skeletron_Surrand(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        _skill0--;
        if (_skill0 < 0)
        {
            int slot = NPC.NewNPC(Npc.GetSpawnSourceForNPCFromNPCAI(), (int)Npc.Center.X, (int)Npc.Center.Y, 33);
            if ((uint)slot < (uint)Main.npc.Length)
            {
                Main.npc[slot].lifeMax = 100;
                Main.npc[slot].life = 101;
            }

            _skill0 = 180 + Main.rand.Next(-60, 61);
        }
    }

    public override void OnKilled()
    {
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        Projectile.NewProjectile(null, Npc.Center, Npc.Center.DirectionTo(targetData.Center) * 5f, 270, 6, 30f, -1);
    }
}
