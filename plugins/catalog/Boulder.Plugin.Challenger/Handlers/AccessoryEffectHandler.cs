using Boulder.Plugin.Challenger.CProjs;
using Boulder.Protocol;
using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.Handlers;

internal static class AccessoryEffectHandler
{
    public static void TickAccessories(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        Item[] armor = player.armor;
        for (int i = 3; i < 10; i++)
        {
            switch (armor[i].type)
            {
                case 1321:
                case 4002:
                case 4006:
                    RefillArrow(runtime, player);
                    break;
                case 3333:
                    HivePack(runtime, player);
                    break;
                case 3090:
                    RoyalGel(runtime, player);
                    break;
                case 3224:
                    WormScarf(runtime, player);
                    break;
                case 3097:
                case 977:
                case 984:
                    CthulhuShield(runtime, player, cPlayer);
                    break;
            }
        }
    }

    public static void OnNpcStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        Item[] armor = ctx.NativePlayer.armor;
        for (int i = 3; i < 10; i++)
        {
            if (armor[i].type == 4987)
            {
                VolatileGelatin(runtime, ctx.Npc);
            }
        }
    }

    private static void RefillArrow(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        int interval = Math.Max(1, cfg.RefillInterval);
        if (cfg.RefillEnabled && runtime.Timer % interval == 0)
        {
            RefillConfiguredAmmo(runtime, player, cfg);
        }

        foreach (int buffId in cfg.RefillPermanentBuffs)
        {
            runtime.SetPlayerBuff(player.whoAmI, buffId, 180);
        }
    }

    private static void RefillConfiguredAmmo(ChallengerRuntime runtime, Player player, ChallengerConfig cfg)
    {
        foreach (int ammoType in cfg.RefillAmmoIds)
        {
            int duplicateCount = 0;
            for (int i = 0; i < player.inventory.Length; i++)
            {
                Item slot = player.inventory[i];
                if (player.controlUseItem && slot.consumable && slot.type > 0 && Array.IndexOf(cfg.RefillAmmoIds, slot.type) >= 0)
                {
                    slot.stack = cfg.RefillStackSize;
                    runtime.SendNetMessage((int)PacketId.PlayerSlot, remoteClient: player.whoAmI, number: player.whoAmI, number2: i);
                }
                else if (slot.type == ammoType)
                {
                    duplicateCount++;
                    if (duplicateCount > 1)
                    {
                        slot.type = 0;
                        slot.stack = 0;
                        runtime.SendNetMessage((int)PacketId.PlayerSlot, remoteClient: player.whoAmI, number: player.whoAmI, number2: i);
                    }
                }
            }
        }
    }

    private static void HivePack(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.HivePack)
        {
            return;
        }

        int interval = Math.Max(1, cfg.HivePackSpawnInterval);
        if (Main.rand.Next(30) == 0 && runtime.Timer % interval == 0)
        {
            Vector2 velocity = -Vector2.UnitY.RotatedByRandom(Math.PI / 2.0) * 7f;
            Honey.NewCProjectile(runtime, player.Center, velocity, 2, player.whoAmI, new float[1]);
        }
    }

    private static void RoyalGel(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.RoyalGel || cfg.RoyalGelList.Length == 0)
        {
            return;
        }

        int interval = Math.Max(1, cfg.RoyalGelTimer);
        if (Main.rand.Next(1, 101) > cfg.RoyalGelChance || runtime.Timer % interval != 0)
        {
            return;
        }

        int itemType = cfg.RoyalGelList[Main.rand.Next(cfg.RoyalGelList.Length)];
        Vector2 pos = player.Center + new Vector2(Main.rand.Next(-860, 861), -600f) + new Vector2(18f, 18f);
        int slot = Item.NewItem(null, pos, itemType, 1, 0);
        if ((uint)slot < (uint)Main.item.Length)
        {
            Main.item[slot].color = new Color(Main.rand.Next(256), Main.rand.Next(256), Main.rand.Next(256));
            runtime.SendNetMessage((int)PacketId.TweakItem, number: slot, number2: 1f);
        }
    }

    private static void CthulhuShield(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        int cooldownTicks = runtime.Config.CthulhuShieldTime * 60;
        if (player.dashDelay == -1 && runtime.Timer - cPlayer.CthulhuShieldTime >= cooldownTicks)
        {
            runtime.SendNetMessage((int)PacketId.PlayerDodge, number: player.whoAmI, number2: 2f);
            cPlayer.CthulhuShieldTime = (int)runtime.Timer;
        }

        if (runtime.Timer - cPlayer.CthulhuShieldTime == cooldownTicks)
        {
            IBoulderPlayer? boulderPlayer = runtime.Server.GetPlayer(player.whoAmI);
            if (boulderPlayer is { IsConnected: true })
            {
                runtime.SendCombatText(boulderPlayer, "Dash accessory cooldown ready", new Color(255, 183, 183), player.Center);
            }
        }
    }

    private static void WormScarf(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        if (cfg.EnableWormScarf && cfg.WormScarfImmuneList.Length > 0)
        {
            int slots = Math.Clamp(cfg.WormScarfBuffSlotsChecked, 0, player.buffType.Length);
            bool cleared = false;
            for (int i = 0; i < slots; i++)
            {
                if (Array.IndexOf(cfg.WormScarfImmuneList, player.buffType[i]) >= 0)
                {
                    cleared = true;
                    player.buffType[i] = 0;
                    player.buffTime[i] = 0;
                    if (i < player.buffImmune.Length)
                    {
                        player.buffImmune[i] = true;
                    }
                }
            }

            if (cleared)
            {
                runtime.SendNetMessage((int)PacketId.PlayerBuff, remoteClient: player.whoAmI, number: player.whoAmI);
            }
        }

        foreach (int buffId in cfg.WormScarfPermanentBuffs)
        {
            runtime.SetPlayerBuff(player.whoAmI, buffId, 180);
        }
    }

    private static void VolatileGelatin(ChallengerRuntime runtime, NPC npc)
    {
        int[] dropList = runtime.Config.VolatileGelatin;
        if (dropList.Length == 0 || !npc.CanBeChasedBy() || npc.SpawnedFromStatue)
        {
            return;
        }

        int itemId = dropList[Main.rand.Next(dropList.Length)];
        Item.NewItem(null, npc.Center + new Vector2(10f, 10f), itemId);
    }
}
