using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public sealed class LunaticCultist : HardmodeBossNpc
{
    private float _skill0 = 150f;
    private int _elementCycle;

    public LunaticCultist(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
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
        if (_skill0 >= 0f)
        {
            return;
        }

        Vector2 dir = Npc.DirectionTo(targetData.Position);
        int dmg = ScaledDamage(State == 3 ? 38 : 30);

        switch (_elementCycle % 3)
        {
            case 0:
                FireFan(dir, State == 3 ? 5 : 3, 0.2f, 13f, ProjectileID.CultistBossFireBall, dmg);
                break;
            case 1:
                FireRing(dir, State >= 2 ? 4 : 2, 7f, ProjectileID.CultistBossIceMist, dmg);
                break;
            default:
                FireFan(dir, State == 3 ? 3 : 2, 0.24f, 11.5f, ProjectileID.CultistBossLightningOrbArc, dmg + 4, dir.ToRotation());
                break;
        }

        _elementCycle++;
        _skill0 = State switch { 1 => 165f, 2 => 130f, _ => 95f };
    }

    public override int SetState() => UpdateThreePhaseState(
        0.65f, "The Lunatic Cultist channels the Elemental Tri-Cast ritual!", new Color(110, 175, 255),
        0.30f, "Ancient sigils accelerate the Cultist's elemental storm!", new Color(145, 130, 255),
        "The Lunar Seal cracks — the Cultist casts without restraint!", new Color(195, 95, 255));

    public override void OnHurtPlayers(PlayerHurtContext context) =>
        SendTauntIfEnabled("The ritual cannot be stopped!", new Color(130, 190, 255));
}
