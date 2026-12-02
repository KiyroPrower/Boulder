using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.EventLab;

/// <summary>
/// Real-engine validation suite for the Boulder API 2.0 Challenger Werewolf Dash plugin.
/// Verifies telegraph CombatText (packet 119), explosive lunge velocity &amp; distance, SyncNPC (packet 23),
/// Windup counter-hit/stagger (1.25x), mid-dash poise (0.85x), and vanilla restoration after unload.
/// </summary>
public sealed partial class LabPlugin
{
    private async Task RunWerewolfSuiteAsync()
    {
        const string name = "WerewolfDash";
        bool joined = await JoinBots();
        Record(name, "clients joined", joined);
        if (!joined)
        {
            return;
        }

        (_ox, _oy) = await Game(() => (Main.spawnTileX + 25, Main.spawnTileY - 50));
        await ResetArea();

        // Shorten initial spawn cooldown via plugin config and reload cleanly.
        WriteConfig("boulder.challenger.werewolfdash", """
            {
              "Enabled": true,
              "InitialSpawnCooldownTicks": 5,
              "WindupTicks": 20,
              "FrenzyWindupTicks": 16,
              "DashDurationTicks": 18,
              "RecoveryTicks": 10,
              "CooldownTicks": 120,
              "DashSpeed": 13.5,
              "FrenzyDashSpeed": 15.5,
              "WindupCounterMultiplier": 1.25,
              "StaggerDamageThreshold": 60,
              "MidDashDamageTakenMultiplier": 0.85,
              "ShowCombatTextTelegraph": true,
              "RequireLineOfSight": true
            }
            """);
        await Reload("boulder.challenger.werewolfdash");

        async Task<(int Index, byte Gen)> SpawnArenaWerewolf(bool fullMoon = false)
        {
            await ClearHostiles();
            return await Game(() =>
            {
                Main.dayTime = false;
                Main.time = 1000;
                Main.moonPhase = fullMoon ? 0 : 4;
                Main.bloodMoon = false;
                PlayerA.position = new Vector2((_ox + 26) * 16, (_oy + 10) * 16 - PlayerA.height);
                PlayerA.dead = false;
                PlayerA.statLife = PlayerA.statLifeMax2 = 400;
                PlayerB.position = new Vector2((_ox - 400) * 16, PlayerA.position.Y);

                int idx = NPC.NewNPC(new EntitySource_WorldEvent(), (_ox + 4) * 16, (_oy + 10) * 16 - 42, NPCID.Werewolf);
                NPC npc = Main.npc[idx];
                npc.life = npc.lifeMax = 10000;
                npc.defense = 0;
                npc.target = PlayerA.whoAmI;
                return (idx, (byte)npc.generation);
            });
        }

        // 1. Real dash lunge: telegraph CombatText (119), high dash velocity (>= 12 px/tick), SyncNPC (23)
        (int wolf1, _) = await SpawnArenaWerewolf(fullMoon: false);
        _a.Forget();
        float peakVx = 0f;
        float startX = await Game(() => Main.npc[wolf1].position.X);
        for (int step = 0; step < 30; step++)
        {
            await Settle(2);
            float vx = await Game(() => Main.npc[wolf1].velocity.X);
            if (vx > peakVx)
            {
                peakVx = vx;
            }
        }

        float travelled = await Game(() => Main.npc[wolf1].position.X) - startX;
        bool gotTelegraph = _a.Got(119);
        bool gotNpcSync = _a.Got(23, p => p.Length > 0 && p[0] == wolf1);
        string statusAfterDash = await Command("wdash status");
        Record(name, "werewolf sends telegraph combat text and SyncNPC to client", gotTelegraph && gotNpcSync,
            $"telegraph119={gotTelegraph} sync23={gotNpcSync}");
        Record(name, "werewolf launches high-speed dash toward player", peakVx >= 12.0f && travelled >= 140f,
            $"peakVx={peakVx:0.00} (vanilla ~3.0) travelled={travelled:0}px");

        // 2. Real Lunar Frenzy (Full Moon = phase 0): faster lunge speed (>= 14.5 px/tick)
        (int wolfFrenzy, _) = await SpawnArenaWerewolf(fullMoon: true);
        float frenzyPeakVx = 0f;
        for (int step = 0; step < 26; step++)
        {
            await Settle(2);
            float vx = await Game(() => Main.npc[wolfFrenzy].velocity.X);
            if (vx > frenzyPeakVx)
            {
                frenzyPeakVx = vx;
            }
        }

        Record(name, "full moon triggers faster Lunar Frenzy dash", frenzyPeakVx >= 14.5f,
            $"frenzyPeakVx={frenzyPeakVx:0.00} (config 15.5)");

        // 3. Real Windup counter-hit (1.25x) + Counter Stagger cancels dash
        (int wolfStagger, byte genStagger) = await SpawnArenaWerewolf(fullMoon: false);
        _a.Forget();
        // Wait until Windup begins (InitialSpawnCooldownTicks=5, WindupTicks=20 -> tick ~10 is firmly inside Windup)
        await Settle(10);
        bool sawWindupTelegraph = _a.Got(119);
        _a.Send(28, w =>
        {
            w.Write((byte)wolfStagger);
            w.Write(genStagger);
            w.Write((short)80);
            w.Write(0f);
            w.Write((byte)2);
            w.Write((byte)0);
        });
        await Settle(6);
        int counterDealt = await Game(() => 10000 - Main.npc[wolfStagger].life);
        string statusAfterStagger = await Command("wdash status");
        Record(name, "heavy hit during Windup deals 1.25x counter damage and staggers dash",
            sawWindupTelegraph && counterDealt == 100 && statusAfterStagger.Contains("Staggers=1"),
            $"telegraph={sawWindupTelegraph} dealt={counterDealt} (expected 100) status={statusAfterStagger}");

        // 4. Real mid-dash poise (0.85x damage taken while dashing)
        (int wolfPoise, byte genPoise) = await SpawnArenaWerewolf(fullMoon: false);
        bool hitMidDash = false;
        for (int step = 0; step < 25; step++)
        {
            await Settle(2);
            float vx = await Game(() => Main.npc[wolfPoise].velocity.X);
            if (vx >= 11.0f)
            {
                _a.Send(28, w =>
                {
                    w.Write((byte)wolfPoise);
                    w.Write(genPoise);
                    w.Write((short)100);
                    w.Write(0f);
                    w.Write((byte)2);
                    w.Write((byte)0);
                });
                hitMidDash = true;
                break;
            }
        }

        await Settle(10);
        int poiseDealt = await Game(() => 10000 - Main.npc[wolfPoise].life);
        Record(name, "striking a mid-dash werewolf applies 0.85x poise reduction", hitMidDash && poiseDealt == 85,
            $"hitMidDash={hitMidDash} dealt={poiseDealt} (expected 85)");

        // 5. Unload restores vanilla Werewolf behavior (no dash surge, no telegraph)
        bool unloaded = await Unload("boulder.challenger.werewolfdash");
        (int wolfVanilla, _) = await SpawnArenaWerewolf(fullMoon: false);
        _a.Forget();
        float vanillaPeakVx = 0f;
        for (int step = 0; step < 30; step++)
        {
            await Settle(2);
            float vx = await Game(() => Main.npc[wolfVanilla].velocity.X);
            if (vx > vanillaPeakVx)
            {
                vanillaPeakVx = vx;
            }
        }

        bool vanillaTelegraph = _a.Got(119);
        Record(name, "unloading restores vanilla werewolf speed and removes telegraph",
            unloaded && vanillaPeakVx < 6.0f && !vanillaTelegraph,
            $"unloaded={unloaded} vanillaPeakVx={vanillaPeakVx:0.00} telegraph={vanillaTelegraph} statusBeforeUnload={statusAfterDash}");

        await ClearHostiles();
        _a.Dispose();
        _b.Dispose();
    }
}
