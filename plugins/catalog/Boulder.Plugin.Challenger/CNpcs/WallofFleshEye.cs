using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class WallofFleshEye : CNPC
{
    public const float CooldownOfSkill0 = 140f;
    private float _skill0 = CooldownOfSkill0;

    public WallofFleshEye(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        _skill0 -= 1f;
        if (_skill0 >= 0f)
        {
            return;
        }

        NPCAimedTarget targetData = Npc.GetTargetData(true);
        Vector2 dir = Npc.DirectionTo(targetData.Position);
        SetState();

        switch (State)
        {
            case 0:
                Projectile.NewProjectile(null, Npc.Center, dir * 8f, 83, 12, 5f, -1);
                _skill0 += CooldownOfSkill0 + Main.rand.Next(100);
                break;
            case 1:
                FireEyeFan(dir, 12, 5f, 9f, (0.1, 8f));
                _skill0 += CooldownOfSkill0 + Main.rand.Next(80);
                break;
            case 2:
                FireEyeFan(dir, 14, 20f, 9f, (0.1, 10f), (0.2, 8f));
                _skill0 += CooldownOfSkill0 + Main.rand.Next(30);
                break;
            case 3:
            case 4:
                FireEyeFan(dir, 15, 20f, 15f, (0.1, 15f), (0.15, 14f), (0.2, 13f), (0.25, 12f));
                _skill0 += CooldownOfSkill0;
                break;
        }
    }

    private void FireEyeFan(Vector2 dir, int damage, float centerKnockback, float centerSpeed, params (double Angle, float Speed)[] pairs)
    {
        Projectile.NewProjectile(null, Npc.Center, dir * centerSpeed, 83, damage, centerKnockback, -1);
        foreach ((double angle, float speed) in pairs)
        {
            Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(angle) * speed, 83, damage, 5f, -1);
            Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(-angle) * speed, 83, damage, 5f, -1);
        }
    }

    public override int SetState()
    {
        if (Npc.life >= LifeMax * 0.7f)
        {
            if (State == 0) State = 1;
            return State;
        }

        if (Npc.life >= LifeMax * 0.4f)
        {
            if (State == 1) State = 2;
            return State;
        }

        if (Npc.life >= LifeMax * 0.2f)
        {
            if (State == 2) State = 3;
            return State;
        }

        if (State == 3) State = 4;
        return State;
    }

    public override void OnHurtPlayers(PlayerHurtContext context)
    {
        if (Runtime.Config.EnableConsumptionMode)
        {
            Runtime.SendCombatText("So you want a closer look at my big eyes?", new Color(0, 146, 255), Npc.Center + new Vector2(0f, -30f));
        }
    }
}
