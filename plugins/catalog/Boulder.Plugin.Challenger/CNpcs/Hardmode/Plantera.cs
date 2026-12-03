using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public sealed class Plantera : HardmodeBossNpc
{
    private float _skill0 = 140f;
    private float _skill1 = 260f;

    public Plantera(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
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
        int dmg = ScaledDamage(State == 3 ? 34 : 28);

        if (_skill0 < 0f)
        {
            FireSeedFan(dir, dmg);
        }

        if (_skill1 < 0f)
        {
            FireSporeAndThornBurst(dir, dmg);
        }
    }

    private void FireSeedFan(Vector2 dir, int dmg)
    {
        int count = State == 1 ? 3 : 5;
        for (int i = 0; i < count; i++)
        {
            float angle = (i - ((count - 1) * 0.5f)) * 0.19f;
            Vector2 vel = dir.RotatedBy(angle) * 11.5f;
            int seedType = i % 2 == 0 ? ProjectileID.PoisonSeedPlantera : ProjectileID.SeedPlantera;
            Projectile.NewProjectile(null, Npc.Center, vel, seedType, dmg, 1f, -1);
        }

        _skill0 = State == 3 ? 105f : 145f;
    }

    private void FireSporeAndThornBurst(Vector2 dir, int dmg)
    {
        if (State >= 2)
        {
            int ring = State == 3 ? 10 : 8;
            FireRing(Vector2.UnitX, ring, 9f, ProjectileID.PoisonSeedPlantera, dmg);
        }

        int thorns = State == 3 ? 3 : 2;
        for (int i = 0; i < thorns; i++)
        {
            Vector2 vel = dir.RotatedByRandom(0.7) * 9.5f;
            Projectile.NewProjectile(null, Npc.Center, vel, ProjectileID.ThornBall, dmg + 4, 1f, -1);
        }

        _skill1 = State == 3 ? 210f : 270f;
    }

    public override int SetState() => UpdateThreePhaseState(
        0.55f, "The Jungle's fury awakens — Plantera releases toxic seeds!", new Color(235, 110, 175),
        0.25f, "Plantera blooms in ferocious rage!", new Color(220, 60, 145),
        "Plantera unleashes a deadly Toxic Spore Storm!", new Color(170, 255, 70));

    public override void OnHurtPlayers(PlayerHurtContext context)
    {
        if (context.Player.IsConnected)
        {
            context.Player.AddBuff(BuffID.Venom, 180);
        }

        SendTauntIfEnabled("The Jungle devours all!", new Color(160, 240, 80));
    }
}
