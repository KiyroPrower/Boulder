using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class SlimeKing : CNPC
{
    private const float CooldownOfSkill0 = 250f;
    private const float CooldownOfSkill1 = 250f;
    private const float CooldownOfSkill2 = 250f;

    public SlimeKing(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        SpawnTeleportIceSpikes();
        SetState();

        switch (State)
        {
            case 1:
                TickPhase1(targetData);
                break;
            case 2:
                TickPhase2(targetData);
                break;
            case 3:
                TickPhase3(targetData);
                break;
            case 4:
                TickPhase4(targetData);
                break;
        }
    }

    private void SpawnTeleportIceSpikes()
    {
        if (Npc.ai[0] <= -200f || Npc.ai[0] >= -120f)
        {
            return;
        }

        Point tileOrigin = Npc.Bottom.ToTileCoordinates();
        const int spikeCount = 20;
        const int step = 1;
        tileOrigin.X += Npc.direction * 3;
        int idx = (int)((Npc.ai[0] / 2f) + 101f);
        const int batch = 4;
        int start = idx / batch * batch;
        int end = idx % batch != 0 ? start : start + batch;

        for (int i = start; i < end && i < spikeCount; i++)
        {
            int xOffset = i * step;
            Npc.AI_123_Deerclops_TryMakingSpike(ref tileOrigin, Npc.direction, spikeCount, i, xOffset);
            Npc.AI_123_Deerclops_TryMakingSpike(ref tileOrigin, -Npc.direction, spikeCount, i, xOffset);
        }
    }

    private void TickPhase1(NPCAimedTarget targetData)
    {
        Ai[0] -= 1f;
        if (Ai[0] < 0f && Npc.ai[0] != -120f && Npc.ai[0] != -200f)
        {
            float dirX = targetData.Position.X - Npc.Center.X > 0f ? 1f : -1f;
            Npc.velocity.X += dirX * Main.rand.Next(5, 12);
            Npc.velocity.Y += -2f * Main.rand.Next(1, 4);
            Ai[0] = CooldownOfSkill0 + Main.rand.Next(121);
            Npc.netUpdate = true;
        }
    }

    private void TickPhase2(NPCAimedTarget targetData)
    {
        Ai[0] -= 1f;
        Ai[1] -= 1f;
        if (Ai[0] < 0f && Npc.ai[0] != -120f && Npc.ai[0] != -200f)
        {
            float dirX = targetData.Position.X - Npc.Center.X > 0f ? 1f : -1f;
            Npc.velocity += new Vector2(dirX, -2f) * Main.rand.Next(3, 7);
            Ai[0] = CooldownOfSkill0 + Main.rand.Next(81);
            Npc.netUpdate = true;
        }

        if (Ai[1] < 0f)
        {
            Projectile.NewProjectile(null, Npc.Center, Vector2.Zero, 464, 16, 32f, -1);
            Ai[1] = CooldownOfSkill1 + Main.rand.Next(151);
        }
    }

    private void TickPhase3(NPCAimedTarget targetData)
    {
        Ai[1] -= 1f;
        Ai[2] -= 1f;
        Vector2 dir = Npc.DirectionTo(targetData.Position).SafeNormalize(Vector2.Zero) * 2.5f;

        if (Ai[1] < 0f)
        {
            Projectile.NewProjectile(null, Npc.Center, Vector2.Zero, 464, 16, 64f, -1);
            Ai[1] = CooldownOfSkill1 + Main.rand.Next(121);
        }

        if (Ai[2] < 120f && Ai[2] % 40f == 0f)
        {
            Projectile.NewProjectile(null, Npc.Center, dir, 348, 18, 64f, -1);
        }

        if (Ai[2] < 0f)
        {
            Ai[2] = CooldownOfSkill2 + 300f;
        }
    }

    private void TickPhase4(NPCAimedTarget targetData)
    {
        Ai[1] -= 1f;
        Ai[2] -= 1f;
        if (Ai[1] < 0f && Ai[2] == 500f)
        {
            Projectile.NewProjectile(null, Npc.Center, Vector2.One.RotatedBy(Main.rand.NextDouble() * Math.PI), 464, 8, 64f, -1);
            Projectile.NewProjectile(null, Npc.Center, Vector2.One.RotatedBy(Main.rand.NextDouble() * Math.PI), 464, 8, 64f, -1);
            Ai[1] = CooldownOfSkill1 + Main.rand.Next(151);
        }

        Vector2 dir = Npc.DirectionTo(targetData.Position).SafeNormalize(Vector2.Zero) * 2.25f;
        if (Ai[2] < 180f && Ai[2] % 60f == 0f)
        {
            if (Main.rand.Next(1, 3) == 2)
            {
                Projectile.NewProjectile(null, Npc.Center, dir, 348, 16, 64f, -1);
                Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(0.45), 348, 14, 64f, -1);
                Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(-0.45), 348, 14, 64f, -1);
            }
            else
            {
                Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(0.4), 348, 14, 64f, -1);
                Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(-0.4), 348, 14, 64f, -1);
            }
        }

        if (Ai[2] < 0f)
        {
            Ai[2] = CooldownOfSkill2 + 200f;
        }
    }

    public override int SetState()
    {
        Color iceBlue = new(0, 146, 255);
        if (Npc.life >= LifeMax * 0.7f)
        {
            TryTransition(0, 1, "King Slime returns having mastered ice magic", iceBlue);
            return State;
        }

        if (Npc.life >= LifeMax * 0.4f)
        {
            TryTransition(1, 2, "Freezing winds howl", iceBlue);
            return State;
        }

        if (Npc.life >= LifeMax * 0.2f)
        {
            TryTransition(2, 3, "You feel chilled to the bone", iceBlue);
            return State;
        }

        TryTransition(3, 4, "King Slime is enraged!", iceBlue);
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
        if (Npc is null || !Runtime.Config.EnableConsumptionMode)
        {
            return;
        }

        string taunt = Main.rand.Next(1, 4) switch
        {
            1 => "Terrible dodging!",
            2 => "Can't even beat me? Go home and drink your milk!",
            _ => "Noob!"
        };
        Runtime.SendCombatText(taunt, new Color(0, 146, 255), Npc.Center + new Vector2(0f, -30f));
    }
}
