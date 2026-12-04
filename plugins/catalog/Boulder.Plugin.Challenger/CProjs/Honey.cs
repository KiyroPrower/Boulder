using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CProjs;

public sealed class Honey : CProjectile
{
    private Honey(ChallengerRuntime runtime, Projectile projectile, float[] ai, int label)
        : base(runtime, projectile, ai, label)
    {
    }

    public override void ProjectileAi()
    {
        if (Label == 1)
        {
            TickHoneyPot();
        }
        else if (Label == 2)
        {
            TickHiveGrenade();
        }
    }

    private void TickHoneyPot()
    {
        if (Proj.active && Proj.timeLeft < Ai[0] - 30f && TryHealContactPlayer())
        {
            return;
        }

        if (Proj.timeLeft < 120)
        {
            Kill();
            Runtime.Honey[Proj.whoAmI] = 0;
        }
    }

    private bool TryHealContactPlayer()
    {
        Player[] players = Runtime.Engine?.Players ?? Main.player;
        int limit = Math.Min(players.Length, Main.maxPlayers);
        for (int i = 0; i < limit; i++)
        {
            Player? player = players[i];
            if (player is not { active: true, dead: false })
            {
                continue;
            }

            if ((Proj.Center - player.Center).LengthSquared() > player.width * player.height / 2f)
            {
                continue;
            }

            int heal = player.whoAmI != OwnerPlayerIndex ? Main.rand.Next(8, 16) : Main.rand.Next(5, 12);
            if (Runtime.Config.EnableConsumptionMode)
            {
                Runtime.HealPlayer(player, heal, visible: false);
                Runtime.SendCombatText($"Honey Pot Heal + {heal}", new Color(232, 229, 74), player.Center);
            }
            else
            {
                Runtime.HealPlayer(player, heal);
            }

            Runtime.SetPlayerBuff(player.whoAmI, 48, 300);
            Kill();
            return true;
        }

        return false;
    }

    private void TickHiveGrenade()
    {
        ChallengerConfig cfg = Runtime.Config;
        int interval = Math.Max(1, cfg.HivePackSecondaryInterval);
        if (!Proj.active || Proj.timeLeft >= Ai[0] - 60f || Runtime.Timer % interval != 0)
        {
            return;
        }

        int slot = Runtime.SpawnCustomProjectile(
            Proj.GetProjectileSource_FromThis(),
            Proj.Center,
            Vector2.Zero,
            cfg.HivePackSecondaryProjId,
            cfg.HivePackSecondaryProjDamage,
            cfg.HivePackSecondaryProjKnockback,
            OwnerPlayerIndex);
        Main.projectile[slot].usesLocalNPCImmunity = true;
        Runtime.SyncProjectile(slot);
        Kill();
        Runtime.Honey[Proj.whoAmI] = 0;
    }

    public static Honey NewCProjectile(ChallengerRuntime runtime, Vector2 position, Vector2 velocity, int label, int owner, float[] ai)
    {
        ChallengerConfig cfg = runtime.Config;
        int slot = runtime.SpawnCustomProjectile(
            Projectile.GetNoneSource(),
            position,
            velocity,
            cfg.HivePackInitialProjId,
            cfg.HivePackInitialProjDamage,
            cfg.HivePackInitialProjKnockback,
            owner,
            0f,
            label - 1);
        var proj = new Honey(runtime, Main.projectile[slot], ai, label);
        proj.Ai[0] = proj.Proj.timeLeft;
        runtime.CProjs[slot] = proj;
        runtime.SyncProjectile(slot);
        return proj;
    }
}
