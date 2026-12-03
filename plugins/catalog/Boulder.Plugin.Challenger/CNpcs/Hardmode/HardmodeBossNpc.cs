using Boulder.Plugin.Challenger.Handlers;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public abstract class HardmodeBossNpc : CNPC
{
    protected HardmodeBossNpc(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    protected int ScaledDamage(int baseDamage) =>
        HardmodeWorldHandler.ScaleBossDamage(baseDamage, Runtime.Config);

    protected int UpdateThreePhaseState(
        float phase1Ratio,
        string? phase1Msg,
        Color phase1Color,
        float phase2Ratio,
        string phase2Msg,
        Color phase2Color,
        string phase3Msg,
        Color phase3Color,
        bool strictSequence = false)
    {
        float ratio = LifeMax > 0 ? Npc.life / (float)LifeMax : 1f;
        if (ratio >= phase1Ratio)
        {
            if (State == 0)
            {
                State = 1;
                BroadcastPhase(phase1Msg, phase1Color);
            }

            return State;
        }

        if (ratio >= phase2Ratio)
        {
            if (strictSequence ? State == 1 : State < 2)
            {
                State = 2;
                BroadcastPhase(phase2Msg, phase2Color);
            }

            return State;
        }

        if (strictSequence ? State == 2 : State < 3)
        {
            State = 3;
            BroadcastPhase(phase3Msg, phase3Color);
        }

        return State;
    }

    protected void BroadcastPhase(string? message, Color color)
    {
        if (!string.IsNullOrEmpty(message) && Runtime.Config.EnableBroadcastConsumptionMode)
        {
            Runtime.Broadcast(message, color);
        }
    }

    protected void FireFan(Vector2 dir, int count, float spread, float speed, int projType, int damage, float ai0 = 0f)
    {
        for (int i = 0; i < count; i++)
        {
            float angle = (i - ((count - 1) * 0.5f)) * spread;
            Vector2 vel = dir.RotatedBy(angle) * speed;
            Projectile.NewProjectile(null, Npc.Center, vel, projType, damage, 1f, -1, ai0);
        }
    }

    protected void FireRing(Vector2 baseAxis, int count, float speed, int projType, int damage, double angleOffset = 0.0)
    {
        for (int i = 0; i < count; i++)
        {
            Vector2 vel = baseAxis.RotatedBy((Math.PI * 2.0 / count * i) + angleOffset) * speed;
            Projectile.NewProjectile(null, Npc.Center, vel, projType, damage, 1f, -1);
        }
    }

    protected void SendTauntIfEnabled(string text, Color color)
    {
        if (Runtime.Config.EnableConsumptionMode)
        {
            Runtime.SendCombatText(text, color, Npc.Center);
        }
    }
}
