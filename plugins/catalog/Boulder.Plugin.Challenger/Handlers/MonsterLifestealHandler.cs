using Boulder.Plugin.Challenger.CProjs;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.Handlers;

internal static class MonsterLifestealHandler
{
    public static void OnPlayerDamaged(ChallengerRuntime runtime, PlayerHurtContext ctx)
    {
        if (!runtime.Config.EnableMonsterSucksBlood)
        {
            return;
        }

        if (ctx.SourceNpcIndex >= 0 && (uint)ctx.SourceNpcIndex < (uint)Main.npc.Length)
        {
            TouchedAndBeSucked(runtime, ctx);
        }
        else if (ctx.SourceProjectileType >= 0)
        {
            ProjAndBeSucked(runtime, ctx);
        }
    }

    private static void TouchedAndBeSucked(ChallengerRuntime runtime, PlayerHurtContext ctx)
    {
        NPC sourceNpc = Main.npc[ctx.SourceNpcIndex];
        int cappedDamage = Math.Min(ctx.Damage, 1500);
        NPC? weakest = runtime.NearestWeakestNpc(sourceNpc.Center, 4000000f);
        int targetIndex = ctx.SourceNpcIndex;
        float npcHeal;

        if (weakest is null || !weakest.boss)
        {
            npcHeal = ((cappedDamage * 0.8f) + (sourceNpc.lifeMax * 0.05f)) * runtime.Config.BloodAbsorptionRatio;
        }
        else
        {
            npcHeal = ((cappedDamage * 0.5f) + (sourceNpc.lifeMax * 0.008f)) * runtime.Config.BloodAbsorptionRatioForBoss;
            targetIndex = weakest.whoAmI;
        }

        float playerHeal = ComputePlayerInterceptHeal(ctx.NativePlayer, cappedDamage);
        BloodBagProj.NewCProjectile(
            runtime,
            ctx.NativePlayer.Center,
            Vector2.Zero,
            ctx.Player.Index,
            0,
            [playerHeal, 0f, 0f, targetIndex, npcHeal, 0f, 0f, 0f]);
    }

    private static void ProjAndBeSucked(ChallengerRuntime runtime, PlayerHurtContext ctx)
    {
        Vector2 center = ctx.NativePlayer.Center;
        NPC? weakest = runtime.NearestWeakestNpc(center, 9000000f);
        int cappedDamage = Math.Min(ctx.Damage, 1500);
        float npcHeal = weakest is null || !weakest.boss
            ? cappedDamage * runtime.Config.BloodAbsorptionRatio
            : (cappedDamage + (weakest.lifeMax * 0.008f)) * runtime.Config.BloodAbsorptionRatioForBoss;

        float playerHeal = ComputePlayerInterceptHeal(ctx.NativePlayer, cappedDamage);
        BloodBagProj.NewCProjectile(
            runtime,
            center,
            Vector2.Zero,
            ctx.Player.Index,
            0,
            [playerHeal, 0f, 0f, -1f, npcHeal, 0f, 0f, 0f]);
    }

    private static float ComputePlayerInterceptHeal(Player player, int cappedDamage)
    {
        float raw = Math.Max(0, cappedDamage - player.statDefense);
        return Math.Clamp((1f - player.endurance) * raw * 0.6f, 0f, 400f);
    }
}
