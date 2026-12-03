using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class EaterofWorldsHead : CNPC
{
    public EaterofWorldsHead(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void OnKilled()
    {
        EaterofWorldsBody.SpawnDeathBurst(Runtime, Npc);
    }

    public override void OnHurtPlayers(PlayerHurtContext context)
    {
        if (!Runtime.Config.EnableConsumptionMode)
        {
            return;
        }

        string text = Main.rand.Next(1, 4) switch
        {
            1 => "Venomous fang bite!",
            2 => "I'll ram you!",
            _ => "GWAAAH!"
        };
        Runtime.SendCombatText(text, new Color(177, 94, 255), Npc.Center + new Vector2(0f, -30f));
    }
}
