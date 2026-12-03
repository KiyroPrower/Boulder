using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public sealed class DukeFishron : HardmodeBossNpc
{
    private float _skill0 = 150f;
    private float _skill1 = 260f;

    public DukeFishron(ChallengerRuntime runtime, NPC npc) : base(runtime, npc)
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
        int dmg = ScaledDamage(State == 3 ? 38 : 30);

        if (_skill0 < 0f)
        {
            int count = State switch { 1 => 3, 2 => 5, _ => 7 };
            FireFan(dir, count, 0.18f, 13f, ProjectileID.SharknadoBolt, dmg);
            _skill0 = State == 3 ? 110f : 155f;
        }

        if (_skill1 < 0f && State >= 2)
        {
            int ring = State == 3 ? 8 : 6;
            FireRing(Vector2.UnitX, ring, 9.5f, ProjectileID.SharknadoBolt, dmg);
            _skill1 = State == 3 ? 190f : 260f;
        }
    }

    public override int SetState() => UpdateThreePhaseState(
        0.55f, "Duke Fishron stirs a violent oceanic tempest!", new Color(60, 210, 200),
        0.20f, "Duke Fishron's eyes glow with abyssal fury!", new Color(40, 230, 255),
        "Abyssal Phantom unleashed — Duke Fishron vanishes into the storm!", new Color(25, 160, 255));

    public override void OnHurtPlayers(PlayerHurtContext context)
    {
        if (context.Player.IsConnected)
        {
            context.Player.AddBuff(BuffID.Bleeding, 240);
        }

        SendTauntIfEnabled("Drown in the deep!", new Color(60, 215, 255));
    }
}
