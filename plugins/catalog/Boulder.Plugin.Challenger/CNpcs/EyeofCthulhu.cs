using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class EyeofCthulhu : CNPC
{
    public const float CooldownOfSkill0 = 150f;
    public const float CooldownOfSkill1 = 150f;
    public const float CooldownOfSkill2 = 500f;

    private float _skill0 = CooldownOfSkill0;
    private float _skill1 = CooldownOfSkill1;
    private float _skill2 = CooldownOfSkill2;

    public EyeofCthulhu(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    private void SpawnServants(int number)
    {
        int current = NPC.CountNPCS(5);
        int toSpawn = Math.Min(number, 20 - current);
        for (int i = 0; i < toSpawn; i++)
        {
            NPC.NewNPC(null, (int)Npc.Bottom.X + Main.rand.Next(-32, 33), (int)Npc.Bottom.Y, 5);
        }
    }

    public override void NpcAi()
    {
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        if (Npc.ai[0] == 1f && Npc.ai[1] % 2f == 0f)
        {
            Projectile.NewProjectile(null, Npc.Center, Npc.rotation.ToRotationVector2() * 3f, 96, 8, 5f, -1);
        }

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
                TickPhase3();
                break;
            case 4:
                TickPhase4();
                break;
        }
    }

    private void TickPhase1(NPCAimedTarget targetData)
    {
        _skill0 -= 1f;
        if (_skill0 < 0f && Npc.ai[1] == 0f)
        {
            Vector2 dir = Npc.DirectionTo(targetData.Position);
            if (Npc.ai[2] == 40f)
            {
                Projectile.NewProjectile(null, Npc.Bottom, dir * 8f, 96, 4, 5f, -1);
            }
            else if (Npc.ai[2] == 80f)
            {
                Projectile.NewProjectile(null, Npc.Bottom, dir * 10f, 96, 5, 5f, -1);
            }
            else if (Npc.ai[2] == 100f)
            {
                Projectile.NewProjectile(null, Npc.Bottom, dir * 10f, 96, 6, 6f, -1);
                _skill0 = 150f + Main.rand.Next(100);
            }
        }

        if (Npc.ai[1] == 2f && Npc.ai[3] is 0f or 1f or 2f && Npc.ai[2] <= 2f)
        {
            Npc.velocity += Npc.velocity * 0.1f;
            Npc.netUpdate = true;
        }
    }

    private void TickPhase2(NPCAimedTarget targetData)
    {
        _skill0 -= 1f;
        if (_skill0 < 0f && Npc.ai[1] == 0f && Npc.ai[2] == 120f)
        {
            Vector2 dir = Npc.DirectionTo(targetData.Position);
            if (Main.rand.Next(1, 3) == 1)
            {
                Projectile.NewProjectile(null, Npc.Center, dir * 12f, 96, 8, 5f, -1);
            }

            Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(0.1) * 11f, 96, 7, 5f, -1);
            Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(-0.1) * 11f, 96, 7, 5f, -1);
            _skill0 = 150f;
            Npc.ai[2] = 100f;
            SpawnServants(2);
        }

        if (Npc.ai[1] == 2f && Npc.ai[3] is 0f or 1f or 2f && Npc.ai[2] == 0f)
        {
            DashBoostAndFire(18f, 5);
        }
    }

    private void TickPhase3()
    {
        _skill1 -= 1f;
        if (_skill1 < 0f)
        {
            SpawnServants(3);
            _skill1 = 150f + Main.rand.Next(51);
        }

        if (Npc.ai[1] == 4f && Npc.ai[2] % 15f == 0f)
        {
            int slot = Runtime.SpawnCustomProjectile(null, Npc.Center, Vector2.One.RotatedByRandom(Math.PI * 2.0) * 0.5f, 96, 6, 5f);
            Main.projectile[slot].timeLeft = 240;
            Runtime.SyncProjectile(slot);
        }

        if (Npc.ai[1] == 4f && Npc.ai[3] is 0f or 1f or 2f && Npc.ai[2] == 0f)
        {
            DashBoostAndFire(20f, 5);
        }
    }

    private void TickPhase4()
    {
        _skill1 -= 1f;
        _skill2 -= 1f;
        if (_skill1 < 0f)
        {
            SpawnServants(3);
            _skill1 = 250f + Main.rand.Next(150);
        }

        if (_skill2 < 0f && Npc.ai[1] == 4f && Npc.ai[3] == 4f)
        {
            Npc.ai[3] = 0f;
            _skill2 = 500f;
        }

        if (Npc.ai[1] == 4f && Npc.ai[2] % 10f == 0f)
        {
            int slot = Runtime.SpawnCustomProjectile(null, Npc.Center, Vector2.One.RotatedByRandom(Math.PI * 2.0) * 0.5f, 96, 9, 5f);
            Main.projectile[slot].timeLeft = 600;
            Runtime.SyncProjectile(slot);
        }

        if (Npc.ai[1] == 4f && Npc.ai[3] is 0f or 1f or 2f && Npc.ai[2] == 0f)
        {
            DashBoostAndFire(30f, 6);
        }
    }

    private void DashBoostAndFire(float projSpeed, int projDamage)
    {
        Npc.velocity += Npc.velocity;
        Vector2 dir = Npc.velocity.SafeNormalize(Vector2.Zero);
        Npc.netUpdate = true;
        Projectile.NewProjectile(null, Npc.Center + (dir * 2f), dir * projSpeed, 96, projDamage, 5f, -1);
    }

    public override int SetState()
    {
        Color gray = new(200, 200, 200);
        if (Npc.life >= LifeMax * 0.7f)
        {
            TryTransition(0, 1, "Burn! Unquenchable flames!", gray);
            return 0;
        }

        if (Npc.life >= LifeMax * 0.4f)
        {
            TryTransition(1, 2, "Did you find that bullet?", gray);
            return 1;
        }

        if (Npc.life >= LifeMax * 0.2f)
        {
            TryTransition(2, 3, "Full speed ahead!", gray);
            return 2;
        }

        TryTransition(3, 4, "Frenzied roaring!!!", gray);
        return 3;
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

        string text = Main.rand.Next(1, 3) == 1 ? "Is that all?!" : "I'm gonna wreck you!";
        Runtime.SendCombatText(text, new Color(200, 200, 200), Npc.Center + new Vector2(0f, -30f));
    }
}
