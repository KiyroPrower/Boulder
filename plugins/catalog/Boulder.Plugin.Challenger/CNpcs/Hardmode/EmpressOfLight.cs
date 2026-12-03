using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public sealed class EmpressOfLight : HardmodeBossNpc
{
    private float _skill0 = 145f;
    private float _skill1 = 250f;

    public EmpressOfLight(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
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
        int baseDmg = Main.dayTime ? 120 : (State == 3 ? 40 : 32);
        int dmg = ScaledDamage(baseDmg);

        if (_skill0 < 0f)
        {
            int count = State switch { 1 => 4, 2 => 6, _ => 8 };
            FireRing(Vector2.UnitX, count, 10.5f, ProjectileID.HallowBossRainbowStreak, dmg, Main.time * 0.04);
            _skill0 = State == 3 ? 110f : 145f;
        }

        if (_skill1 < 0f && State >= 2)
        {
            int fan = State == 3 ? 5 : 3;
            FireFan(dir, fan, 0.16f, 14f, ProjectileID.HallowBossLastingRainbow, dmg);
            _skill1 = State == 3 ? 185f : 245f;
        }
    }

    public override int SetState() => UpdateThreePhaseState(
        0.65f, "The Empress of Light weaves a dazzling prismatic halo!", new Color(255, 165, 245),
        0.30f, "Radiant starlight lances pierce the sky!", new Color(255, 120, 235),
        "Empress of Light initiates Prismatic Finale!", new Color(255, 235, 130));

    public override void OnHurtPlayers(PlayerHurtContext context) =>
        SendTauntIfEnabled("Blinded by perfection!", new Color(255, 190, 250));
}
