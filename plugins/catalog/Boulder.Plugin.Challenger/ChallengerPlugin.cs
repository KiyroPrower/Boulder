using Boulder.Engine.Api;
using Boulder.Plugin.Challenger.CNpcs;
using Boulder.Plugin.Challenger.CNpcs.Hardmode;
using Boulder.Plugin.Challenger.CProjs;
using Boulder.Plugin.Challenger.Handlers;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.Challenger;

public sealed class ChallengerPlugin : BoulderPluginBase
{
    private ChallengerRuntime? _runtime;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.challenger",
        "Challenger",
        new Version(1, 3, 0, 0),
        "zZhi (z枳), XingYeShenHua (星夜神花), YuXue (羽学)",
        "Increases game difficulty with custom Pre-Hardmode & Hardmode Boss AIs, armor/accessory & Lunar gear skills, monster lifesteal, and Hardmode world events.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        IBoulderEngineAccess? engine = context.Services.GetService<IBoulderEngineAccess>();
        ChallengerConfig config = LoadConfigSafe(context);
        _runtime = new ChallengerRuntime(context, engine, config, Metadata.Version);

        if (config.EnableChallenge)
        {
            _runtime.InitializeOnlinePlayers();
        }

        SubscribeEvents(context);
        if (context.PacketService is not null)
        {
            context.PacketService.RegisterFilter(Metadata.Id, _runtime.OnPacketFilter, priority: int.MaxValue);
        }
        else
        {
            context.Logger.LogWarning("[Challenger] IPacketService is unavailable; attacker source detection relies on PlayerHurtEvent fields.");
        }

        context.RegisterCommands(new ChallengerCommands(_runtime, ReloadConfig));

        if (engine is null)
        {
            context.Logger.LogWarning("[Challenger] IBoulderEngineAccess is unavailable (headless mode); engine interactions are inactive.");
        }

        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        if (_runtime is not null)
        {
            _runtime.KillAllCustomProjectiles();
            _runtime.DeactivateAllBosses();
            _runtime.RestoreAllPlayers();
            _runtime = null;
        }

        return ValueTask.CompletedTask;
    }

    private void SubscribeEvents(IPluginContext context)
    {
        context.Subscribe<TileEditEvent>(OnTileEdit);
        context.Subscribe<ServerTickEvent>(OnServerTick);
        context.Subscribe<PlayerHurtEvent>(OnPlayerHurt, EventPriority.Monitor);
        context.Subscribe<ProjectileSpawnEvent>(OnProjectileSpawn);
        context.Subscribe<ProjectileUpdateEvent>(OnProjectileUpdate);
        context.Subscribe<ProjectileKillEvent>(OnProjectileKill);
        context.Subscribe<NpcAiUpdateEvent>(OnNpcAiUpdate);
        context.Subscribe<NpcKilledEvent>(OnNpcKilled);
        context.Subscribe<NpcHurtEvent>(OnNpcHurt, EventPriority.Monitor);
        context.Subscribe<PlayerInventoryUpdateEvent>(OnPlayerInventoryUpdate);
        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
    }

    private void ReloadConfig()
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null)
        {
            return;
        }

        runtime.Config = LoadConfigSafe(runtime.Context);
    }

    private static ChallengerConfig LoadConfigSafe(IPluginContext context)
    {
        try
        {
            ChallengerConfig cfg = context.LoadConfig<ChallengerConfig>();
            context.SaveConfig(cfg);
            return cfg;
        }
        catch (Exception ex)
        {
            context.Logger.LogError(ex, "[Challenger] Failed to load config; using defaults.");
            var fallback = new ChallengerConfig();
            context.SaveConfig(fallback);
            return fallback;
        }
    }

    private void OnTileEdit(TileEditEvent evt)
    {
        if (_runtime is not null)
        {
            VeinMinerHandler.OnTileEdit(_runtime, evt);
        }
    }

    private void OnPlayerJoined(PlayerJoinedEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null || (uint)evt.Player.Index >= (uint)runtime.CPlayers.Length)
        {
            return;
        }

        if (runtime.CPlayers[evt.Player.Index] is not { IsActive: true })
        {
            runtime.CPlayers[evt.Player.Index] = new CPlayer(evt.Player, tips: true);
        }

        if (runtime.Config.EnableChallenge)
        {
            evt.Player.SendMessage("Challenge Mode is enabled in this world. Good luck!", new RgbaColor(255, 82, 165));
        }
        else
        {
            evt.Player.SendMessage("Challenge Mode is disabled in this world. Have fun!", new RgbaColor(82, 155, 119));
        }
    }

    private void OnPlayerLeft(PlayerLeftEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null)
        {
            return;
        }

        runtime.ClearPendingHurt(evt.PlayerIndex);
        try
        {
            runtime.RestoreAndDeactivatePlayer(evt.PlayerIndex);
        }
        catch (Exception ex)
        {
            runtime.Logger.LogError(ex, "[Challenger] OnPlayerLeft failed for slot {Slot}.", evt.PlayerIndex);
        }
    }

    private void OnServerTick(ServerTickEvent _)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null || runtime.Engine is null || runtime.Engine.GameInstance is null || Main.gameMenu)
        {
            return;
        }

        runtime.Timer++;
        if (!runtime.Config.EnableChallenge)
        {
            return;
        }

        HardmodeWorldHandler.TickScheduledWorldEvent(runtime);
        TickOnlinePlayers(runtime);
        TickHoneyCleanup(runtime);
    }

    private static void TickOnlinePlayers(ChallengerRuntime runtime)
    {
        Player[] nativePlayers = runtime.Engine!.Players;
        foreach (IBoulderPlayer bp in runtime.Server.OnlinePlayers)
        {
            if (!bp.IsConnected || (uint)bp.Index >= (uint)runtime.CPlayers.Length || (uint)bp.Index >= (uint)nativePlayers.Length)
            {
                continue;
            }

            if (runtime.CPlayers[bp.Index] is not { IsActive: true } cPlayer)
            {
                continue;
            }

            Player native = nativePlayers[bp.Index];
            if (!native.active)
            {
                continue;
            }

            ArmorEffectHandler.TickPerFrameArmor(runtime, native, cPlayer);
            if (runtime.Timer % 5 == 0)
            {
                ArmorEffectHandler.TickStatBonusArmor(runtime, native, cPlayer);
                HardmodeGearHandler.UpdatePlayer(runtime, bp, native, cPlayer);
            }

            if (runtime.Timer % 4 == 0)
            {
                AccessoryEffectHandler.TickAccessories(runtime, native, cPlayer);
            }
        }
    }

    private static void TickHoneyCleanup(ChallengerRuntime runtime)
    {
        if (runtime.Honey.Count == 0)
        {
            return;
        }

        var keys = new List<int>(runtime.Honey.Keys);
        foreach (int key in keys)
        {
            if (runtime.Honey[key] < 4)
            {
                runtime.KillProjectile(key);
                runtime.Honey[key]++;
            }
            else
            {
                runtime.Honey.Remove(key);
            }
        }
    }

    private void OnPlayerInventoryUpdate(PlayerInventoryUpdateEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null || evt.IsCancelled || !runtime.Config.EnableChallenge || evt.Slot != 58 || evt.Stack == 0)
        {
            return;
        }

        int idx = evt.Player.Index;
        if ((uint)idx < (uint)runtime.CPlayers.Length && runtime.CPlayers[idx] is { IsActive: true, Tips: true })
        {
            TipsHandler.DisplayTips(runtime, evt.Player, evt.ItemType);
        }
    }

    private void OnNpcHurt(NpcHurtEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null || evt.IsCancelled || !runtime.Config.EnableChallenge || evt.Attacker is null)
        {
            return;
        }

        if ((uint)evt.NpcIndex >= (uint)Main.npc.Length || (uint)evt.Attacker.Index >= (uint)Main.player.Length)
        {
            return;
        }

        NPC npc = Main.npc[evt.NpcIndex];
        Player nativePlayer = Main.player[evt.Attacker.Index];
        var ctx = new NpcStrikeContext(npc, evt.Attacker, nativePlayer, evt.Damage, evt.KnockBack, evt.IsCritical);

        ArmorEffectHandler.OnNpcStrike(runtime, ctx);
        AccessoryEffectHandler.OnNpcStrike(runtime, ctx);
        HardmodeGearHandler.OnNpcStrike(runtime, ctx);

        if ((uint)npc.whoAmI < (uint)runtime.CNpcs.Length && runtime.CNpcs[npc.whoAmI] is { IsActive: true } cnpc)
        {
            cnpc.WhenHurtByPlayer(ctx);
        }
    }

    private void OnNpcKilled(NpcKilledEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null || !runtime.Config.EnableChallenge || (uint)evt.NpcIndex >= (uint)Main.npc.Length)
        {
            return;
        }

        NPC npc = Main.npc[evt.NpcIndex];
        if ((uint)evt.NpcIndex < (uint)runtime.CNpcs.Length && runtime.CNpcs[evt.NpcIndex] is { IsActive: true } cnpc)
        {
            cnpc.OnKilled();
        }

        HardmodeWorldHandler.OnBossKilled(runtime, npc);
    }

    private void OnNpcAiUpdate(NpcAiUpdateEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null || evt.IsCancelled || !runtime.Config.EnableChallenge || !runtime.Config.EnableBossAI)
        {
            return;
        }

        int slot = evt.NpcIndex;
        if ((uint)slot >= (uint)Main.npc.Length || (uint)slot >= (uint)runtime.CNpcs.Length)
        {
            return;
        }

        NPC npc = Main.npc[slot];
        if (runtime.CNpcs[slot] is not { IsActive: true } existing)
        {
            ApplyNpcLifeScaling(npc, runtime.Config);
            runtime.CNpcs[slot] = CreateCustomNpc(runtime, npc);
        }
        else
        {
            existing.NpcAi();
        }
    }

    private static void ApplyNpcLifeScaling(NPC npc, ChallengerConfig config)
    {
        if (npc.lifeMax > 5 && !ChallengerRuntime.NoLifeScaleNpcIds.Contains(npc.type))
        {
            npc.lifeMax = (int)(npc.lifeMax * config.LifeXnum);
            npc.life = npc.lifeMax + 1;
        }
        else if (npc.lifeMax == 1)
        {
            npc.lifeMax = 100;
            npc.life = 101;
        }
    }

    private static CNPC CreateCustomNpc(ChallengerRuntime runtime, NPC npc)
    {
        bool hardmode = runtime.Config.EnableHardmodeBossAI;
        return npc.type switch
        {
            50 => new SlimeKing(runtime, npc),
            4 => new EyeofCthulhu(runtime, npc),
            5 => new EyeofCthulhu_DemonEye(runtime, npc),
            266 => new BrainofCthulhu(runtime, npc),
            267 => new Creeper(runtime, npc),
            13 => new EaterofWorldsHead(runtime, npc),
            14 => new EaterofWorldsBody(runtime, npc),
            15 => new EaterofWorldsTail(runtime, npc),
            668 => new Deerclops(runtime, npc),
            35 => new Skeletron(runtime, npc),
            36 => new SkeletronHand(runtime, npc),
            34 => new Skeletron_Surrand(runtime, npc),
            222 => new QueenBee(runtime, npc),
            114 => new WallofFleshEye(runtime, npc),
            113 => new WallofFlesh(runtime, npc),
            657 when hardmode => new QueenSlime(runtime, npc),
            125 when hardmode => new Retinazer(runtime, npc),
            126 when hardmode => new Spazmatism(runtime, npc),
            134 when hardmode => new TheDestroyer(runtime, npc),
            127 when hardmode => new SkeletronPrime(runtime, npc),
            262 when hardmode => new Plantera(runtime, npc),
            245 when hardmode => new Golem(runtime, npc),
            246 when hardmode => new GolemHead(runtime, npc),
            370 when hardmode => new DukeFishron(runtime, npc),
            636 when hardmode => new EmpressOfLight(runtime, npc),
            439 when hardmode => new LunaticCultist(runtime, npc),
            398 when hardmode => new MoonLord(runtime, npc),
            _ => new CNPC(runtime, npc)
        };
    }

    private void OnProjectileSpawn(ProjectileSpawnEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null || evt.IsCancelled || !runtime.Config.EnableChallenge || evt.ProjectileType != ProjectileID.CrystalLeafShot)
        {
            return;
        }

        CrystalLeafShot.SpawnExtraShots(runtime, evt.OwnerPlayerIndex, new Vector2(evt.VelocityX, evt.VelocityY));
    }

    private void OnProjectileUpdate(ProjectileUpdateEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null || evt.IsCancelled || !runtime.Config.EnableChallenge)
        {
            return;
        }

        int slot = evt.ProjectileIndex;
        if ((uint)slot >= (uint)Main.projectile.Length || (uint)slot >= (uint)runtime.CProjs.Length)
        {
            return;
        }

        if (runtime.CProjs[slot] is { IsActive: true } cproj)
        {
            cproj.ProjectileAi();
            return;
        }

        Projectile proj = Main.projectile[slot];
        if (ArmorEffectHandler.IsWhipProjectile(proj.type))
        {
            ArmorEffectHandler.OnWhipProjectileAi(runtime, proj);
        }
    }

    private void OnProjectileKill(ProjectileKillEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null || evt.IsCancelled || !runtime.Config.EnableChallenge)
        {
            return;
        }

        int slot = evt.ProjectileIndex;
        if ((uint)slot >= (uint)Main.projectile.Length || (uint)slot >= (uint)runtime.CProjs.Length)
        {
            return;
        }

        runtime.CProjs[slot]?.PreProjectileKilled();
        ArmorEffectHandler.OnProjectileKilled(runtime, Main.projectile[slot]);
    }

    private void OnPlayerHurt(PlayerHurtEvent evt)
    {
        ChallengerRuntime? runtime = _runtime;
        if (runtime is null)
        {
            return;
        }

        (int pendingNpc, int pendingProjType) = runtime.ConsumePendingHurt(evt.Player.Index);
        if (evt.IsCancelled || !runtime.Config.EnableChallenge || (uint)evt.Player.Index >= (uint)Main.player.Length)
        {
            return;
        }

        int sourceNpc = evt.SourceNpcIndex >= 0 ? evt.SourceNpcIndex : pendingNpc;
        int sourceProjType = pendingProjType >= 0
            ? pendingProjType
            : (evt.SourceProjectileIndex >= 0 && (uint)evt.SourceProjectileIndex < (uint)Main.projectile.Length
                ? Main.projectile[evt.SourceProjectileIndex].type
                : -1);

        var ctx = new PlayerHurtContext(evt.Player, Main.player[evt.Player.Index], evt.Damage, evt.IsPvp, sourceNpc, sourceProjType);

        MonsterLifestealHandler.OnPlayerDamaged(runtime, ctx);

        if (sourceNpc >= 0 && (uint)sourceNpc < (uint)runtime.CNpcs.Length && runtime.CNpcs[sourceNpc] is { IsActive: true } cnpc)
        {
            cnpc.OnHurtPlayers(ctx);
        }

        if (!ctx.IsPvp)
        {
            ArmorEffectHandler.OnPlayerDamaged(runtime, ctx);
            HardmodeGearHandler.OnPlayerDamaged(runtime, ctx);
            HardmodeWorldHandler.OnPlayerDamagedInHardmodeEvent(ctx, runtime.Config);
        }
    }
}
