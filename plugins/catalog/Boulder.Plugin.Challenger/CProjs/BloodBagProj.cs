using Boulder.Protocol;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.CProjs;

public sealed class BloodBagProj : CProjectile
{
    public float Speed { get; private set; }

    private BloodBagProj(ChallengerRuntime runtime, Projectile projectile, float[] ai, int label)
        : base(runtime, projectile, ai, label)
    {
    }

    public override void ProjectileAi()
    {
        NPC? target = ResolveTargetNpc();
        Speed = ComputeTravelSpeed(target);
        target = MoveTowardTarget(target);

        if (TryHealNpc(target))
        {
            return;
        }

        if (Proj.active && Proj.timeLeft <= Ai[1] - 60f && TryPlayerIntercept())
        {
            return;
        }

        Update();
    }

    private NPC? ResolveTargetNpc()
    {
        int npcIndex = (int)Ai[3];
        return npcIndex != -1 && (uint)npcIndex < (uint)Main.npc.Length ? Main.npc[npcIndex] : null;
    }

    private static float ComputeTravelSpeed(NPC? npc)
    {
        if (npc is not null && npc.type is 134 or 135 or 136)
        {
            return 25f;
        }

        if (NPC.downedAncientCultist) return 20f;
        if (NPC.downedFishron || NPC.downedEmpressOfLight) return 18f;
        if (NPC.downedGolemBoss) return 15f;
        if (NPC.downedPlantBoss) return 13f;
        if (NPC.downedMechBossAny) return 11f;
        if (Main.hardMode) return 8f;
        if (NPC.downedBoss3) return 6f;
        if (NPC.downedBoss2) return 4.5f;
        return NPC.downedBoss1 ? 3.5f : 2f;
    }

    private NPC? MoveTowardTarget(NPC? target)
    {
        if ((int)Ai[3] != -1 && target is { active: true })
        {
            Proj.Center += (target.Center - Proj.Center).SafeNormalize(Vector2.Zero) * Speed;
            return target;
        }

        NPC? fallback = Runtime.NearestWeakestNpc(Proj.position, 4000000f);
        if (fallback is not null)
        {
            Proj.Center += (fallback.Center - Proj.Center).SafeNormalize(Vector2.Zero) * Speed;
            Ai[3] = fallback.whoAmI;
        }

        return fallback;
    }

    private bool TryHealNpc(NPC? target)
    {
        if (target is not { active: true } || !Proj.active)
        {
            return false;
        }

        if ((Proj.position - target.Center).LengthSquared() > target.width * target.height / 2f)
        {
            return false;
        }

        int maxHeal = (int)(target.lifeMax * Runtime.Config.BloodAbsorptionRatioMax);
        int healAmount = (int)Ai[4];
        if (target.life + healAmount > maxHeal)
        {
            healAmount = maxHeal - target.life;
        }

        target.life += healAmount;
        if (Runtime.Config.EnableConsumptionMode)
        {
            Runtime.SendCombatText($"Enemy Heal + {(int)Ai[4]}", new Color(190, 255, 0), target.Center);
        }
        else
        {
            target.HealEffect((int)Ai[4], true);
        }

        Kill();
        Runtime.SendNetMessage((int)PacketId.NpcUpdate, number: target.whoAmI);
        return true;
    }

    private bool TryPlayerIntercept()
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

            int healAmount = (int)Ai[0];
            if (Runtime.Config.EnableConsumptionMode)
            {
                Runtime.HealPlayer(player, healAmount, visible: false);
                Runtime.SendCombatText($"Blood Pack Heal + {healAmount}", new Color(0, 255, 0), player.Center);
            }
            else
            {
                Runtime.HealPlayer(player, healAmount);
            }

            Kill();
            return true;
        }

        return false;
    }

    public static BloodBagProj NewCProjectile(ChallengerRuntime runtime, Vector2 position, Vector2 velocity, int owner, int label, float[] ai)
    {
        int slot = runtime.SpawnCustomProjectile(Projectile.GetNoneSource(), position, velocity, 125, 0, 0f, owner);
        var proj = new BloodBagProj(runtime, Main.projectile[slot], ai, label);
        proj.Ai[1] = proj.Proj.timeLeft;
        runtime.CProjs[slot] = proj;
        runtime.SyncProjectile(slot);
        return proj;
    }
}
