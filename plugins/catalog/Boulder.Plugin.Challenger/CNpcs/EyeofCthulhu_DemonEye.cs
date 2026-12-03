using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class EyeofCthulhu_DemonEye : CNPC
{
    public const float CooldownOfSkill0 = 200f;
    private float _skill0 = CooldownOfSkill0;

    public EyeofCthulhu_DemonEye(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        _skill0 -= 1f;
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        Vector2 dir = Npc.DirectionTo(targetData.Position + new Vector2(Main.rand.Next(-32, 33), Main.rand.Next(-32, 33)));
        if (_skill0 < 0f && dir.X * Npc.velocity.X > 0f && Npc.HasPlayerTarget)
        {
            Projectile.NewProjectile(null, Npc.Center, dir * 6f, 84, 4, 5f, -1);
            _skill0 += CooldownOfSkill0 + Main.rand.Next(51);
        }
    }
}
