using Boulder.Protocol;
using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.Handlers;

internal static class HardmodeWorldHandler
{
    private static readonly HashSet<int> HardmodeBossIds =
    [
        NPCID.QueenSlimeBoss,
        NPCID.Retinazer,
        NPCID.Spazmatism,
        NPCID.TheDestroyer,
        NPCID.SkeletronPrime,
        NPCID.Plantera,
        NPCID.Golem,
        NPCID.DukeFishron,
        NPCID.HallowBoss,
        NPCID.CultistBoss,
        NPCID.MoonLordCore
    ];

    public static void TickScheduledWorldEvent(ChallengerRuntime runtime)
    {
        if (runtime.WorldEvent == 0)
        {
            return;
        }

        switch (runtime.WorldEvent)
        {
            case 1 when Main.time == 1.0 && !Main.dayTime:
                Main.moonPhase = 0;
                runtime.SendNetMessage((int)PacketId.WorldInfo);
                runtime.WorldEvent = 0;
                break;

            case 2 when Main.time == 1.0 && !Main.dayTime:
                Main.bloodMoon = true;
                runtime.SendNetMessage((int)PacketId.WorldInfo);
                runtime.WorldEvent = 0;
                break;

            case 3 when Main.time == 1.0 && Main.dayTime:
                Main.eclipse = true;
                runtime.SendNetMessage((int)PacketId.WorldInfo);
                runtime.WorldEvent = 0;
                break;

            case 4 when Main.time == 1.0 && !Main.dayTime && !LanternNight.LanternsUp:
                LanternNight.ToggleManualLanterns();
                runtime.WorldEvent = 0;
                break;

            case 5 when Main.time == 1.0 && !Main.dayTime:
                WorldGen.spawnMeteor = false;
                WorldGen.dropMeteor();
                runtime.WorldEvent = 0;
                break;
        }
    }

    public static void OnPlayerDamagedInHardmodeEvent(PlayerHurtContext ctx, ChallengerConfig config)
    {
        if (!Main.hardMode || !config.EnableHardmodeEventEscalation || ctx.IsPvp || !ctx.Player.IsConnected)
        {
            return;
        }

        if (ctx.SourceNpcIndex < 0 && ctx.SourceProjectileType < 0)
        {
            return;
        }

        if (Main.bloodMoon && !Main.dayTime && Main.rand.Next(100) < 35)
        {
            int debuff = Main.rand.Next(2) == 0 ? BuffID.Bleeding : BuffID.Ichor;
            ctx.Player.AddBuff(debuff, 210);
        }
        else if (Main.eclipse && Main.dayTime && Main.rand.Next(100) < 35)
        {
            int debuff = Main.rand.Next(2) == 0 ? BuffID.BrokenArmor : BuffID.CursedInferno;
            ctx.Player.AddBuff(debuff, 210);
        }
    }

    public static void OnBossKilled(ChallengerRuntime runtime, NPC npc)
    {
        if (!Main.hardMode || !runtime.Config.EnableHardmodeBossBounty || !HardmodeBossIds.Contains(npc.type))
        {
            return;
        }

        if ((npc.type == NPCID.Retinazer && NPC.AnyNPCs(NPCID.Spazmatism))
            || (npc.type == NPCID.Spazmatism && NPC.AnyNPCs(NPCID.Retinazer)))
        {
            return;
        }

        runtime.Broadcast(
            $"[Challenger] {npc.FullName} has fallen! All challengers receive Challenger's Triumph (+60s Well Fed, Regeneration & Ironskin)!",
            new Color(255, 215, 80));

        foreach (IBoulderPlayer player in runtime.Server.OnlinePlayers)
        {
            if (!player.IsConnected || player.IsDead)
            {
                continue;
            }

            player.AddBuff(BuffID.WellFed3, 3600);
            player.AddBuff(BuffID.Regeneration, 3600);
            player.AddBuff(BuffID.Ironskin, 3600);
        }

        for (int i = 0; i < 4; i++)
        {
            Item.NewItem(null, npc.Center + new Vector2(Main.rand.Next(-48, 49), Main.rand.Next(-32, 33)), ItemID.Heart);
            Item.NewItem(null, npc.Center + new Vector2(Main.rand.Next(-48, 49), Main.rand.Next(-32, 33)), ItemID.Star);
        }
    }

    public static string GetWorldProgressionTier()
    {
        if (!Main.hardMode) return "Pre-Hardmode";
        if (NPC.downedMoonlord) return "Post-Moon Lord (Endgame)";
        if (NPC.downedAncientCultist) return "Lunar Events";
        if (NPC.downedGolemBoss) return "Post-Golem";
        if (NPC.downedPlantBoss) return "Post-Plantera";
        if (NPC.downedMechBoss1 && NPC.downedMechBoss2 && NPC.downedMechBoss3) return "Post-Mechanical Bosses";
        return "Early Hardmode";
    }

    public static int ScaleBossDamage(int baseDamage, ChallengerConfig config)
    {
        float mult = Math.Clamp(config.HardmodeBossDamageMultiplier, 0.25f, 3.0f);
        return Math.Max(1, (int)(baseDamage * mult));
    }
}
