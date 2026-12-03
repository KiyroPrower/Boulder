using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class EaterofWorldsBody : CNPC
{
    public EaterofWorldsBody(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        SetState();
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        float distSq = Vector2.DistanceSquared(targetData.Center, Npc.Center);

        switch (Runtime.EaterOfWorldsState)
        {
            case 1 when distSq <= 250000f && Main.rand.Next(1200) == 0:
                Projectile.NewProjectile(null, Npc.Center, -Vector2.UnitY * 6f, 671, 8, 0f, -1);
                break;

            case 2 when distSq <= 490000f && Main.rand.Next(800) == 0:
                Projectile.NewProjectile(null, Npc.Center, -Vector2.UnitY * 12f, 671, 14, 0f, -1);
                break;

            case 3 when distSq <= 640000f && Main.rand.Next(300) == 0:
                Vector2 vel = Main.rand.Next(2) == 0
                    ? Npc.Center.DirectionTo(targetData.Center).RotatedByRandom(0.1) * 12f
                    : -Vector2.UnitY.RotatedByRandom(0.2) * 10f;
                Projectile.NewProjectile(null, Npc.Center, vel, 671, 17, 0f, -1);
                break;
        }
    }

    public override int SetState()
    {
        int segmentCount = CountActiveSegments();
        Color corruptPurple = new(177, 94, 255);

        if (segmentCount > 66)
        {
            TryTransition(0, 1, "The vile worm seeks a new victim", corruptPurple);
            return Runtime.EaterOfWorldsState;
        }

        if (segmentCount > 40)
        {
            TryTransition(1, 2, "Venomous scales burst apart!", corruptPurple);
            return Runtime.EaterOfWorldsState;
        }

        TryTransition(2, 3, "Unbridled fury!", corruptPurple);
        return Runtime.EaterOfWorldsState;
    }

    private int CountActiveSegments()
    {
        int count = 0;
        NPC[] npcs = Runtime.Engine?.Npcs ?? Main.npc;
        foreach (NPC candidate in npcs)
        {
            if (candidate is { active: true } && candidate.type is 13 or 14 or 15)
            {
                count++;
            }
        }

        return count;
    }

    private void TryTransition(int expected, int next, string message, Color color)
    {
        if (Runtime.EaterOfWorldsState != expected)
        {
            return;
        }

        Runtime.EaterOfWorldsState = next;
        if (Runtime.Config.EnableBroadcastConsumptionMode)
        {
            Runtime.Broadcast(message, color);
        }
    }

    public override void OnKilled()
    {
        SpawnDeathBurst(Runtime, Npc);
    }

    internal static void SpawnDeathBurst(ChallengerRuntime runtime, NPC npc)
    {
        if (runtime.EaterOfWorldsState is not (0 or 2))
        {
            return;
        }

        int burstSlot = Projectile.NewProjectile(null, npc.Center, Vector2.Zero, 501, 13, 0f, -1);
        if ((uint)burstSlot < (uint)Main.projectile.Length)
        {
            Main.projectile[burstSlot].timeLeft = 1;
            runtime.SyncProjectile(burstSlot);
        }

        for (int i = 0; i < 6; i++)
        {
            Projectile.NewProjectile(null, npc.Center, Vector2.UnitY.RotatedBy(Math.PI / 3.0 * i) * 5f, 909, 14, 0f, -1);
        }
    }

    public override void OnHurtPlayers(PlayerHurtContext context)
    {
        if (!Runtime.Config.EnableConsumptionMode)
        {
            return;
        }

        string text = Main.rand.Next(1, 3) == 1 ? "SIZZLE!" : "Watch out for my exploding scales!";
        Runtime.SendCombatText(text, new Color(177, 94, 255), Npc.Center + new Vector2(0f, -30f));
    }
}
