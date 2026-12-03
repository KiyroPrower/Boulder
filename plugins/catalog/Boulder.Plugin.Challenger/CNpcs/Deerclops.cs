using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class Deerclops : CNPC
{
    private float _skill0;

    public Deerclops(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void NpcAi()
    {
        _skill0 += 1f;
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        if (Npc.ai[0] == 6f)
        {
            Npc.life += 2;
            Npc.StrikeNPC(0, 0f, 0, false, false, 255, null);
        }

        SetState();
        switch (State)
        {
            case 1:
                SpawnShadowHands(3, 12);
                break;
            case 2:
                TickEnragedPhase(targetData, shadowDamage: 12, iceInterval: 7f, iceSpread: 1536, iceOffsetY: -768f, iceSpeed: 1f, iceDamage: 5, iceKnockback: 0f);
                break;
            case 3:
                TickEnragedPhase(targetData, shadowDamage: 13, iceInterval: 3f, iceSpread: 1024, iceOffsetY: -1024f, iceSpeed: 3f, iceDamage: 9, iceKnockback: 5f);
                break;
        }
    }

    private void TickEnragedPhase(
        NPCAimedTarget targetData,
        int shadowDamage,
        float iceInterval,
        int iceSpread,
        float iceOffsetY,
        float iceSpeed,
        int iceDamage,
        float iceKnockback)
    {
        if (Npc.ai[0] == 1f && Npc.ai[1] == 30f)
        {
            Point tileOrigin = Npc.Top.ToTileCoordinates();
            for (int k = 5; k < 20; k++)
            {
                Npc.AI_123_Deerclops_ShootRubbleUp(ref targetData, ref tileOrigin, 20, 1, 200f, k);
            }

            if (Npc.ai[1] == 79f)
            {
                Npc.ai[0] = 5f;
                Npc.ai[1] = 0f;
            }
        }
        else
        {
            SpawnShadowHands(8, shadowDamage);
        }

        if (_skill0 >= iceInterval)
        {
            Vector2 spawnPos = targetData.Position + new Vector2(Main.rand.Next(-iceSpread, iceSpread), iceOffsetY);
            Projectile.NewProjectile(null, spawnPos, Vector2.UnitY * iceSpeed, 174, iceDamage, iceKnockback, -1);
            _skill0 = 0f;
        }
    }

    private void SpawnShadowHands(int count, int damage)
    {
        if (Npc.ai[0] != 5f || Npc.ai[1] != 59f || Main.netMode == 1 || (uint)Npc.target >= (uint)Main.player.Length)
        {
            return;
        }

        Player target = Main.player[Npc.target];
        for (int i = 0; i < count; i++)
        {
            Projectile.RandomizeInsanityShadowFor(target, true, out Vector2 spawnPos, out Vector2 vel, out float ai0, out float ai1);
            Projectile.NewProjectile(null, spawnPos, vel, 965, damage, 0f, Main.myPlayer, ai0, ai1, 0f);
        }
    }

    public override int SetState()
    {
        Color frostBlue = new(111, 160, 213);
        if (Npc.life >= LifeMax * 0.8f)
        {
            TryTransition(0, 1, "The distant behemoth will destroy everything you own.", frostBlue);
            return State;
        }

        if (Npc.life >= LifeMax * 0.3f)
        {
            TryTransition(1, 2, "Snow and ice rain down from the sky", frostBlue);
            return State;
        }

        TryTransition(2, 3, "You will face total annihilation", frostBlue);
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

        string text = Main.rand.Next(1, 3) == 1 ? "Tear it down! Tear it down!" : "RAAWR!";
        Runtime.SendCombatText(text, new Color(111, 160, 213), Npc.Center + new Vector2(0f, -30f));
    }
}
