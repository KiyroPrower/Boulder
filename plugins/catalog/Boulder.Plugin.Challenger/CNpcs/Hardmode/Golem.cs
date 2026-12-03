using Boulder.Plugin.Challenger.Handlers;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public sealed class Golem : HardmodeBossNpc
{
    private float _skill0 = 150f;
    private float _skill1 = 270f;

    public Golem(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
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
        int dmg = ScaledDamage(State == 3 ? 36 : 28);

        if (_skill0 < 0f)
        {
            int count = State == 3 ? 5 : 3;
            FireFan(dir, count, 0.2f, 11f, ProjectileID.Fireball, dmg);
            _skill0 = State == 3 ? 110f : 155f;
        }

        if (_skill1 < 0f && State >= 2)
        {
            int ring = State == 3 ? 8 : 6;
            FireRing(Vector2.UnitY, ring, 9.5f, ProjectileID.EyeBeam, dmg);
            _skill1 = State == 3 ? 200f : 265f;
        }
    }

    public override int SetState() => UpdateThreePhaseState(
        0.65f, "The Lihzahrd Temple's Solar Guardian awakens!", new Color(245, 165, 55),
        0.30f, "Golem's solar core intensifies — watch for temple beams!", new Color(255, 130, 35),
        "Golem unleashes Solar Temple Heatwave!", new Color(255, 85, 20));

    public override void OnHurtPlayers(PlayerHurtContext context) =>
        SendTauntIfEnabled("Face the Sun's wrath!", new Color(255, 155, 45));
}

public sealed class GolemHead : CNPC
{
    private float _beamCooldown = 165f;

    public GolemHead(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        if (targetData.Invalid)
        {
            return;
        }

        _beamCooldown -= 1f;
        if (_beamCooldown < 0f)
        {
            Vector2 dir = Npc.DirectionTo(targetData.Position);
            int dmg = HardmodeWorldHandler.ScaleBossDamage(30, Runtime.Config);
            for (int i = -1; i <= 1; i++)
            {
                Vector2 vel = dir.RotatedBy(i * 0.16) * 13f;
                Projectile.NewProjectile(null, Npc.Center, vel, ProjectileID.EyeBeam, dmg, 1f, -1);
            }

            _beamCooldown = Npc.life < LifeMax * 0.4f ? 120f : 165f;
        }
    }
}
