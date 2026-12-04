using Boulder.Sdk;
using Boulder.Sdk.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CProjs;

public sealed class BeetleHeal : CProjectile
{
    private BeetleHeal(ChallengerRuntime runtime, Projectile projectile, float[] ai, int label)
        : base(runtime, projectile, ai, label)
    {
    }

    public override void ProjectileAi()
    {
        Player? ownerPlayer = (uint)OwnerPlayerIndex < (uint)Main.player.Length ? Main.player[OwnerPlayerIndex] : null;
        Player? weakest = Runtime.NearWeakestPlayer(Proj.Center, 640000f, ownerPlayer);
        if (weakest is not null && OwnerPlayerIndex != weakest.whoAmI)
        {
            Proj.Center += (weakest.Center - Proj.Center).SafeNormalize(Vector2.Zero) * 10f;
        }

        if (Proj.active && Proj.timeLeft <= Ai[1] - 60f)
        {
            Ai[0] = Math.Clamp(Ai[0], 0f, 200f);
            if (TryHealCollidingAlly(ownerPlayer?.name ?? "Unknown"))
            {
                return;
            }
        }

        Update();
    }

    private bool TryHealCollidingAlly(string healerName)
    {
        try
        {
            int healAmount = (int)Ai[0] - Runtime.Config.OtherPlayerHealAmount;
            foreach (IBoulderPlayer ally in Runtime.Server.OnlinePlayers)
            {
                if (!ally.IsConnected || ally.Index == OwnerPlayerIndex || (uint)ally.Index >= (uint)Main.player.Length)
                {
                    continue;
                }

                Player native = Main.player[ally.Index];
                if (!native.active || native.dead)
                {
                    continue;
                }

                if ((Proj.Center - native.Center).LengthSquared() <= native.width * native.height)
                {
                    ApplyAllyHeal(ally, native, healAmount, healerName);
                    Kill();
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            Runtime.Logger.LogError(ex, "[Challenger] BeetleHeal collision check failed.");
        }

        return false;
    }

    private void ApplyAllyHeal(IBoulderPlayer ally, Player native, int healAmount, string healerName)
    {
        Runtime.HealPlayer(native, healAmount, visible: false);
        ally.AddBuff(95, 300);
        Vector2 offset = new(Main.rand.Next(-60, 61), Main.rand.Next(61));
        if (Runtime.Config.EnableConsumptionMode)
        {
            var purple = new Color(210, 0, 255);
            Runtime.SendCombatText($"Beetle Heal + {healAmount} (Healer: {healerName})", purple, native.Center + offset);
            ally.SendMessage($"You were healed by {healerName} for {healAmount} HP", new RgbaColor(210, 0, 255));
        }
        else
        {
            Runtime.SendCombatText($"{healAmount}", new Color(0, 255, 0), native.Center + offset);
        }
    }

    public static BeetleHeal NewCProjectile(ChallengerRuntime runtime, Vector2 position, Vector2 velocity, int owner, float[] ai, int label)
    {
        int slot = runtime.SpawnCustomProjectile(Projectile.GetNoneSource(), position, velocity, 121, 0, 0f, owner);
        var proj = new BeetleHeal(runtime, Main.projectile[slot], ai, label);
        proj.Ai[1] = proj.Proj.timeLeft;
        runtime.CProjs[slot] = proj;
        proj.Update();
        return proj;
    }
}
