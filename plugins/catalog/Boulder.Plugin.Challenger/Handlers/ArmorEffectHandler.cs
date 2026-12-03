using Boulder.Plugin.Challenger.CProjs;
using Boulder.Protocol;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.Handlers;

internal static class ArmorEffectHandler
{
    public static bool IsWhipProjectile(int projectileType) => projectileType switch
    {
        841 or 912 or 913 or 914 or 952
        or 1028 or 1029 or 1030 or 1031 or 1032 or 1033 or 1034 or 1035 or 1104
        or 847 or 848 or 849 or 915 => true,
        _ => false
    };

    public static bool IsHallowedSet(Item[] armor) =>
        (armor[1].type == 551 || armor[1].type == 4900)
        && (armor[2].type == 552 || armor[2].type == 4901)
        && armor[0].type is 559 or 553 or 558 or 4873 or 4896 or 4897 or 4898 or 4899;

    public static void TickPerFrameArmor(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        Item[] armor = player.armor;
        int head = armor[0].type;
        int body = armor[1].type;
        int legs = armor[2].type;

        if (TryTickPreHardmodeArmor(runtime, player, head, body, legs))
        {
            return;
        }

        TickHardmodePerFrameArmor(runtime, player, cPlayer, head, body, legs);
    }

    private static bool TryTickPreHardmodeArmor(ChallengerRuntime runtime, Player player, int head, int body, int legs)
    {
        if ((head == 228 || head == 960) && (body == 229 || body == 961) && (legs == 230 || legs == 962))
        {
            TickJungleArmor(runtime, player);
            return true;
        }

        if (head == 231 && body == 232 && legs == 233)
        {
            TickMoltenArmor(runtime, player);
            return true;
        }

        if (head == 2367 && body == 2368 && legs == 2369)
        {
            TickAnglerArmor(runtime, player);
            return true;
        }

        if (head == 2361 && body == 2362 && legs == 2363)
        {
            TickBeeArmor(runtime, player);
            return true;
        }

        if (head == 123 && body == 124 && legs == 125)
        {
            TickMeteorArmor(runtime, player);
            return true;
        }

        return false;
    }

    private static void TickHardmodePerFrameArmor(ChallengerRuntime runtime, Player player, CPlayer cPlayer, int head, int body, int legs)
    {
        if (head == 2370 && body == 2371 && legs == 2372)
        {
            TickSpiderArmor(runtime, player, cPlayer);
        }
        else if (head == 3776 && body == 3777 && legs == 3778)
        {
            TickForbiddenArmor(runtime, player);
        }
        else if (head == 4982 && body == 4983 && legs == 4984)
        {
            TickCrystalAssassinArmor(runtime, player);
        }
        else if (head == 684 && body == 685 && legs == 686)
        {
            TickFrostArmor(runtime, player);
        }
    }

    public static void TickStatBonusArmor(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        TickMiningArmor(runtime, player, cPlayer);
        TickFossilArmor(runtime, player, cPlayer);
        TickChlorophyteArmor(runtime, player, cPlayer);
        TickTurtleArmor(runtime, player, cPlayer);
        TickTikiArmorLife(runtime, player, cPlayer);
        TickBeetleArmorLife(runtime, player, cPlayer);
        TickSpectreArmor(runtime, player, cPlayer);
    }

    public static void OnNpcStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        int legs = ctx.NativePlayer.armor[2].type;
        switch (legs)
        {
            case 794:
                OnCrimsonStrike(runtime, ctx);
                break;
            case 100:
            case 958:
                OnShadowStrike(runtime, ctx);
                break;
            case 125:
                OnMeteorStrike(runtime, ctx);
                break;
            case 3268:
                OnObsidianStrike(runtime, ctx);
                break;
            case 153:
                OnNecroStrike(runtime, ctx);
                break;
            case 2372:
                OnSpiderStrike(runtime, ctx);
                break;
            case 552:
            case 4901:
                OnHallowedStrike(runtime, ctx);
                break;
            case 2202:
                OnBeetleStrike(runtime, ctx);
                break;
            case 1550:
                OnShroomiteStrike(runtime, ctx);
                break;
        }
    }

    public static void OnPlayerDamaged(ChallengerRuntime runtime, PlayerHurtContext ctx)
    {
        switch (ctx.NativePlayer.armor[2].type)
        {
            case 153:
                OnNecroHurt(runtime, ctx);
                break;
            case 258:
                OnNinjaHurt(runtime, ctx);
                break;
            case 4984:
                OnCrystalAssassinHurt(runtime, ctx);
                break;
            case 2202:
                OnBeetleHurt(runtime, ctx);
                break;
        }
    }

    public static void OnWhipProjectileAi(ChallengerRuntime runtime, Projectile proj)
    {
        if ((uint)proj.owner >= (uint)Main.player.Length)
        {
            return;
        }

        Player owner = Main.player[proj.owner];
        TickTikiWhip(runtime, owner, proj, mode: 0);
        TickSpookyWhip(runtime, owner, proj, mode: 0);
        TickTikiWhip(runtime, owner, proj, mode: 1);
        TickSpookyWhip(runtime, owner, proj, mode: 1);
    }

    public static void OnProjectileKilled(ChallengerRuntime runtime, Projectile proj)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.ShroomiteArmorEffect || (uint)proj.owner >= (uint)Main.player.Length)
        {
            return;
        }

        int interval = Math.Max(1, cfg.ShroomiteArmorInterval);
        if (runtime.Timer % interval != 0)
        {
            return;
        }

        Player owner = Main.player[proj.owner];
        int projId = cfg.ShroomiteArmorProjId;
        if (owner.ownedProjectileCounts[projId] >= 100 || proj.knockBack == cfg.ShroomiteArmorKnockback)
        {
            return;
        }

        Item[] armor = owner.armor;
        bool wearingShroomite = armor[0].type is 1546 or 1547 or 1548 && armor[1].type == 1549 && armor[2].type == 1550;
        bool excluded = proj.type is 90 or 92 or 640 or 631;
        if (!wearingShroomite || excluded || !proj.ranged)
        {
            return;
        }

        if ((proj.Center - owner.Center).LengthSquared() > 921600f)
        {
            return;
        }

        int count = Main.rand.Next(1, 5);
        int damage = (int)(proj.damage * cfg.ShroomiteArmorDamageMultiplier);
        for (int i = 0; i < count; i++)
        {
            double angle = (Math.PI * 2.0 / count * i) + (Main.time % 3.0);
            Vector2 vel = Vector2.UnitY.RotatedBy(angle) * 20f;
            int slot = runtime.SpawnCustomProjectile(Projectile.GetNoneSource(), proj.Center, vel, projId, damage, cfg.ShroomiteArmorKnockback, proj.owner);
            runtime.SyncProjectile(slot);
        }
    }

    private static void TickAnglerArmor(ChallengerRuntime runtime, Player player)
    {
        if (runtime.Timer % 120 != 0)
        {
            return;
        }

        foreach (int buffId in runtime.Config.AnglerArmorPermanentBuffs)
        {
            runtime.SetPlayerBuff(player.whoAmI, buffId, 180);
        }
    }

    private static void TickMoltenArmor(ChallengerRuntime runtime, Player player)
    {
        if (runtime.Timer % 120 != 0)
        {
            return;
        }

        foreach (int buffId in runtime.Config.MoltenArmorPermanentBuffs)
        {
            runtime.SetPlayerBuff(player.whoAmI, buffId, 180);
        }
    }

    private static void TickJungleArmor(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.JungleArmorEffect)
        {
            return;
        }

        int interval = Math.Max(1, cfg.JungleArmorProjInterval);
        if (Main.rand.Next(15) != 0 || runtime.Timer % interval != 0)
        {
            return;
        }

        int minId = Math.Min(cfg.JungleArmorProjId1, cfg.JungleArmorProjId2);
        int maxId = Math.Max(cfg.JungleArmorProjId1, cfg.JungleArmorProjId2);
        int projType = maxId > minId ? Main.rand.Next(minId, maxId) : minId;
        Vector2 vel = Vector2.One.RotatedByRandom(Math.PI * 2.0) * cfg.JungleArmorProjSpeed;
        int slot = runtime.SpawnCustomProjectile(
            player.GetProjectileSource_Accessory(player.armor[0]),
            player.Center,
            vel,
            projType,
            cfg.JungleArmorProjDamage,
            cfg.JungleArmorProjKnockback,
            player.whoAmI);
        runtime.SyncProjectile(slot);
    }

    private static void TickBeeArmor(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.BeeArmorEffect)
        {
            return;
        }

        int interval = Math.Max(1, cfg.BeeArmorBuffInterval);
        if (runtime.Timer % interval == 0)
        {
            foreach (int buffId in cfg.BeeArmorPermanentBuffs)
            {
                runtime.SetPlayerBuff(player.whoAmI, buffId, cfg.BeeArmorBuffDuration);
            }
        }

        if (Main.rand.Next(70) == 0)
        {
            Vector2 vel = -Vector2.UnitY.RotatedByRandom(Math.PI / 4.0) * 5.5f;
            Honey.NewCProjectile(runtime, player.Center, vel, 1, player.whoAmI, new float[1]);
        }
    }

    private static void TickMeteorArmor(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        int interval = Math.Max(1, cfg.MeteorArmorInterval);
        if (!cfg.MeteorArmorEffect || runtime.Timer % interval != 0)
        {
            return;
        }

        Vector2 origin = player.Center + new Vector2(Main.rand.Next(-860, 861), -600f);
        Vector2 vel = Vector2.UnitY.RotatedByRandom(0.3) * cfg.MeteorArmorProjSpeed;
        int slot = runtime.SpawnCustomProjectile(null, origin, vel, cfg.MeteorArmorProjId, cfg.MeteorArmorProjDamage, 0f, player.whoAmI);
        runtime.SyncProjectile(slot);
    }

    private static void TickSpiderArmor(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        if (runtime.Timer - cPlayer.SpiderArmorEffectTimer < 60 || !player.controlUp)
        {
            return;
        }

        NPC? target = runtime.NearestHostileNpc(player.Center, 360000f);
        Vector2 vel = target is not null
            ? (target.Center - player.Center).SafeNormalize(Vector2.Zero) * 17f
            : Vector2.Zero;
        SpiderArmorProj.NewCProjectile(runtime, player.Center, vel, 0, player.whoAmI, Array.Empty<float>());
        cPlayer.SpiderArmorEffectTimer = (int)runtime.Timer;
    }

    private static void TickCrystalAssassinArmor(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        int interval = Math.Max(1, cfg.CrystalAssassinInterval);
        if (!cfg.CrystalAssassinArmorEffect || runtime.Timer % interval != 0)
        {
            return;
        }

        if (runtime.NearestHostileNpc(player.Center, 360000f) is null)
        {
            return;
        }

        SpawnCrystalShardRing(runtime, player, cfg.CrystalAssassinAutoProjId);
    }

    private static void SpawnCrystalShardRing(ChallengerRuntime runtime, Player player, int projId)
    {
        float speed = projId == 94 ? 4f : 5f;
        int damage = projId == 94 ? 70 : 40;
        for (int i = 0; i < 20; i++)
        {
            double angle = (Math.PI / 10.0 * i) + (Math.PI / 20.0);
            Vector2 vel = Vector2.UnitY.RotatedBy(angle) * speed;
            int slot = runtime.SpawnCustomProjectile(player.GetProjectileSource_Item(player.armor[0]), player.Center, vel, projId, damage, 5f, player.whoAmI);
            runtime.SyncProjectile(slot);
        }
    }

    private static void TickForbiddenArmor(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.ForbiddenArmorEffect)
        {
            return;
        }

        int divisor = Math.Max(1, cfg.ForbiddenArmorChanceDivisor);
        if (Main.rand.Next(divisor) != 0)
        {
            return;
        }

        NPC? target = runtime.NearestHostileNpc(player.Center, 1000000f);
        int range = Math.Max(1, cfg.ForbiddenArmorRange);
        Vector2 pos = player.Center + (Vector2.UnitX.RotatedByRandom(Math.PI * 2.0) * Main.rand.Next(range));
        float ai0 = target is null ? -2f : target.whoAmI;
        int slot = runtime.SpawnCustomProjectile(null, pos, Vector2.Zero, cfg.ForbiddenArmorProjId, cfg.ForbiddenArmorProjDamage, 0f, player.whoAmI, ai0);
        runtime.SyncProjectile(slot);
    }

    private static void TickFrostArmor(ChallengerRuntime runtime, Player player)
    {
        ChallengerConfig cfg = runtime.Config;
        int interval = Math.Max(1, cfg.FrostArmorInterval);
        if (!cfg.FrostArmorEffect || runtime.Timer % interval != 0)
        {
            return;
        }

        Vector2 pos = player.Center + new Vector2(Main.rand.Next(-860, 861), -600f);
        int slot = runtime.SpawnCustomProjectile(null, pos, Vector2.UnitY, cfg.FrostArmorProjId, cfg.FrostArmorProjDamage, cfg.FrostArmorProjKnockback, player.whoAmI, 0f, Main.rand.Next(3));
        runtime.SyncProjectile(slot);
    }

    private static void TickMiningArmor(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        Item[] armor = player.armor;
        bool wearing = (armor[0].type == 88 || armor[0].type == 4008) && armor[1].type == 410 && armor[2].type == 411;
        if (wearing)
        {
            if (runtime.Timer % 20 == 0)
            {
                foreach (int buffId in runtime.Config.MiningArmorPermanentBuffs)
                {
                    runtime.SetPlayerBuff(player.whoAmI, buffId, 180);
                }
            }

            cPlayer.VeinMinerOpen = runtime.Config.MiningArmorVeinMiner;
        }
        else
        {
            cPlayer.VeinMinerOpen = false;
        }
    }

    private static void TickFossilArmor(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        if (!runtime.Config.FossilArmorEffect)
        {
            return;
        }

        Item[] armor = player.armor;
        bool wearing = armor[0].type == 3374 && armor[1].type == 3375 && armor[2].type == 3376;
        if (wearing && !cPlayer.FossilArmorEffectProj)
        {
            cPlayer.FossilArmorEffectProjIndex = FossiArmorProj.NewCProjectile(runtime, player.Center, Vector2.Zero, player.whoAmI, Array.Empty<float>(), 0).Proj.whoAmI;
            cPlayer.FossilArmorEffectProj = true;
        }
        else if (wearing && cPlayer.FossilArmorEffectProj && !IsCustomProjActive(runtime, cPlayer.FossilArmorEffectProjIndex))
        {
            cPlayer.FossilArmorEffectProjIndex = FossiArmorProj.NewCProjectile(runtime, player.Center, Vector2.Zero, player.whoAmI, Array.Empty<float>(), 0).Proj.whoAmI;
        }
        else if (!wearing && cPlayer.FossilArmorEffectProj)
        {
            runtime.KillProjectile(cPlayer.FossilArmorEffectProjIndex);
            cPlayer.FossilArmorEffectProjIndex = -1;
            cPlayer.FossilArmorEffectProj = false;
        }
    }

    private static void TickChlorophyteArmor(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        Item[] armor = player.armor;
        bool wearing = armor[0].type is 1001 or 1002 or 1003 or 5524 && armor[1].type == 1004 && armor[2].type == 1005;
        SyncBonusLife(runtime, player, cPlayer, wearing, cPlayer.ChlorophyteArmorEffectLife, runtime.Config.ChlorophyteArmorBonusHp, v => cPlayer.ChlorophyteArmorEffectLife = v);
    }

    private static void TickTurtleArmor(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        ChallengerConfig cfg = runtime.Config;
        Item[] armor = player.armor;
        bool wearing = armor[0].type == 1316 && armor[1].type == 1317 && armor[2].type == 1318;
        int intervalTicks = Math.Max(1, cfg.TurtleArmorIntervalSeconds) * 60;

        if (wearing && runtime.Timer % intervalTicks == 0)
        {
            int count = Main.rand.Next(15, 25);
            for (int i = 0; i < count; i++)
            {
                double angle = (Math.PI * 2.0 / count * i) + (Math.PI * 2.0 / (count * 2));
                Vector2 vel = Vector2.UnitY.RotatedBy(angle) * ((Main.rand.NextFloat() * 3f) + 9f);
                if (vel.Y > 0f)
                {
                    vel.Y *= 0.5f;
                }

                int slot = runtime.SpawnCustomProjectile(Projectile.GetNoneSource(), player.Center, vel, cfg.TurtleArmorProjId, cfg.TurtleArmorProjDamage, 5f, player.whoAmI);
                runtime.SyncProjectile(slot);
            }
        }

        SyncBonusLife(runtime, player, cPlayer, wearing, cPlayer.TurtleArmorEffectLife, cfg.TurtleArmorBonusHp, v => cPlayer.TurtleArmorEffectLife = v);
    }

    private static void TickTikiArmorLife(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        Item[] armor = player.armor;
        bool wearing = armor[0].type == 1159 && armor[1].type == 1160 && armor[2].type == 1161;
        SyncBonusLife(runtime, player, cPlayer, wearing, cPlayer.TikiArmorEffectLife, runtime.Config.TikiArmorBonusHp, v => cPlayer.TikiArmorEffectLife = v);
    }

    private static void TickBeetleArmorLife(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        Item[] armor = player.armor;
        bool wearing = armor[0].type == 2199 && (armor[1].type == 2200 || armor[1].type == 2201) && armor[2].type == 2202;
        SyncBonusLife(runtime, player, cPlayer, wearing, cPlayer.BeetleArmorEffectLife, runtime.Config.BeetleArmorBonusHp, v => cPlayer.BeetleArmorEffectLife = v);
    }

    private static void TickSpectreArmor(ChallengerRuntime runtime, Player player, CPlayer cPlayer)
    {
        ChallengerConfig cfg = runtime.Config;
        Item[] armor = player.armor;
        int bonus = cfg.SpectreArmorBonusStat;

        bool wearingHood = armor[0].type == 1503 && armor[1].type == 1504 && armor[2].type == 1505;
        if (wearingHood)
        {
            ApplySpectreBuffs(runtime, player, cfg);
        }

        UpdateSpectreHood(runtime, player, cPlayer, cfg, wearingHood, bonus);

        bool wearingMask = armor[0].type == 2189 && armor[1].type == 1504 && armor[2].type == 1505;
        if (wearingMask)
        {
            ApplySpectreBuffs(runtime, player, cfg);
        }

        UpdateSpectreMask(runtime, player, cPlayer, cfg, wearingMask, bonus);
    }

    private static void ApplySpectreBuffs(ChallengerRuntime runtime, Player player, ChallengerConfig cfg)
    {
        foreach (int buffId in cfg.SpectreArmorPermanentBuffs)
        {
            runtime.SetPlayerBuff(player.whoAmI, buffId, 180);
        }
    }

    private static void UpdateSpectreHood(ChallengerRuntime runtime, Player player, CPlayer cPlayer, ChallengerConfig cfg, bool wearing, int bonus)
    {
        if (wearing && cfg.SpectreHoodSpawnProjs == !cPlayer.SpectreArmorEffectLife)
        {
            player.statLifeMax += bonus;
            cPlayer.ExtraLife += bonus;
            runtime.SyncPlayerHp(player.whoAmI);
            cPlayer.SpectreArmorEffectLife = true;
            if (cfg.EnableConsumptionMode)
            {
                runtime.SendCombatText($"Max HP + {bonus}", new Color(0, 255, 255), player.Center);
            }

            if (cfg.SpectreHoodSpawnProjs)
            {
                cPlayer.SpectreArmorEffectProjIndex = SpectreArmorProj.NewCProjectile(runtime, player.Center + (Vector2.UnitY * 100f), Vector2.Zero, player.whoAmI, Array.Empty<float>(), 1).Proj.whoAmI;
            }
        }
        else if (wearing && cPlayer.SpectreArmorEffectLife && !IsCustomProjActive(runtime, cPlayer.SpectreArmorEffectProjIndex))
        {
            cPlayer.SpectreArmorEffectProjIndex = SpectreArmorProj.NewCProjectile(runtime, player.Center + (Vector2.UnitY * 100f), Vector2.Zero, player.whoAmI, Array.Empty<float>(), 1).Proj.whoAmI;
        }
        else if (!wearing && cPlayer.SpectreArmorEffectLife)
        {
            player.statLifeMax -= bonus;
            cPlayer.ExtraLife -= bonus;
            runtime.SyncPlayerHp(player.whoAmI);
            cPlayer.SpectreArmorEffectLife = false;
            if (cfg.EnableConsumptionMode)
            {
                runtime.SendCombatText($"Max HP - {bonus}", new Color(255, 0, 156), player.Center);
            }

            runtime.KillProjectile(cPlayer.SpectreArmorEffectProjIndex);
            cPlayer.SpectreArmorEffectProjIndex = -1;
        }
    }

    private static void UpdateSpectreMask(ChallengerRuntime runtime, Player player, CPlayer cPlayer, ChallengerConfig cfg, bool wearing, int bonus)
    {
        if (wearing && cfg.SpectreMaskSpawnProjs == !cPlayer.SpectreArmorEffectMana)
        {
            player.statManaMax += bonus;
            cPlayer.ExtraMana += bonus;
            runtime.SyncPlayerMana(player.whoAmI);
            cPlayer.SpectreArmorEffectMana = true;
            if (cfg.EnableConsumptionMode)
            {
                runtime.SendCombatText($"Max Mana + {bonus}", new Color(0, 255, 255), player.Center + new Vector2(0f, 32f));
            }

            if (cfg.SpectreMaskSpawnProjs)
            {
                cPlayer.SpectreArmorEffectProjIndex = SpectreArmorProj.NewCProjectile(runtime, player.Center + (Vector2.UnitY * 100f), Vector2.Zero, player.whoAmI, Array.Empty<float>(), 1).Proj.whoAmI;
            }
        }
        else if (wearing && cPlayer.SpectreArmorEffectMana && !IsCustomProjActive(runtime, cPlayer.SpectreArmorEffectProjIndex))
        {
            cPlayer.SpectreArmorEffectProjIndex = SpectreArmorProj.NewCProjectile(runtime, player.Center + (Vector2.UnitY * 100f), Vector2.Zero, player.whoAmI, Array.Empty<float>(), 1).Proj.whoAmI;
        }
        else if (!wearing && cPlayer.SpectreArmorEffectMana)
        {
            player.statManaMax -= bonus;
            cPlayer.ExtraMana -= bonus;
            runtime.SyncPlayerMana(player.whoAmI);
            cPlayer.SpectreArmorEffectMana = false;
            if (cfg.EnableConsumptionMode)
            {
                runtime.SendCombatText($"Max Mana - {bonus}", new Color(255, 0, 156), player.Center + new Vector2(0f, 32f));
            }

            runtime.KillProjectile(cPlayer.SpectreArmorEffectProjIndex);
            cPlayer.SpectreArmorEffectProjIndex = -1;
        }
    }

    private static void SyncBonusLife(
        ChallengerRuntime runtime,
        Player player,
        CPlayer cPlayer,
        bool wearing,
        bool currentlyApplied,
        int bonus,
        Action<bool> setFlag)
    {
        if (wearing && !currentlyApplied)
        {
            player.statLifeMax += bonus;
            cPlayer.ExtraLife += bonus;
            runtime.SyncPlayerHp(player.whoAmI);
            setFlag(true);
            if (runtime.Config.EnableConsumptionMode)
            {
                runtime.SendCombatText($"Max HP + {bonus}", new Color(0, 255, 255), player.Center);
            }
        }
        else if (!wearing && currentlyApplied)
        {
            player.statLifeMax -= bonus;
            cPlayer.ExtraLife -= bonus;
            runtime.SyncPlayerHp(player.whoAmI);
            setFlag(false);
            if (runtime.Config.EnableConsumptionMode)
            {
                runtime.SendCombatText($"Max HP - {bonus}", new Color(255, 0, 156), player.Center);
            }
        }
    }

    private static void TickTikiWhip(ChallengerRuntime runtime, Player owner, Projectile proj, int mode)
    {
        Item[] armor = owner.armor;
        bool wearing = armor[0].type == 1159 && armor[1].type == 1160 && armor[2].type == 1161;
        int minAi = mode == 0 ? 13 : 20;
        int maxAi = mode == 0 ? 48 : 70;
        int interval = Math.Max(1, runtime.Config.TikiArmorInterval);

        if (!wearing || proj.ai[0] < minAi || proj.ai[0] > maxAi || proj.ai[0] % 3f != 0f || runtime.Timer % interval != 0)
        {
            return;
        }

        var points = new List<Vector2>();
        Projectile.FillWhipControlPoints(proj, points);
        if (points.Count < 2)
        {
            return;
        }

        Vector2 tip = points[^2];
        int damage = (int)(proj.damage * runtime.Config.TikiArmorDamageMultiplier);
        int slot = runtime.SpawnCustomProjectile(null, tip, (tip - owner.Center) * 0.004f, runtime.Config.TikiArmorProjId, damage, 0f, owner.whoAmI);
        runtime.SyncProjectile(slot);
    }

    private static void TickSpookyWhip(ChallengerRuntime runtime, Player owner, Projectile proj, int mode)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.SpookyArmorEffect)
        {
            return;
        }

        Item[] armor = owner.armor;
        bool wearing = armor[0].type == 1832 && armor[1].type == 1833 && armor[2].type == 1834;
        int minAi = mode == 0 ? 13 : 35;
        int maxAi = mode == 0 ? 48 : 70;
        int interval = Math.Max(1, cfg.SpookyArmorInterval);

        if (!wearing || proj.ai[0] < minAi || proj.ai[0] > maxAi || proj.ai[0] % 4f != 0f || runtime.Timer % interval != 0)
        {
            return;
        }

        var points = new List<Vector2>();
        Projectile.FillWhipControlPoints(proj, points);
        if (points.Count < 2)
        {
            return;
        }

        Vector2 tip = points[^2];
        int projType = Main.dayTime ? cfg.SpookyArmorDayProjId : cfg.SpookyArmorNightProjId;
        int damage = (int)(proj.damage * cfg.SpookyArmorDamageMultiplier);
        int slot = runtime.SpawnCustomProjectile(null, tip, (tip - owner.Center) * 0.008f, projType, damage, 0f, owner.whoAmI);
        runtime.SyncProjectile(slot);
    }

    private static void OnCrimsonStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        int who = ctx.NativePlayer.whoAmI;
        if ((uint)who >= (uint)runtime.CPlayers.Length || runtime.CPlayers[who] is not { } cPlayer)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        if (armor[0].type != 792 || armor[1].type != 793 || armor[2].type != 794
            || !ctx.Critical
            || runtime.Timer - cPlayer.CrimsonArmorEffectTimer <= cfg.CrimsonArmorInterval
            || !ctx.Npc.CanBeChasedBy(null, false))
        {
            return;
        }

        NPC[] nearby = runtime.NearAllHostileNpcs(ctx.NativePlayer.Center, 102400f);
        if (nearby.Length == 0)
        {
            return;
        }

        int count = 0;
        foreach (NPC npc in nearby)
        {
            int heal = Math.Max(0, 10 - count);
            count++;
            if (heal == 0)
            {
                break;
            }

            Projectile.NewProjectile(null, npc.Center, Vector2.Zero, cfg.CrimsonArmorProjId, cfg.CrimsonArmorProjDamage, cfg.CrimsonArmorProjKnockback, -1, who, heal, 0f);
        }

        cPlayer.CrimsonArmorEffectTimer = (int)runtime.Timer;
    }

    private static void OnShadowStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        int who = ctx.NativePlayer.whoAmI;
        if ((uint)who >= (uint)runtime.CPlayers.Length || runtime.CPlayers[who] is not { } cPlayer)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        bool wearing = (armor[0].type == 102 || armor[0].type == 956)
            && (armor[1].type == 101 || armor[1].type == 957)
            && (armor[2].type == 100 || armor[2].type == 958);
        if (!wearing || !ctx.Critical || runtime.Timer - cPlayer.ShadowArmorEffectTimer < cfg.ShadowArmorInterval)
        {
            return;
        }

        int count = Main.rand.Next(2, 6);
        for (int i = 0; i < count; i++)
        {
            double angle = Main.rand.NextDouble() * Math.PI * 2.0;
            Vector2 vel = new((float)Math.Cos(angle), (float)Math.Sin(angle));
            int slot = runtime.SpawnCustomProjectile(null, ctx.NativePlayer.Center, vel, cfg.ShadowArmorProjId, cfg.ShadowArmorProjDamage, cfg.ShadowArmorProjKnockback, who);
            Main.projectile[slot].scale *= 0.5f;
            runtime.SyncProjectile(slot);
        }

        cPlayer.ShadowArmorEffectTimer = (int)runtime.Timer;
    }

    private static void OnMeteorStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        Item[] armor = ctx.NativePlayer.armor;
        if (armor[0].type != 123 || armor[1].type != 124 || armor[2].type != 125 || !ctx.Critical || !ctx.Npc.CanBeChasedBy(null, false))
        {
            return;
        }

        ctx.NativePlayer.statMana += 3;
        if (runtime.Config.EnableConsumptionMode)
        {
            runtime.HealPlayerMana(ctx.NativePlayer, 5, visible: false);
            if (ctx.Attacker is { IsConnected: true })
            {
                runtime.SendCombatText(ctx.Attacker, "Meteor Mana + 3", new Color(6, 0, 255), ctx.NativePlayer.Center);
            }
        }
        else
        {
            runtime.HealPlayerMana(ctx.NativePlayer, 5);
        }
    }

    private static void OnObsidianStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.ObsidianArmorEffect)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        if (armor[0].type != 3266 || armor[1].type != 3267 || armor[2].type != 3268 || !ctx.Npc.CanBeChasedBy(null, false) || ctx.Npc.SpawnedFromStatue)
        {
            return;
        }

        if (!ctx.Npc.boss && ctx.Npc.rarity <= cfg.ObsidianArmorMaxRarity && ctx.Npc.lifeMax <= 7000
            && (uint)ctx.Npc.whoAmI < (uint)runtime.CNpcs.Length
            && runtime.CNpcs[ctx.Npc.whoAmI] is { } cnpc)
        {
            cnpc.AccOfObsidian.Add(ctx.NativePlayer.name);
        }
    }

    private static void OnNecroStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.NecroArmor)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        int interval = Math.Max(1, cfg.NecroArmorAttackInterval);
        if ((armor[0].type == 151 || armor[0].type == 959) && armor[1].type == 152 && armor[2].type == 153
            && Main.rand.Next(3) == 0 && runtime.Timer % interval == 0)
        {
            Vector2 origin = ctx.NativePlayer.Center + (Vector2.One.RotatedByRandom(Math.PI) * 0.1f * Main.rand.Next(0, 500));
            Vector2 vel = (ctx.Npc.Center + new Vector2(0f, -10f) - origin) * 0.02f;
            int slot = runtime.SpawnCustomProjectile(null, origin, vel, cfg.NecroArmorAttackProjId, cfg.NecroArmorAttackProjDamage, cfg.NecroArmorAttackProjKnockback, ctx.NativePlayer.whoAmI);
            runtime.SyncProjectile(slot);
        }
    }

    private static void OnSpiderStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        Item[] armor = ctx.NativePlayer.armor;
        if (armor[0].type == 2370 && armor[1].type == 2371 && armor[2].type == 2372)
        {
            ctx.Npc.AddBuff(cfg.SpiderArmorDebuff1Id, cfg.SpiderArmorDebuff1Duration, false);
            ctx.Npc.AddBuff(cfg.SpiderArmorDebuff2Id, cfg.SpiderArmorDebuff2Duration, false);
        }
    }

    private static void OnHallowedStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        int who = ctx.NativePlayer.whoAmI;
        if (ctx.KnockBack == 1.14514f
            || ctx.NativePlayer.ownedProjectileCounts[cfg.HallowedArmorProjId1] + ctx.NativePlayer.ownedProjectileCounts[cfg.HallowedArmorProjId2] >= 75)
        {
            return;
        }

        int interval = Math.Max(1, cfg.HallowedArmorInterval);
        if (!IsHallowedSet(ctx.NativePlayer.armor) || runtime.Timer % interval != 0)
        {
            return;
        }

        if ((uint)who >= (uint)runtime.CPlayers.Length || runtime.CPlayers[who] is not { } cPlayer)
        {
            return;
        }

        int damage = (int)(ctx.Damage * cfg.HallowedArmorDamageRatio);
        double angle = Main.rand.NextDouble() * Math.PI * 2.0;
        Vector2 origin = ctx.Npc.Center + (new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * 300f);
        float speed = cPlayer.HallowedArmorState ? 20f : 18f;
        int projId = cPlayer.HallowedArmorState ? cfg.HallowedArmorProjId1 : cfg.HallowedArmorProjId2;
        Vector2 vel = (ctx.Npc.Center - origin).SafeNormalize(Vector2.Zero) * speed;
        int slot = runtime.SpawnCustomProjectile(null, origin, vel, projId, damage, 1.14514f, who);
        runtime.SyncProjectile(slot);
    }

    private static void OnBeetleStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        Item[] armor = ctx.NativePlayer.armor;
        bool wearing = armor[0].type == 2199 && (armor[1].type == 2200 || armor[1].type == 2201) && armor[2].type == 2202;
        int interval = Math.Max(1, cfg.BeetleArmorAttackInterval);
        if (!wearing || ctx.KnockBack == 20.114f || runtime.Timer % interval != 0)
        {
            return;
        }

        bool hasPaladinShield = false;
        for (int i = 3; i < 10; i++)
        {
            if (armor[i].type is 938 or 3998 or 3997)
            {
                hasPaladinShield = true;
                break;
            }
        }

        double angle = Main.rand.NextDouble() * Math.PI * 2.0;
        Vector2 origin = ctx.Npc.Center + (new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * 250f);
        Vector2 vel = (ctx.Npc.Center - origin).SafeNormalize(Vector2.Zero) * 20f;
        int damage = hasPaladinShield ? (int)(ctx.Damage * cfg.BeetleArmorPaladinMultiplier) : (int)(ctx.Damage * 0.45f);
        int slot = runtime.SpawnCustomProjectile(Projectile.GetNoneSource(), origin, vel, cfg.BeetleArmorProjId, damage, 20.114f, ctx.NativePlayer.whoAmI);
        runtime.SyncProjectile(slot);
    }

    private static void OnShroomiteStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        int interval = Math.Max(1, cfg.ShroomiteArmorInterval);
        if (!cfg.ShroomiteArmorEffect || runtime.Timer % interval != 0)
        {
            return;
        }

        int projId = cfg.ShroomiteArmorProjId;
        if (ctx.NativePlayer.ownedProjectileCounts[projId] >= 100 || ctx.KnockBack == cfg.ShroomiteArmorKnockback)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        if (armor[0].type is not (1546 or 1547 or 1548) || armor[1].type != 1549 || armor[2].type != 1550)
        {
            return;
        }

        int count = Main.rand.Next(1, 4);
        int damage = (int)(ctx.Damage * cfg.ShroomiteArmorDamageMultiplier);
        for (int i = 0; i < count; i++)
        {
            double angle = (Math.PI * 2.0 / count * i) + (Main.time % 3.14);
            Vector2 offset = Vector2.UnitY.RotatedBy(angle) * 70f;
            int slot = runtime.SpawnCustomProjectile(null, ctx.Npc.Center + offset, Vector2.Zero, projId, damage, cfg.ShroomiteArmorKnockback, ctx.NativePlayer.whoAmI);
            runtime.SyncProjectile(slot);
        }
    }

    private static void OnNecroHurt(ChallengerRuntime runtime, PlayerHurtContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.NecroArmor)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        int interval = Math.Max(1, cfg.NecroArmorHurtInterval);
        if ((armor[0].type == 151 || armor[0].type == 959) && armor[1].type == 152 && armor[2].type == 153 && runtime.Timer % interval == 0)
        {
            for (int i = 0; i < 8; i++)
            {
                Vector2 vel = Vector2.UnitY.RotatedBy((Math.PI / 4.0 * i) + (Math.PI / 8.0)) * 4f;
                int slot = runtime.SpawnCustomProjectile(null, ctx.NativePlayer.Center, vel, cfg.NecroArmorHurtProjId, cfg.NecroArmorHurtProjDamage, cfg.NecroArmorHurtProjKnockback, ctx.Player.Index);
                runtime.SyncProjectile(slot);
            }
        }
    }

    private static void OnNinjaHurt(ChallengerRuntime runtime, PlayerHurtContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.NinjaArmorEffect)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        bool wearing = armor[0].type == 256 && armor[1].type == 257 && armor[2].type == 258;
        bool dodged = cfg.NinjaArmorDodgeDivisor <= 0 || Main.rand.Next(cfg.NinjaArmorDodgeDivisor) == 0;
        if (!wearing || !dodged)
        {
            return;
        }

        int slot = runtime.SpawnCustomProjectile(null, ctx.NativePlayer.Center, -Vector2.UnitY, cfg.NinjaArmorProjId, cfg.NinjaArmorProjDamage, cfg.NinjaArmorProjKnockback, ctx.Player.Index);
        runtime.SyncProjectile(slot);
        runtime.SendNetMessage((int)PacketId.PlayerDodge, number: ctx.Player.Index, number2: 1f);
        runtime.SyncPlayerHp(ctx.Player.Index);
        runtime.SendCombatNumber(ctx.Damage, Color.Green, ctx.NativePlayer.Center);
        if (cfg.EnableConsumptionMode)
        {
            Vector2 offset = new(Main.rand.Next(-60, 61), Main.rand.Next(61));
            runtime.SendCombatText("Dodged! Health preserved!", Color.White, ctx.NativePlayer.Center + offset);
        }
    }

    private static void OnCrystalAssassinHurt(ChallengerRuntime runtime, PlayerHurtContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.CrystalAssassinArmorEffect)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        if (armor[0].type == 4982 && armor[1].type == 4983 && armor[2].type == 4984)
        {
            SpawnCrystalShardRing(runtime, ctx.NativePlayer, cfg.CrystalAssassinHurtProjId);
        }
    }

    private static void OnBeetleHurt(ChallengerRuntime runtime, PlayerHurtContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        Item[] armor = ctx.NativePlayer.armor;
        int interval = Math.Max(1, cfg.BeetleArmorHealInterval);
        if (armor[0].type == 2199 && (armor[1].type == 2200 || armor[1].type == 2201) && armor[2].type == 2202 && runtime.Timer % interval == 0)
        {
            int healPool = (int)(ctx.Damage * cfg.BeetleArmorHealRatio);
            BeetleHeal.NewCProjectile(runtime, ctx.NativePlayer.Center, Vector2.Zero, ctx.Player.Index, [healPool, 0f], 0);
        }
    }

    private static bool IsCustomProjActive(ChallengerRuntime runtime, int slot) =>
        (uint)slot < (uint)runtime.CProjs.Length && runtime.CProjs[slot] is { IsActive: true };
}
