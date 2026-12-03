using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public sealed class TheDestroyer : HardmodeBossNpc
{
    private float _skill0 = 170f;
    private float _skill1 = 300f;

    public TheDestroyer(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        if (targetData.Invalid)
        {
            return;
        }

        SetState();
        _skill0 -= 1f;
        _skill1 -= 1f;

        Vector2 dir = Npc.DirectionTo(targetData.Position);
        int dmg = ScaledDamage(State == 3 ? 32 : 25);

        if (_skill0 < 0f)
        {
            int count = State switch { 1 => 3, 2 => 5, _ => 7 };
            FireFan(dir, count, 0.17f, 13f, ProjectileID.DeathLaser, dmg);
            _skill0 = State == 3 ? 120f : 165f;
        }

        if (_skill1 < 0f)
        {
            FireLaserRingAndProbes(dmg);
        }
    }

    private void FireLaserRingAndProbes(int dmg)
    {
        if (State >= 2)
        {
            int ring = State == 3 ? 10 : 6;
            FireRing(Vector2.UnitX, ring, 10.5f, ProjectileID.EyeLaser, dmg);
        }

        if (NPC.CountNPCS(NPCID.Probe) < 10)
        {
            int toSpawn = State == 3 ? 2 : 1;
            for (int i = 0; i < toSpawn; i++)
            {
                NPC.NewNPC(null, (int)Npc.Center.X + Main.rand.Next(-40, 41), (int)Npc.Center.Y, NPCID.Probe);
            }
        }

        _skill1 = State == 3 ? 230f : 310f;
    }

    public override int SetState() => UpdateThreePhaseState(
        0.65f, "The Destroyer's seismic core hums with overcharged energy!", new Color(220, 70, 70),
        0.30f, "The Destroyer deploys its Laser Curtain protocol!", new Color(240, 50, 50),
        "The Destroyer reaches critical meltdown — maximum laser barrage!", new Color(255, 30, 30));

    public override void OnHurtPlayers(PlayerHurtContext context) =>
        SendTauntIfEnabled("CRUSHED!", new Color(255, 60, 60));
}
