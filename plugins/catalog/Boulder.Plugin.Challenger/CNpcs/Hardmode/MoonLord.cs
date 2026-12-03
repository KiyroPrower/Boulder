using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public sealed class MoonLord : HardmodeBossNpc
{
    private float _skill0 = 150f;
    private float _skill1 = 270f;

    public MoonLord(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        if (Npc.dontTakeDamage)
        {
            return;
        }

        NPCAimedTarget targetData = Npc.GetTargetData(true);
        if (targetData.Invalid)
        {
            return;
        }

        SetState();
        _skill0 -= 1f;
        _skill1 -= 1f;

        Vector2 dir = Npc.DirectionTo(targetData.Position);
        int dmg = ScaledDamage(State == 3 ? 45 : 36);

        if (_skill0 < 0f)
        {
            int count = State switch { 1 => 6, 2 => 8, _ => 10 };
            FireRing(Vector2.UnitX, count, 11.5f, ProjectileID.PhantasmalBolt, dmg, Main.time * 0.03);
            _skill0 = State == 3 ? 115f : 155f;
        }

        if (_skill1 < 0f && State >= 2)
        {
            int spheres = State == 3 ? 4 : 2;
            FireFan(dir, spheres, 0.35f, 8.5f, ProjectileID.PhantasmalSphere, dmg + 6);
            _skill1 = State == 3 ? 210f : 275f;
        }
    }

    public override int SetState() => UpdateThreePhaseState(
        0.60f, "Moon Lord's Core is exposed — Phantasmal Constellations ignite!", new Color(80, 255, 220),
        0.25f, "Reality warps around Moon Lord's Core — Phantasmal Spheres converge!", new Color(55, 235, 195),
        "COSMIC DESPERATION — survive Moon Lord's final onslaught!", new Color(30, 255, 175));

    public override void OnHurtPlayers(PlayerHurtContext context) =>
        SendTauntIfEnabled("Witness cosmic annihilation!", new Color(70, 255, 220));
}
