using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class SkeletronHand : CNPC
{
    private int _timer;

    public SkeletronHand(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        SetState();
        if (State == 1)
        {
            if (Npc.ai[2] is 2f or 5f)
            {
                SpawnShadowOrb(30);
            }
        }
        else if (State == 2)
        {
            if (Npc.ai[2] is 2f or 5f)
            {
                _timer++;
                if (_timer % 5 == 0)
                {
                    SpawnShadowOrb(2400);
                }
            }
            else
            {
                _timer = 0;
            }
        }
    }

    private void SpawnShadowOrb(int timeLeft)
    {
        int slot = Projectile.NewProjectile(null, Npc.Center, Vector2.Zero, 299, 10, 5f, -1);
        if ((uint)slot < (uint)Main.projectile.Length)
        {
            Main.projectile[slot].timeLeft = timeLeft;
            Runtime.SyncProjectile(slot);
        }
    }

    public override int SetState()
    {
        if (Npc.life >= LifeMax * 0.7f)
        {
            if (State == 0)
            {
                State = 1;
            }

            return State;
        }

        if (State == 1)
        {
            State = 2;
            if (Runtime.Config.EnableBroadcastConsumptionMode)
            {
                Color boneColor = new(150, 143, 102);
                if (Npc.ai[0] == -1f)
                {
                    Runtime.Broadcast("You hurt my left hand!!!", boneColor);
                }
                else if (Npc.ai[0] == 1f)
                {
                    Runtime.Broadcast("You hurt my right hand!!!", boneColor);
                }
            }
        }

        return State;
    }

    public override void OnKilled()
    {
        double angleOffset = Main.rand.NextDouble() * 3.0;
        int projType = Npc.ai[0] == -1f ? 270 : 299;
        for (int i = 0; i < 10; i++)
        {
            Projectile.NewProjectile(null, Npc.Center, Vector2.UnitY.RotatedBy((Math.PI / 5.0 * i) + angleOffset) * 5f, projType, 20, 30f, -1);
        }
    }

    public override void OnHurtPlayers(PlayerHurtContext context)
    {
        if (Runtime.Config.EnableConsumptionMode)
        {
            string text = Main.rand.Next(1, 4) switch
            {
                1 => "You think you can beat Grandpa Skeletron? Dream on!",
                2 => "Take this slap!",
                _ => "Stay away from the Dungeon!!!"
            };
            Runtime.SendCombatText(text, new Color(150, 143, 102), Npc.Center + new Vector2(0f, -30f));
        }

        context.Player.AddBuff(23, 60);
    }
}
