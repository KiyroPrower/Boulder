using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

internal sealed class BrainofCthulhu : CNPC
{
    public BrainofCthulhu(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        SetState();
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        if (Npc.ai[0] >= 0f || Npc.ai[3] != 225f)
        {
            return;
        }

        if (State == 2)
        {
            SpawnMirageVolley(targetData, Main.rand.Next(2, 5), fakeDamage: 0, realDamage: 15, altDamage: 0, fakeKnockback: 0f);
        }
        else if (State == 3)
        {
            SpawnMirageVolley(targetData, Main.rand.Next(4, 7), fakeDamage: 14, realDamage: 18, altDamage: 18, fakeKnockback: 5f);
        }
    }

    private void SpawnMirageVolley(
        NPCAimedTarget targetData,
        int count,
        int fakeDamage,
        int realDamage,
        int altDamage,
        float fakeKnockback)
    {
        for (int i = 0; i < count; i++)
        {
            float vx = (float)Main.rand.NextDouble() - 0.5f;
            float vy = -0.25f * (float)Math.Cos(Math.PI * vx);
            Vector2 delta = targetData.Center - Npc.Center;

            Projectile.NewProjectile(null, (targetData.Center * 2f) - Npc.Center, new Vector2(-vx, -vy) * 17f, 811, fakeDamage, fakeKnockback, -1);
            Projectile.NewProjectile(null, new Vector2(delta.X * 2f, 0f) + Npc.Center, new Vector2(-vx, vy) * 17f, 811, altDamage, fakeKnockback, -1);
            Projectile.NewProjectile(null, new Vector2(0f, delta.Y * 2f) + Npc.Center, new Vector2(vx, -vy) * 17f, 811, altDamage, fakeKnockback, -1);
            Projectile.NewProjectile(null, Npc.Center, new Vector2(vx, vy) * 17f, 811, realDamage, 5f, -1);
        }
    }

    public override int SetState()
    {
        Color crimson = new(255, 94, 94);
        if (Npc.life >= LifeMax * 0.98f)
        {
            TryTransition(0, 1, "The Aberration has found a fresh brain!", crimson);
            return State;
        }

        if (Npc.life >= LifeMax * 0.5f)
        {
            TryTransition(1, 2, "Can you really tell the real blood bolts from the fakes?", crimson);
            return State;
        }

        TryTransition(2, 3, "Real or fake? Who knows!", crimson);
        return State;
    }

    private void TryTransition(int expected, int next, string message, Color color)
    {
        if (State != expected)
        {
            return;
        }

        State = next;
        if (Runtime.Config.EnableBroadcastConsumptionMode)
        {
            Runtime.Broadcast(message, color);
        }
    }

    public override void OnHurtPlayers(PlayerHurtContext context)
    {
        if (!Runtime.Config.EnableConsumptionMode)
        {
            return;
        }

        string text = Main.rand.Next(1, 3) == 1 ? "Right in your face!" : "ROOOAR!";
        Runtime.SendCombatText(text, Color.Red, Npc.Center + new Vector2(0f, -30f));
    }
}
