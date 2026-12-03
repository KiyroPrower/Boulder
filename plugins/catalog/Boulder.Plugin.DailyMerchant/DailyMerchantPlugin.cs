using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.DailyMerchant;

public sealed class DailyMerchantPlugin : BoulderPluginBase
{
    private const int ArrivalWindowMinutes = 450;
    private const long ScanIntervalMs = 1000;
    private const float PresenceRadiusPx = 125f * 16f;

    private readonly MerchantAnchorFinder _anchorFinder = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private DailyMerchantConfig _config = new();

    private long _lastScanAt;
    private string? _worldName;
    private bool _arrivedThisDay;
    private bool _wasDayTime = true;
    private bool _warnedNoHousing;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.dailymerchant",
        "DailyMerchant",
        new Version(1, 1, 0),
        "NotNow (不是现在)",
        "Guarantees daily Travelling Merchant visits and daytime Skeleton Merchant spawns near world spawn when players are nearby.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();
        _config = context.LoadConfig<DailyMerchantConfig>();

        context.Subscribe<ServerTickEvent>(OnServerTick);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "DailyMerchant v{Version} enabled: TravellingMerchant={TravelOn}, SkeletonMerchant={SkeletonOn}, engineAccess={HasEngine}.",
            Metadata.Version,
            _config.TravellingMerchantEnabled,
            _config.SkeletonMerchantEnabled,
            _engine is not null);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _anchorFinder.Reset();
        _worldName = null;
        _arrivedThisDay = false;
        _warnedNoHousing = false;
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "dailymerchant",
        Permission = "dailymerchant.admin",
        Description = "Shows DailyMerchant status or reloads configuration with '/dailymerchant reload'.",
        Usage = "/dailymerchant [reload]")]
    public void DailyMerchantCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count > 0 && string.Equals(ctx.Args[0], "reload", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                _config = context.LoadConfig<DailyMerchantConfig>();
                ctx.ReplySuccess(
                    $"[DailyMerchant] Config reloaded: Travelling Merchant {FormatToggle(_config.TravellingMerchantEnabled)}, Skeleton Merchant {FormatToggle(_config.SkeletonMerchantEnabled)}.");
            }
            catch (Exception ex)
            {
                context.Logger.LogError(ex, "[DailyMerchant] Failed to reload configuration.");
                ctx.ReplyError("[DailyMerchant] Failed to reload configuration.");
            }

            return;
        }

        ctx.ReplyInfo(
            $"[DailyMerchant] Travelling Merchant: {FormatToggle(_config.TravellingMerchantEnabled)} | Skeleton Merchant: {FormatToggle(_config.SkeletonMerchantEnabled)}. Use '/dailymerchant reload' to reload.");
    }

    private void OnServerTick(ServerTickEvent evt)
    {
        IBoulderEngineAccess? engine = _engine;
        IPluginContext? context = _context;
        if (engine is null || context is null || engine.GameInstance is null || Main.gameMenu)
        {
            return;
        }

        ResetOnWorldChange();

        long now = Environment.TickCount64;
        if (now - _lastScanAt < ScanIntervalMs)
        {
            return;
        }

        _lastScanAt = now;
        RunScan(engine, context.Logger);
    }

    private void ResetOnWorldChange()
    {
        string? name = Main.ActiveWorldFileData?.Name ?? Main.worldName;
        if (string.Equals(name, _worldName, StringComparison.Ordinal))
        {
            return;
        }

        _worldName = name;
        _arrivedThisDay = false;
        _warnedNoHousing = false;
        _anchorFinder.Reset();
    }

    private void RunScan(IBoulderEngineAccess engine, ILogger logger)
    {
        if (Main.dayTime != _wasDayTime)
        {
            if (!Main.dayTime)
            {
                _arrivedThisDay = false;
                _warnedNoHousing = false;
            }

            _wasDayTime = Main.dayTime;
        }

        RunTravellingMerchantScan(engine, logger);
        RunSkeletonMerchantScan(engine, logger);
    }

    private void RunTravellingMerchantScan(IBoulderEngineAccess engine, ILogger logger)
    {
        if (!_config.TravellingMerchantEnabled || _arrivedThisDay ||
            CountNpcsByNetId(engine, NPCID.TravellingMerchant) > 0)
        {
            return;
        }

        if (!Main.dayTime || Main.time >= ArrivalWindowMinutes * 60.0 ||
            Main.IsFastForwardingTime() || CountTownNpcs(engine) < 2)
        {
            return;
        }

        if (!TryVanillaTravellingMerchantSpawn(engine))
        {
            if (!_warnedNoHousing)
            {
                _warnedNoHousing = true;
                logger.LogDebug(
                    "[DailyMerchant] Vanilla has not allowed the Travelling Merchant to spawn yet (no housed town NPCs or active event), waiting silently.");
            }

            return;
        }

        _arrivedThisDay = true;
        _warnedNoHousing = false;
    }

    private void RunSkeletonMerchantScan(IBoulderEngineAccess engine, ILogger logger)
    {
        if (!_config.SkeletonMerchantEnabled || !Main.dayTime ||
            CountNpcsByNetId(engine, NPCID.SkeletonMerchant) > 0)
        {
            return;
        }

        if (!_anchorFinder.TryGetAnchor(engine, out Point tile, out Point spawn))
        {
            logger.LogDebug(
                "[DailyMerchant] Could not find a standable tile near spawn (tried radii {Normal} and {Fallback}), skipping scan.",
                MerchantAnchorFinder.AnchorSearchRadius,
                MerchantAnchorFinder.AnchorSearchFallbackRadius);
            return;
        }

        var anchorWorldPos = new Vector2(tile.X * 16f, tile.Y * 16f);
        if (!HasPlayerNear(engine, anchorWorldPos, PresenceRadiusPx))
        {
            return;
        }

        if (!SpawnSkeletonMerchant(engine, tile))
        {
            logger.LogDebug("[DailyMerchant] Failed to spawn Skeleton Merchant (NPC slots full), will retry later.");
            return;
        }

        logger.LogDebug(
            "[DailyMerchant] Skeleton Merchant spawned: spawn ({SpawnX}, {SpawnY}) -> tile ({TileX}, {TileY}).",
            spawn.X,
            spawn.Y,
            tile.X,
            tile.Y);
    }

    private static bool TryVanillaTravellingMerchantSpawn(IBoulderEngineAccess engine)
    {
        int before = CountNpcsByNetId(engine, NPCID.TravellingMerchant);
        WorldGen.SpawnTravelNPC();
        return CountNpcsByNetId(engine, NPCID.TravellingMerchant) > before;
    }

    private static bool SpawnSkeletonMerchant(IBoulderEngineAccess engine, Point tile)
    {
        int index = NPC.NewNPC(new EntitySource_SpawnNPC(), tile.X * 16 + 8, tile.Y * 16, NPCID.SkeletonMerchant);
        int limit = Math.Min(Main.maxNPCs, engine.Npcs.Length);
        if (index < 0 || index >= limit)
        {
            return false;
        }

        NPC npc = engine.Npcs[index];
        npc.homeless = true;
        npc.netUpdate = true;

        engine.SendNetMessage((int)PacketId.NpcUpdate, remoteClient: -1, ignoreClient: -1, text: null, number: index);
        return true;
    }

    private static int CountTownNpcs(IBoulderEngineAccess engine) =>
        CountActiveNpcs(
            engine,
            static npc => npc.townNPC &&
                npc.netID is not (NPCID.OldMan or NPCID.SkeletonMerchant or NPCID.TravellingMerchant));

    private static int CountNpcsByNetId(IBoulderEngineAccess engine, int netId) =>
        CountActiveNpcs(engine, npc => npc.netID == netId);

    private static int CountActiveNpcs(IBoulderEngineAccess engine, Func<NPC, bool> predicate)
    {
        int count = 0;
        int limit = Math.Min(Main.maxNPCs, engine.Npcs.Length);

        for (int i = 0; i < limit; i++)
        {
            NPC? npc = engine.Npcs[i];
            if (npc is { active: true, life: > 0 } && predicate(npc))
            {
                count++;
            }
        }

        return count;
    }

    private static bool HasPlayerNear(IBoulderEngineAccess engine, Vector2 position, float radius)
    {
        float radiusSq = radius * radius;
        int limit = Math.Min(Main.maxPlayers, engine.Players.Length);

        for (int i = 0; i < limit; i++)
        {
            Player? player = engine.Players[i];
            if (player is { active: true } && Vector2.DistanceSquared(player.position, position) <= radiusSq)
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatToggle(bool enabled) => enabled ? "ON" : "OFF";
}
