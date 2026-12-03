using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public sealed class SkeletronPrime : HardmodeBossNpc
{
    private float _skill0 = 150f;
    private float _skill1 = 240f;

    public SkeletronPrime(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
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
        int dmg = ScaledDamage(State == 3 ? 34 : 26);

        if (Npc.ai[1] == 1f && _skill1 < 0f)
        {
            FireSpinBarrage(dmg);
        }

        if (_skill0 < 0f)
        {
            FireAimedBarrage(dir, dmg);
        }
    }

    private void FireSpinBarrage(int dmg)
    {
        int count = State == 3 ? 8 : 6;
        for (int i = 0; i < count; i++)
        {
            Vector2 vel = Vector2.UnitY.RotatedBy(Math.PI * 2.0 / count * i) * 8.5f;
            int projType = i % 2 == 0 ? ProjectileID.Skull : ProjectileID.BombSkeletronPrime;
            Projectile.NewProjectile(null, Npc.Center, vel, projType, dmg, 1f, -1);
        }

        _skill1 = State == 3 ? 170f : 230f;
    }

    private void FireAimedBarrage(Vector2 dir, int dmg)
    {
        int fan = State switch { 1 => 3, 2 => 4, _ => 6 };
        for (int i = 0; i < fan; i++)
        {
            float angle = (i - ((fan - 1) * 0.5f)) * 0.2f;
            Vector2 vel = dir.RotatedBy(angle) * 12f;
            int projType = State >= 2 && i % 2 == 1 ? ProjectileID.DeathLaser : ProjectileID.Skull;
            Projectile.NewProjectile(null, Npc.Center, vel, projType, dmg, 1f, -1);
        }

        _skill0 = State == 3 ? 115f : 155f;
    }

    public override int SetState() => UpdateThreePhaseState(
        0.65f, "Skeletron Prime's weapon systems initialize!", new Color(210, 210, 225),
        0.30f, "Skeletron Prime engages Combat Overdrive!", new Color(235, 190, 120),
        "Skeletron Prime enters Terminal Desperation Protocol!", new Color(255, 80, 80));

    public override void OnHurtPlayers(PlayerHurtContext context) =>
        SendTauntIfEnabled("Obliteration imminent!", new Color(220, 220, 235));
}
