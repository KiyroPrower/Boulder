using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class QueenBee : CNPC
{
    private int _chargeBoostCount;

    public QueenBee(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        SetState();

        float boost = State switch
        {
            1 => 0.04f,
            2 => 0.07f,
            3 or 4 => 0.12f,
            _ => 0f
        };

        if (boost > 0f)
        {
            ApplyChargeBoost(targetData, boost);
        }

        if (State == 3 && Main.rand.Next(6) == 0)
        {
            Projectile.NewProjectile(null, Npc.Bottom, Vector2.UnitY.RotatedByRandom(Math.PI / 2.0) * -8f, 719, 12, 1f, -1);
        }
        else if (State == 4 && Npc.ai[1] % 12f == 0f)
        {
            Vector2 pos = Npc.position - new Vector2(Main.rand.Next(-1024, 1024), 384f);
            Projectile.NewProjectile(null, pos, Vector2.UnitY * -3f, 719, 20, 1f, -1);
        }
    }

    private void ApplyChargeBoost(NPCAimedTarget targetData, float multiplier)
    {
        if (Npc.ai[0] == 0f && Npc.ai[1] is 1f or 3f or 5f && Npc.ai[2] == 0f && _chargeBoostCount < 1)
        {
            _chargeBoostCount++;
            bool facingTarget = (Npc.direction == 1 && targetData.Position.X > Npc.position.X)
                || (Npc.direction == -1 && targetData.Position.X < Npc.position.X);
            Npc.velocity += facingTarget ? Npc.velocity * multiplier : -Npc.velocity * multiplier;
            Npc.netUpdate = true;
        }
        else
        {
            _chargeBoostCount = 0;
        }
    }

    public override int SetState()
    {
        if (Npc.life >= LifeMax * 0.7f)
        {
            TryTransition(0, 1, "Who dares disturb my beehive!");
            return State;
        }

        if (Npc.life >= LifeMax * 0.4f)
        {
            TryTransition(1, 2, "Don't steal my honey!");
            return State;
        }

        if (Npc.life >= LifeMax * 0.2f)
        {
            TryTransition(2, 3, "Take a face full of stingers!");
            return State;
        }

        if (State == 3)
        {
            State = 4;
        }

        return State;
    }

    private void TryTransition(int expected, int next, string message)
    {
        if (State != expected)
        {
            return;
        }

        State = next;
        if (Runtime.Config.EnableBroadcastConsumptionMode)
        {
            Runtime.Broadcast(message, Color.Yellow);
        }
    }

    public override void OnHurtPlayers(PlayerHurtContext context)
    {
        if (!Runtime.Config.EnableConsumptionMode)
        {
            return;
        }

        string text = Main.rand.Next(1, 4) switch
        {
            1 => "BUZZZZ",
            2 => "BUZZZZZZZZ",
            _ => "BZZT"
        };
        Runtime.SendCombatText(text, Color.Yellow, Npc.Center + new Vector2(0f, -30f));
    }
}
