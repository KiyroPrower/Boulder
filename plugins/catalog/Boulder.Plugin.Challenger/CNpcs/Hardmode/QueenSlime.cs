using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public sealed class QueenSlime : HardmodeBossNpc
{
    private float _skill0 = 180f;
    private float _skill1 = 280f;

    public QueenSlime(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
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
        int dmg = ScaledDamage(State >= 3 ? 28 : 22);

        if (_skill0 < 0f)
        {
            int count = State switch { 1 => 3, 2 => 5, _ => 7 };
            FireFan(dir, count, 0.22f, State >= 2 ? 11f : 9f, ProjectileID.QueenSlimeMinionPinkBall, dmg);
            _skill0 = State switch { 1 => 185f, 2 => 150f, _ => 115f };
        }

        if (_skill1 < 0f && State >= 2)
        {
            int ringCount = State == 3 ? 8 : 6;
            FireRing(Vector2.UnitY, ringCount, 7.5f, ProjectileID.QueenSlimeGelAttack, dmg);
            _skill1 = State == 3 ? 210f : 280f;
        }
    }

    public override int SetState() => UpdateThreePhaseState(
        0.65f, "Queen Slime's royal crystal gel shimmers with lethal energy!", new Color(235, 110, 235),
        0.30f, "Queen Slime spreads her crystalline wings — brace for gel novas!", new Color(245, 95, 225),
        "Queen Slime enters Royal Frenzy!", new Color(255, 65, 210),
        strictSequence: true);

    public override void OnHurtPlayers(PlayerHurtContext context) =>
        SendTauntIfEnabled("Bow before the Royal Gel!", new Color(245, 120, 245));
}
