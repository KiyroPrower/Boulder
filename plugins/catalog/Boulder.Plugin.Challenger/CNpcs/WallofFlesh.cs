using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class WallofFlesh : CNPC
{
    public const float CooldownOfSkill0 = 150f;
    public const float CooldownOfSkill1 = 120f;

    private float _skill0 = CooldownOfSkill0;
    private float _skill1 = CooldownOfSkill1;

    public WallofFlesh(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        _skill0 -= 1f;
        _skill1 -= 1f;
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        Vector2 dir = Npc.DirectionTo(targetData.Position);
        SetState();

        if (_skill0 < 0f)
        {
            FireLaserVolley(dir);
        }

        if (_skill1 < 0f)
        {
            FireBloodVolley(dir);
        }
    }

    private void FireLaserVolley(Vector2 dir)
    {
        switch (State)
        {
            case 0:
                Projectile.NewProjectile(null, Npc.Center, dir * 13f, 467, 14, 5f, -1);
                _skill0 = CooldownOfSkill0 + Main.rand.Next(51);
                break;
            case 1:
                Projectile.NewProjectile(null, Npc.Center, dir * 20f, 467, 18, 5f, -1);
                _skill0 = CooldownOfSkill0;
                break;
            case 2:
                Projectile.NewProjectile(null, Npc.Center, dir * 26f, 467, 22, 5f, -1);
                _skill0 = CooldownOfSkill0 - 20f;
                break;
            case 3:
                Projectile.NewProjectile(null, Npc.Center, dir * 28f, 467, 26, 5f, -1);
                Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(0.18) * 24f, 467, 24, 5f, -1);
                Projectile.NewProjectile(null, Npc.Center, dir.RotatedBy(-0.18) * 24f, 467, 24, 5f, -1);
                _skill0 = CooldownOfSkill0 - 45f;
                break;
        }
    }

    private void FireBloodVolley(Vector2 dir)
    {
        (int count, int damage, int ySpread, float jitter, float speed, float nextCooldown) = State switch
        {
            0 => (3, 14, 200, 0.2f, 10f, CooldownOfSkill0 + Main.rand.Next(51)),
            1 => (4, 18, 200, 0.2f, 10f, CooldownOfSkill0),
            2 => (6, 20, 220, 0.22f, 11f, CooldownOfSkill0),
            _ => (8, 24, 220, 0.22f, 11f, CooldownOfSkill1 - 25f)
        };

        for (int i = 0; i < count; i++)
        {
            Vector2 pos = Npc.Center + new Vector2(0f, Main.rand.Next(-ySpread, ySpread));
            Vector2 vel = (dir + (Vector2.One.RotatedByRandom(Math.PI) * jitter)) * speed;
            Projectile.NewProjectile(null, pos, vel, 811, damage, 5f, -1);
        }

        _skill1 = nextCooldown;
    }

    public override int SetState()
    {
        Color hellOrange = new(255, 77, 0);
        if (Npc.life >= LifeMax * 0.6f)
        {
            TryTransition(0, 1, "A sinful blood sacrifice summons the ancient guardian!", hellOrange);
            return State;
        }

        if (Npc.life >= LifeMax * 0.3f)
        {
            TryTransition(1, 2, "Pay the price!", hellOrange);
            return State;
        }

        TryTransition(2, 3, "Fast and Furious!", hellOrange);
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
        if (Runtime.Config.EnableConsumptionMode)
        {
            Runtime.SendCombatText("I'll bite you to pieces!", new Color(0, 146, 255), Npc.Center);
        }
    }
}
