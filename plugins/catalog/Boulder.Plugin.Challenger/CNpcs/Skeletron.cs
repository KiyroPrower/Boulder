using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class Skeletron : CNPC
{
    private const int MaxSurrandNum = 10;

    private float _rotate;
    private readonly List<int> _surrandIndex = new();
    private int _skill0 = 240;

    public Skeletron(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        _skill0--;
        SetState();
        NPCAimedTarget targetData = Npc.GetTargetData(true);

        switch (State)
        {
            case 1:
                TickPhase1(targetData);
                break;
            case 2:
                TickPhase2();
                break;
            case 3:
                TickPhase3();
                break;
            case 4:
                TickPhase4();
                break;
        }

        MaintainCursedSkulls();
        _rotate += 0.1f;
    }

    private void TickPhase1(NPCAimedTarget targetData)
    {
        if (_skill0 < 0)
        {
            Vector2 dir = Npc.Center.DirectionTo(targetData.Center);
            Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(Math.PI / 6.0), 270, 11, 5f, -1);
            _skill0 = 220 + Main.rand.Next(-60, 61);
        }
    }

    private void TickPhase2()
    {
        if (_skill0 < 0)
        {
            for (int i = 0; i < 4; i++)
            {
                Projectile.NewProjectile(null, Npc.Center, Vector2.UnitY.RotatedBy((Math.PI / 2.0 * i) + _rotate) * 4f, 270, 12, 5f, -1);
            }

            _skill0 = 160 + Main.rand.Next(-60, 61);
        }
    }

    private void TickPhase3()
    {
        if (_skill0 < 0)
        {
            int count = Main.rand.Next(4, 7);
            for (int i = 0; i < count; i++)
            {
                Projectile.NewProjectile(null, Npc.Center, Vector2.UnitY.RotatedBy((Math.PI * 2.0 / 5.0 * i) + _rotate) * 3f, 270, 15, 5f, -1);
            }

            _skill0 = 120 + Main.rand.Next(-60, 61);
        }

        if (Npc.ai[1] == 1f && Npc.ai[2] % 10f == 0f)
        {
            SpawnTimedShadowOrb(15, 40);
        }
    }

    private void TickPhase4()
    {
        if (_skill0 < 0)
        {
            int count = Main.rand.Next(5, 10);
            if (Main.rand.Next(2) == 0)
            {
                for (int i = 0; i < count; i++)
                {
                    Projectile.NewProjectile(null, Npc.Center, Vector2.UnitY.RotatedBy((Math.PI / 3.0 * i) + _rotate) * 3f, 270, 18, 30f, -1);
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    Projectile.NewProjectile(null, Npc.Center, Vector2.UnitY.RotatedBy((Math.PI / 4.0 * i) + _rotate) * 5f, 299, 18, 30f, -1);
                }
            }

            _skill0 = 100 + Main.rand.Next(-60, 31);
        }

        if (Npc.ai[1] == 1f && Npc.ai[2] % 5f == 0f)
        {
            SpawnTimedShadowOrb(20, 180);
        }
    }

    private void SpawnTimedShadowOrb(int damage, int timeLeft)
    {
        int slot = Projectile.NewProjectile(null, Npc.Center, Vector2.Zero, 299, damage, 5f, -1);
        if ((uint)slot < (uint)Main.projectile.Length)
        {
            Main.projectile[slot].timeLeft = timeLeft;
            Runtime.SyncProjectile(slot);
        }
    }

    private void MaintainCursedSkulls()
    {
        if (Ai[0] < MaxSurrandNum && Main.rand.Next(180) == 0)
        {
            int slot = NPC.NewNPC(Npc.GetSpawnSourceForNPCFromNPCAI(), (int)Npc.Center.X, (int)Npc.Center.Y, 34);
            if ((uint)slot < (uint)Main.npc.Length)
            {
                Main.npc[slot].lifeMax = 500;
                Main.npc[slot].life = 501;
                Ai[0] += 1f;
                _surrandIndex.Add(slot);
            }
        }

        Ai[0] -= _surrandIndex.RemoveAll(idx => (uint)idx >= (uint)Main.npc.Length || Main.npc[idx] is not { active: true } n || n.netID != 34);
    }

    public override int SetState()
    {
        Color boneColor = new(150, 143, 102);
        if (Npc.life >= LifeMax * 0.7f)
        {
            TryTransition(0, 1, "The sealed Skeleton King awakens!", boneColor);
            return State;
        }

        if (Npc.life >= LifeMax * 0.4f)
        {
            TryTransition(1, 2, "CREAKING BONES", boneColor);
            return State;
        }

        if (Npc.life >= LifeMax * 0.2f)
        {
            TryTransition(2, 3, "The curse begins to take hold", boneColor);
            return State;
        }

        TryTransition(3, 4, "Decrepit and decaying!", boneColor);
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

        string text = Main.rand.Next(1, 4) switch
        {
            1 => "If I catch you again, you're finished!",
            2 => "I'll smash you!",
            _ => "Wanna get cozy again?"
        };
        Runtime.SendCombatText(text, new Color(150, 143, 102), Npc.Center + new Vector2(0f, -30f));
    }

    public override void OnKilled()
    {
        for (int i = 0; i < 35; i++)
        {
            Projectile.NewProjectile(null, Npc.Center, Vector2.UnitY.RotatedBy(Math.PI * 2.0 / 35.0 * i) * 5f, 299, 21, 10f, -1);
        }
    }
}
