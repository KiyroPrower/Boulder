using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.Handlers;

internal static class HardmodeGearHandler
{
    private const float SentinelKnockback = 11.4514f;

    public static bool IsSolarSet(Item[] armor) =>
        armor[0].type == ItemID.SolarFlareHelmet
        && armor[1].type == ItemID.SolarFlareBreastplate
        && armor[2].type == ItemID.SolarFlareLeggings;

    public static bool IsVortexSet(Item[] armor) =>
        armor[0].type == ItemID.VortexHelmet
        && armor[1].type == ItemID.VortexBreastplate
        && armor[2].type == ItemID.VortexLeggings;

    public static bool IsNebulaSet(Item[] armor) =>
        armor[0].type == ItemID.NebulaHelmet
        && armor[1].type == ItemID.NebulaBreastplate
        && armor[2].type == ItemID.NebulaLeggings;

    public static bool IsStardustSet(Item[] armor) =>
        armor[0].type == ItemID.StardustHelmet
        && armor[1].type == ItemID.StardustBreastplate
        && armor[2].type == ItemID.StardustLeggings;

    public static bool HasAccessory(Item[] armor, int itemId)
    {
        for (int i = 3; i < 10; i++)
        {
            if (armor[i].type == itemId)
            {
                return true;
            }
        }

        return false;
    }

    public static void UpdatePlayer(ChallengerRuntime runtime, IBoulderPlayer boulderPlayer, Player player, CPlayer cPlayer)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.EnableHardmodeGearBonuses)
        {
            RemoveLunarStatBonuses(runtime, player, cPlayer, cfg);
            return;
        }

        Item[] armor = player.armor;
        UpdateSolarBonus(runtime, boulderPlayer, player, cPlayer, cfg, IsSolarSet(armor));
        UpdateNebulaBonus(runtime, player, cPlayer, cfg, IsNebulaSet(armor));
        UpdateStardustBonus(runtime, player, cPlayer, cfg, IsStardustSet(armor));
        UpdateHardmodeAccessories(runtime, boulderPlayer, player, armor);
    }

    private static void UpdateSolarBonus(
        ChallengerRuntime runtime,
        IBoulderPlayer boulderPlayer,
        Player player,
        CPlayer cPlayer,
        ChallengerConfig cfg,
        bool wearing)
    {
        if (wearing && !cPlayer.SolarArmorEffectLife)
        {
            player.statLifeMax += cfg.SolarArmorMaxLife;
            cPlayer.ExtraLife += cfg.SolarArmorMaxLife;
            cPlayer.SolarArmorEffectLife = true;
            runtime.SyncPlayerHp(player.whoAmI);
            if (cfg.EnableConsumptionMode)
            {
                runtime.SendCombatText($"Solar Vitality +{cfg.SolarArmorMaxLife} Max HP", new Color(255, 140, 40), player.Center);
            }
        }
        else if (!wearing && cPlayer.SolarArmorEffectLife)
        {
            player.statLifeMax -= cfg.SolarArmorMaxLife;
            cPlayer.ExtraLife -= cfg.SolarArmorMaxLife;
            cPlayer.SolarArmorEffectLife = false;
            runtime.SyncPlayerHp(player.whoAmI);
        }

        if (wearing && runtime.Timer % 120 == 0)
        {
            boulderPlayer.AddBuff(BuffID.Inferno, 180);
        }
    }

    private static void UpdateNebulaBonus(
        ChallengerRuntime runtime,
        Player player,
        CPlayer cPlayer,
        ChallengerConfig cfg,
        bool wearing)
    {
        if (wearing && !cPlayer.NebulaArmorEffectMana)
        {
            player.statManaMax += cfg.NebulaArmorMaxMana;
            cPlayer.ExtraMana += cfg.NebulaArmorMaxMana;
            cPlayer.NebulaArmorEffectMana = true;
            runtime.SyncPlayerMana(player.whoAmI);
            if (cfg.EnableConsumptionMode)
            {
                runtime.SendCombatText($"Nebula Resonance +{cfg.NebulaArmorMaxMana} Max Mana", new Color(220, 90, 255), player.Center);
            }
        }
        else if (!wearing && cPlayer.NebulaArmorEffectMana)
        {
            player.statManaMax -= cfg.NebulaArmorMaxMana;
            cPlayer.ExtraMana -= cfg.NebulaArmorMaxMana;
            cPlayer.NebulaArmorEffectMana = false;
            runtime.SyncPlayerMana(player.whoAmI);
        }
    }

    private static void UpdateStardustBonus(
        ChallengerRuntime runtime,
        Player player,
        CPlayer cPlayer,
        ChallengerConfig cfg,
        bool wearing)
    {
        if (wearing && !cPlayer.StardustArmorEffectLife)
        {
            player.statLifeMax += cfg.StardustArmorMaxLife;
            cPlayer.ExtraLife += cfg.StardustArmorMaxLife;
            cPlayer.StardustArmorEffectLife = true;
            runtime.SyncPlayerHp(player.whoAmI);
            if (cfg.EnableConsumptionMode)
            {
                runtime.SendCombatText($"Stardust Ward +{cfg.StardustArmorMaxLife} Max HP", new Color(80, 220, 255), player.Center);
            }
        }
        else if (!wearing && cPlayer.StardustArmorEffectLife)
        {
            player.statLifeMax -= cfg.StardustArmorMaxLife;
            cPlayer.ExtraLife -= cfg.StardustArmorMaxLife;
            cPlayer.StardustArmorEffectLife = false;
            runtime.SyncPlayerHp(player.whoAmI);
        }
    }

    private static void UpdateHardmodeAccessories(ChallengerRuntime runtime, IBoulderPlayer boulderPlayer, Player player, Item[] armor)
    {
        if (runtime.Timer % 180 != 0)
        {
            return;
        }

        if (HasAccessory(armor, ItemID.SporeSac) && runtime.NearestHostileNpc(player.Center, 360000f) is not null)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector2 vel = Vector2.UnitX.RotatedBy((Math.PI * 0.5 * i) + (Main.rand.NextDouble() * 0.4)) * 3.5f;
                int slot = runtime.SpawnCustomProjectile(null, player.Center, vel, ProjectileID.SporeGas, 70, SentinelKnockback, player.whoAmI);
                runtime.SyncProjectile(slot);
            }
        }

        if (HasAccessory(armor, ItemID.AnkhShield))
        {
            boulderPlayer.AddBuff(BuffID.Endurance, 240);
            boulderPlayer.AddBuff(BuffID.Warmth, 240);
        }
    }

    public static void OnNpcStrike(ChallengerRuntime runtime, NpcStrikeContext ctx)
    {
        if (!runtime.Config.EnableHardmodeGearBonuses || !ctx.Npc.CanBeChasedBy())
        {
            return;
        }

        if (MathF.Abs(ctx.KnockBack - SentinelKnockback) < 0.001f)
        {
            return;
        }

        int who = ctx.NativePlayer.whoAmI;
        if ((uint)who >= (uint)runtime.CPlayers.Length || runtime.CPlayers[who] is not { IsActive: true } cPlayer)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        if (HasAccessory(armor, ItemID.SporeSac))
        {
            ctx.Npc.AddBuff(BuffID.Venom, 180, false);
        }

        if (runtime.Timer - cPlayer.LunarPassiveTimer < 90)
        {
            return;
        }

        if (TryTriggerLunarOnHitProc(runtime, ctx, armor, who))
        {
            cPlayer.LunarPassiveTimer = runtime.Timer;
        }
    }

    private static bool TryTriggerLunarOnHitProc(ChallengerRuntime runtime, NpcStrikeContext ctx, Item[] armor, int who)
    {
        if (IsSolarSet(armor) && ctx.NativePlayer.ownedProjectileCounts[ProjectileID.Daybreak] < 16)
        {
            Vector2 offset = Vector2.UnitX.RotatedByRandom(Math.PI * 2.0) * 220f;
            Vector2 spawnPos = ctx.Npc.Center + offset;
            Vector2 vel = (ctx.Npc.Center - spawnPos).SafeNormalize(Vector2.UnitX) * 20f;
            int idx = runtime.SpawnCustomProjectile(null, spawnPos, vel, ProjectileID.Daybreak, Math.Max(90, (int)(ctx.Damage * 0.65f)), SentinelKnockback, who);
            runtime.SyncProjectile(idx);
            int blast = runtime.SpawnCustomProjectile(null, ctx.Npc.Center, Vector2.Zero, ProjectileID.SolarWhipSwordExplosion, Math.Max(70, (int)(ctx.Damage * 0.45f)), SentinelKnockback, who);
            runtime.SyncProjectile(blast);
            return true;
        }

        if (IsVortexSet(armor) && ctx.NativePlayer.ownedProjectileCounts[ProjectileID.VortexBeaterRocket] < 18)
        {
            Vector2 dir = (ctx.Npc.Center - ctx.NativePlayer.Center).SafeNormalize(Vector2.UnitX);
            for (int i = 0; i < 2; i++)
            {
                Vector2 vel = dir.RotatedBy(i == 0 ? -0.18 : 0.18) * 16f;
                int idx = runtime.SpawnCustomProjectile(null, ctx.NativePlayer.Center, vel, ProjectileID.VortexBeaterRocket, Math.Max(80, (int)(ctx.Damage * 0.55f)), SentinelKnockback, who);
                runtime.SyncProjectile(idx);
            }

            return true;
        }

        if (IsNebulaSet(armor) && ctx.Critical && ctx.NativePlayer.ownedProjectileCounts[ProjectileID.NebulaBlaze1] < 18)
        {
            runtime.HealPlayerMana(ctx.NativePlayer, 8, visible: false);
            Vector2 dir = (ctx.Npc.Center - ctx.NativePlayer.Center).SafeNormalize(Vector2.UnitX);
            int idx = runtime.SpawnCustomProjectile(null, ctx.NativePlayer.Center, dir * 18f, ProjectileID.NebulaBlaze1, Math.Max(85, (int)(ctx.Damage * 0.6f)), SentinelKnockback, who);
            runtime.SyncProjectile(idx);
            return true;
        }

        if (IsStardustSet(armor) && ctx.NativePlayer.ownedProjectileCounts[ProjectileID.StardustCellMinionShot] < 20)
        {
            for (int i = 0; i < 2; i++)
            {
                Vector2 spawnPos = ctx.Npc.Center + (Vector2.UnitX.RotatedByRandom(Math.PI * 2.0) * 160f);
                Vector2 vel = (ctx.Npc.Center - spawnPos).SafeNormalize(Vector2.UnitX) * 18f;
                int idx = runtime.SpawnCustomProjectile(null, spawnPos, vel, ProjectileID.StardustCellMinionShot, Math.Max(75, (int)(ctx.Damage * 0.5f)), SentinelKnockback, who);
                runtime.SyncProjectile(idx);
            }

            return true;
        }

        return false;
    }

    public static void OnPlayerDamaged(ChallengerRuntime runtime, PlayerHurtContext ctx)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.EnableHardmodeGearBonuses || ctx.IsPvp || !ctx.Player.IsConnected)
        {
            return;
        }

        int who = ctx.Player.Index;
        if ((uint)who >= (uint)runtime.CPlayers.Length || runtime.CPlayers[who] is not { IsActive: true } cPlayer)
        {
            return;
        }

        Item[] armor = ctx.NativePlayer.armor;
        TryTriggerShinyStoneAegis(runtime, ctx, cPlayer, cfg, armor);
        TryTriggerAnkhRetaliation(runtime, ctx, cPlayer, cfg, armor, who);
    }

    private static void TryTriggerShinyStoneAegis(
        ChallengerRuntime runtime,
        PlayerHurtContext ctx,
        CPlayer cPlayer,
        ChallengerConfig cfg,
        Item[] armor)
    {
        if (ctx.Damage < 40 || !HasAccessory(armor, ItemID.ShinyStone))
        {
            return;
        }

        long cd = Math.Max(1, cfg.ShinyStoneCooldownSeconds) * 60L;
        if (runtime.Timer - cPlayer.ShinyStoneTimer < cd)
        {
            return;
        }

        runtime.HealPlayer(ctx.NativePlayer, cfg.ShinyStoneHealAmount);
        ctx.Player.AddBuff(BuffID.Ironskin, 480);
        ctx.Player.AddBuff(BuffID.Endurance, 480);
        ctx.Player.AddBuff(BuffID.Regeneration, 480);
        runtime.SendCombatText(ctx.Player, $"Golem's Aegis! (+{cfg.ShinyStoneHealAmount} HP)", new Color(255, 215, 90), ctx.NativePlayer.Center + new Vector2(0f, -24f));
        cPlayer.ShinyStoneTimer = runtime.Timer;
    }

    private static void TryTriggerAnkhRetaliation(
        ChallengerRuntime runtime,
        PlayerHurtContext ctx,
        CPlayer cPlayer,
        ChallengerConfig cfg,
        Item[] armor,
        int who)
    {
        if (!HasAccessory(armor, ItemID.AnkhShield))
        {
            return;
        }

        long cd = Math.Max(1, cfg.AnkhShieldCooldownSeconds) * 60L;
        if (runtime.Timer - cPlayer.AnkhShieldTimer < cd)
        {
            return;
        }

        NPC? target = runtime.NearestHostileNpc(ctx.NativePlayer.Center, 420000f);
        if (target is null)
        {
            return;
        }

        for (int i = 0; i < 3; i++)
        {
            Vector2 spawnPos = target.Center + new Vector2(Main.rand.Next(-120, 121), -420f);
            Vector2 vel = (target.Center - spawnPos).SafeNormalize(Vector2.UnitY) * 20f;
            int idx = runtime.SpawnCustomProjectile(null, spawnPos, vel, ProjectileID.StarWrath, 95, SentinelKnockback, who);
            runtime.SyncProjectile(idx);
        }

        cPlayer.AnkhShieldTimer = runtime.Timer;
    }

    public static bool TryTriggerActiveSkill(ChallengerRuntime runtime, IBoulderPlayer boulderPlayer)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.EnableHardmodeGearBonuses || (uint)boulderPlayer.Index >= (uint)Main.player.Length)
        {
            return false;
        }

        if (runtime.CPlayers[boulderPlayer.Index] is not { IsActive: true } cPlayer)
        {
            return false;
        }

        Player player = Main.player[boulderPlayer.Index];
        Item[] armor = player.armor;

        if (IsSolarSet(armor)) return TriggerSolarNova(runtime, boulderPlayer, player, cPlayer, cfg);
        if (IsVortexSet(armor)) return TriggerOrbitalPrecision(runtime, boulderPlayer, player, cPlayer, cfg);
        if (IsNebulaSet(armor)) return TriggerAstralSurge(runtime, boulderPlayer, player, cPlayer, cfg);
        if (IsStardustSet(armor)) return TriggerCelestialGuard(runtime, boulderPlayer, player, cPlayer, cfg);
        if (HasAccessory(armor, ItemID.EmpressFlightBooster)) return TriggerPrismaticBurst(runtime, boulderPlayer, player, cPlayer, cfg);

        return false;
    }

    private static bool TriggerSolarNova(ChallengerRuntime runtime, IBoulderPlayer bp, Player player, CPlayer cp, ChallengerConfig cfg)
    {
        long cd = Math.Max(1, cfg.SolarSkillCooldownSeconds) * 60L;
        if (!CheckCooldown(bp, "Solar Nova", runtime.Timer, cp.LunarActiveSkillTimer, cd))
        {
            return true;
        }

        for (int i = 0; i < 10; i++)
        {
            Vector2 vel = Vector2.UnitX.RotatedBy(Math.PI * 2.0 / 10.0 * i) * 18f;
            int idx = runtime.SpawnCustomProjectile(null, player.Center, vel, ProjectileID.Daybreak, 160, SentinelKnockback, player.whoAmI);
            runtime.SyncProjectile(idx);
        }

        bp.AddBuff(BuffID.Endurance, 480);
        bp.AddBuff(BuffID.Wrath, 480);
        runtime.SendCombatText("SOLAR NOVA!", new Color(255, 120, 20), player.Center + new Vector2(0f, -24f));
        bp.SendSuccess("[Challenger] Solar Nova unleashed! (+8s Endurance & Wrath)");
        cp.LunarActiveSkillTimer = runtime.Timer;
        return true;
    }

    private static bool TriggerOrbitalPrecision(ChallengerRuntime runtime, IBoulderPlayer bp, Player player, CPlayer cp, ChallengerConfig cfg)
    {
        long cd = Math.Max(1, cfg.VortexSkillCooldownSeconds) * 60L;
        if (!CheckCooldown(bp, "Orbital Precision", runtime.Timer, cp.LunarActiveSkillTimer, cd))
        {
            return true;
        }

        NPC[] targets = runtime.NearAllHostileNpcs(player.Center, 640000f);
        int struck = 0;
        foreach (NPC npc in targets)
        {
            if (struck >= 5)
            {
                break;
            }

            Vector2 spawnPos = npc.Center + new Vector2(Main.rand.Next(-60, 61), -380f);
            Vector2 vel = (npc.Center - spawnPos).SafeNormalize(Vector2.UnitY) * 24f;
            int idx = runtime.SpawnCustomProjectile(null, spawnPos, vel, ProjectileID.VortexBeaterRocket, 175, SentinelKnockback, player.whoAmI);
            runtime.SyncProjectile(idx);
            struck++;
        }

        bp.AddBuff(BuffID.Rage, 480);
        bp.AddBuff(BuffID.Swiftness, 480);
        runtime.SendCombatText("ORBITAL PRECISION!", new Color(0, 235, 195), player.Center + new Vector2(0f, -24f));
        bp.SendSuccess($"[Challenger] Orbital Precision locked onto {struck} target(s)! (+8s Rage & Swiftness)");
        cp.LunarActiveSkillTimer = runtime.Timer;
        return true;
    }

    private static bool TriggerAstralSurge(ChallengerRuntime runtime, IBoulderPlayer bp, Player player, CPlayer cp, ChallengerConfig cfg)
    {
        long cd = Math.Max(1, cfg.NebulaSkillCooldownSeconds) * 60L;
        if (!CheckCooldown(bp, "Astral Surge", runtime.Timer, cp.LunarActiveSkillTimer, cd))
        {
            return true;
        }

        runtime.HealPlayerMana(player, 100);
        NPC? target = runtime.NearestHostileNpc(player.Center, 640000f);
        Vector2 baseDir = target is not null
            ? (target.Center - player.Center).SafeNormalize(Vector2.UnitX)
            : Vector2.UnitX * player.direction;

        for (int i = -1; i <= 2; i++)
        {
            Vector2 vel = baseDir.RotatedBy(i * 0.14) * 19f;
            int idx = runtime.SpawnCustomProjectile(null, player.Center, vel, ProjectileID.NebulaBlaze2, 165, SentinelKnockback, player.whoAmI);
            runtime.SyncProjectile(idx);
        }

        runtime.SendCombatText("ASTRAL SURGE!", new Color(235, 95, 255), player.Center + new Vector2(0f, -24f));
        bp.SendSuccess("[Challenger] Astral Surge restored 100 Mana and launched Nebula Blaze barrage!");
        cp.LunarActiveSkillTimer = runtime.Timer;
        return true;
    }

    private static bool TriggerCelestialGuard(ChallengerRuntime runtime, IBoulderPlayer bp, Player player, CPlayer cp, ChallengerConfig cfg)
    {
        long cd = Math.Max(1, cfg.StardustSkillCooldownSeconds) * 60L;
        if (!CheckCooldown(bp, "Celestial Guard", runtime.Timer, cp.LunarActiveSkillTimer, cd))
        {
            return true;
        }

        for (int i = 0; i < 8; i++)
        {
            Vector2 vel = Vector2.UnitX.RotatedBy(Math.PI * 2.0 / 8.0 * i) * 16f;
            int idx = runtime.SpawnCustomProjectile(null, player.Center, vel, ProjectileID.StardustCellMinionShot, 145, SentinelKnockback, player.whoAmI);
            runtime.SyncProjectile(idx);
        }

        int healed = 0;
        foreach (IBoulderPlayer ally in runtime.Server.OnlinePlayers)
        {
            if (!ally.IsConnected || ally.IsDead || (uint)ally.Index >= (uint)Main.player.Length)
            {
                continue;
            }

            Player nativeAlly = Main.player[ally.Index];
            if (nativeAlly.active && !nativeAlly.dead && (nativeAlly.Center - player.Center).LengthSquared() <= 313600f)
            {
                runtime.HealPlayer(nativeAlly, 40);
                healed++;
            }
        }

        runtime.SendCombatText("CELESTIAL GUARD!", new Color(80, 225, 255), player.Center + new Vector2(0f, -24f));
        bp.SendSuccess($"[Challenger] Celestial Guard launched a stardust ring and healed {healed} player(s) (+40 HP)!");
        cp.LunarActiveSkillTimer = runtime.Timer;
        return true;
    }

    private static bool TriggerPrismaticBurst(ChallengerRuntime runtime, IBoulderPlayer bp, Player player, CPlayer cp, ChallengerConfig cfg)
    {
        long cd = Math.Max(1, cfg.SoaringInsigniaCooldownSeconds) * 60L;
        if (!CheckCooldown(bp, "Prismatic Burst", runtime.Timer, cp.SoaringInsigniaTimer, cd))
        {
            return true;
        }

        for (int i = 0; i < 8; i++)
        {
            Vector2 vel = Vector2.UnitX.RotatedBy(Math.PI * 2.0 / 8.0 * i) * 15f;
            int idx = runtime.SpawnCustomProjectile(null, player.Center, vel, ProjectileID.FairyQueenMagicItemShot, 125, SentinelKnockback, player.whoAmI);
            runtime.SyncProjectile(idx);
        }

        bp.AddBuff(BuffID.Swiftness, 480);
        bp.AddBuff(BuffID.Featherfall, 480);
        runtime.SendCombatText("PRISMATIC BURST!", new Color(255, 160, 245), player.Center + new Vector2(0f, -24f));
        bp.SendSuccess("[Challenger] Prismatic Burst unleashed! (+8s Swiftness & Featherfall)");
        cp.SoaringInsigniaTimer = runtime.Timer;
        return true;
    }

    public static bool TryDisplayTip(ChallengerRuntime runtime, IBoulderPlayer boulderPlayer, short itemType)
    {
        ChallengerConfig cfg = runtime.Config;
        if (!cfg.EnableHardmodeGearBonuses || (uint)boulderPlayer.Index >= (uint)Main.player.Length)
        {
            return false;
        }

        Vector2 pos = Main.player[boulderPlayer.Index].Center + new Vector2(0f, -24f);
        (string text, Color color)? tip = itemType switch
        {
            ItemID.SolarFlareHelmet or ItemID.SolarFlareBreastplate or ItemID.SolarFlareLeggings =>
                ($"[Solar Flare Set]\nChallenge Mode Bonus: +{cfg.SolarArmorMaxLife} Max HP, permanent Inferno, Daybreak strikes on hit;\ntype '/cf' to unleash Solar Nova ({cfg.SolarSkillCooldownSeconds}s CD)",
                new Color(255, 140, 40)),

            ItemID.VortexHelmet or ItemID.VortexBreastplate or ItemID.VortexLeggings =>
                ($"[Vortex Set]\nChallenge Mode Bonus: Attacks fire homing Vortex micro-rockets;\ntype '/cf' to call Orbital Precision ({cfg.VortexSkillCooldownSeconds}s CD)",
                new Color(0, 235, 195)),

            ItemID.NebulaHelmet or ItemID.NebulaBreastplate or ItemID.NebulaLeggings =>
                ($"[Nebula Set]\nChallenge Mode Bonus: +{cfg.NebulaArmorMaxMana} Max Mana, crits restore mana & launch Nebula Blazes;\ntype '/cf' to trigger Astral Surge ({cfg.NebulaSkillCooldownSeconds}s CD)",
                new Color(235, 95, 255)),

            ItemID.StardustHelmet or ItemID.StardustBreastplate or ItemID.StardustLeggings =>
                ($"[Stardust Set]\nChallenge Mode Bonus: +{cfg.StardustArmorMaxLife} Max HP, attacks summon Stardust Cell bolts;\ntype '/cf' to cast Celestial Guard & heal nearby allies ({cfg.StardustSkillCooldownSeconds}s CD)",
                new Color(80, 225, 255)),

            ItemID.SporeSac =>
                ("[Spore Sac]\nChallenge Mode Bonus: Releases toxic spore novas near enemies and inflicts Acid Venom on hit",
                new Color(140, 235, 90)),

            ItemID.ShinyStone =>
                ($"[Shiny Stone]\nChallenge Mode Bonus: Heavy hits (>=40 dmg) trigger Golem's Aegis (+{cfg.ShinyStoneHealAmount} HP & defensive buffs, {cfg.ShinyStoneCooldownSeconds}s CD)",
                new Color(255, 215, 90)),

            ItemID.EmpressFlightBooster =>
                ($"[Soaring Insignia]\nChallenge Mode Bonus: Type '/cf' to unleash a Prismatic Burst starlight halo ({cfg.SoaringInsigniaCooldownSeconds}s CD)",
                new Color(255, 160, 245)),

            ItemID.AnkhShield =>
                ($"[Ankh Shield]\nChallenge Mode Bonus: Grants Endurance & Warmth; taking damage calls down Star Wrath retaliation ({cfg.AnkhShieldCooldownSeconds}s CD)",
                new Color(255, 240, 140)),

            _ => null
        };

        if (tip is null)
        {
            return false;
        }

        runtime.SendCombatText(boulderPlayer, tip.Value.text, tip.Value.color, pos);
        return true;
    }

    private static void RemoveLunarStatBonuses(ChallengerRuntime runtime, Player player, CPlayer cPlayer, ChallengerConfig cfg)
    {
        if (cPlayer.SolarArmorEffectLife)
        {
            player.statLifeMax -= cfg.SolarArmorMaxLife;
            cPlayer.ExtraLife -= cfg.SolarArmorMaxLife;
            cPlayer.SolarArmorEffectLife = false;
            runtime.SyncPlayerHp(player.whoAmI);
        }

        if (cPlayer.NebulaArmorEffectMana)
        {
            player.statManaMax -= cfg.NebulaArmorMaxMana;
            cPlayer.ExtraMana -= cfg.NebulaArmorMaxMana;
            cPlayer.NebulaArmorEffectMana = false;
            runtime.SyncPlayerMana(player.whoAmI);
        }

        if (cPlayer.StardustArmorEffectLife)
        {
            player.statLifeMax -= cfg.StardustArmorMaxLife;
            cPlayer.ExtraLife -= cfg.StardustArmorMaxLife;
            cPlayer.StardustArmorEffectLife = false;
            runtime.SyncPlayerHp(player.whoAmI);
        }
    }

    private static bool CheckCooldown(IBoulderPlayer player, string skillName, long now, long lastUsed, long cooldownTicks)
    {
        long elapsed = now - lastUsed;
        if (lastUsed > 0 && elapsed < cooldownTicks)
        {
            double remaining = (cooldownTicks - elapsed) / 60.0;
            player.SendInfo($"[Challenger] {skillName} is on cooldown ({remaining:F1}s remaining).");
            return false;
        }

        return true;
    }
}
