using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.GhostView;

public sealed class GhostViewPlugin : BoulderPluginBase
{
    public const string PermissionAdmin = "ghostview.admin";

    private static readonly TimeSpan CountdownTickInterval = TimeSpan.FromMilliseconds(200);
    private const int MinReconnectReviveHealth = 100;

    private readonly RespawnTracker _tracker = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private GhostViewConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.ghostview",
        "GhostView",
        new Version(1, 0, 0, 1),
        "Eustia",
        "Turns dead players into spectating ghosts and preserves respawn cooldown across disconnects.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        LoadConfiguration(context);
        context.RegisterCommands(this);

        if (_engine is null)
        {
            context.Logger.LogWarning("[GhostView] Terraria engine access is unavailable; GhostView will idle.");
            return ValueTask.CompletedTask;
        }

        if (!Main.ServerSideCharacter)
        {
            context.Logger.LogWarning(
                "[GhostView] Server-Side Characters (Main.ServerSideCharacter) is not enabled; GhostView is idling.");
        }

        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.Subscribe<PlayerDeathEvent>(OnPlayerDeath, EventPriority.Monitor);
        context.Subscribe<PlayerSpawnEvent>(OnPlayerSpawn, EventPriority.Monitor);
        context.RunEvery(CountdownTickInterval, OnCountdownTick);

        context.Logger.LogInformation(
            "[GhostView] Enabled (SSC={Ssc}, RespawnSeconds={Normal}, RespawnBossSeconds={Boss}).",
            Main.ServerSideCharacter,
            _config.RespawnSeconds,
            _config.RespawnBossSeconds);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _tracker.Clear();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "ghostview",
        Permission = PermissionAdmin,
        Description = "Shows GhostView status or reloads configuration with '/ghostview reload'.",
        Usage = "/ghostview [reload]")]
    public void GhostViewCommand(CommandContext ctx)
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
                LoadConfiguration(context);
                context.Logger.LogInformation(
                    "[GhostView] Configuration reloaded (RespawnSeconds={Normal}, RespawnBossSeconds={Boss}).",
                    _config.RespawnSeconds,
                    _config.RespawnBossSeconds);
                ctx.ReplySuccess(
                    $"[GhostView] Configuration reloaded (RespawnSeconds: {_config.RespawnSeconds}s, RespawnBossSeconds: {_config.RespawnBossSeconds}s, SSC: {Main.ServerSideCharacter}).");
            }
            catch (Exception ex)
            {
                context.Logger.LogError(ex, "[GhostView] Failed to reload configuration.");
                ctx.ReplyError("[GhostView] Failed to reload configuration.");
            }

            return;
        }

        GhostViewConfig cfg = _config;
        ctx.ReplyInfo(
            $"[GhostView] SSC: {Main.ServerSideCharacter} | RespawnSeconds: {cfg.RespawnSeconds}s | RespawnBossSeconds: {cfg.RespawnBossSeconds}s. Use '/ghostview reload' to reload.");
    }

    private void LoadConfiguration(IPluginContext context)
    {
        GhostViewConfig loaded = context.LoadConfig<GhostViewConfig>();
        if (loaded.Sanitize())
        {
            context.SaveConfig(loaded);
        }

        _config = loaded;
    }

    private void OnPlayerDeath(PlayerDeathEvent e)
    {
        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        if (e.IsCancelled || !Main.ServerSideCharacter || context is null || engine is null)
        {
            return;
        }

        if (!TryGetNativePlayer(engine, e.Player.Index, out Player? native))
        {
            return;
        }

        GhostViewConfig cfg = _config;
        bool bossNearby = IsBossNearPlayer(engine, native!, cfg.BossCheckDistanceTiles);
        int durationSeconds = bossNearby ? cfg.RespawnBossSeconds : cfg.RespawnSeconds;
        string playerName = e.Player.Name;

        double remaining = _tracker.StartCountdown(playerName, durationSeconds, DateTime.UtcNow);
        context.Server.RunOnMainThread(() => ApplyGhostMode(playerName, remaining));
    }

    private void OnPlayerLeft(PlayerLeftEvent e)
    {
        if (!Main.ServerSideCharacter)
        {
            return;
        }

        if (!_tracker.IsFinished(e.PlayerName, DateTime.UtcNow))
        {
            _tracker.MarkReconnect(e.PlayerName);
        }
    }

    private void OnPlayerJoined(PlayerJoinedEvent e)
    {
        IPluginContext? context = _context;
        if (!Main.ServerSideCharacter || context is null || _engine is null)
        {
            return;
        }

        string playerName = e.Player.Name;
        int playerIndex = e.Player.Index;
        context.Server.RunOnMainThread(() => HandlePlayerJoined(playerIndex, playerName));
    }

    private void OnPlayerSpawn(PlayerSpawnEvent e)
    {
        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        if (e.IsCancelled || !Main.ServerSideCharacter || context is null || engine is null)
        {
            return;
        }

        bool wasDeadOrGhost = TryGetNativePlayer(engine, e.Player.Index, out Player? preNative)
            && (preNative!.dead || preNative.ghost);
        string playerName = e.Player.Name;
        int playerIndex = e.Player.Index;

        // Defer until after vanilla MessageBuffer case 12 finishes Player.Spawn().
        context.Server.RunOnMainThread(() => HandlePostSpawn(playerIndex, playerName, wasDeadOrGhost));
    }

    private void OnCountdownTick()
    {
        if (!Main.ServerSideCharacter || _engine is null || _context is null)
        {
            return;
        }

        List<string>? expired = _tracker.DrainExpired(DateTime.UtcNow);
        if (expired is null)
        {
            return;
        }

        foreach (string playerName in expired)
        {
            RevivePlayer(playerName);
        }
    }

    private void HandlePlayerJoined(int playerIndex, string playerName)
    {
        IBoulderEngineAccess? engine = _engine;
        if (!Main.ServerSideCharacter || engine is null)
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (!_tracker.IsFinished(playerName, now))
        {
            ApplyGhostMode(playerName, totalSeconds: null);
            double remaining = _tracker.GetRemainingSeconds(playerName, now);
            _context?.Server.GetPlayer(playerIndex)?.SendMessage(
                $"Your respawn cooldown did not finish while offline. {remaining:F1}s remaining.",
                RgbaColor.Warning);
            return;
        }

        if ((TryGetNativePlayer(engine, playerIndex, out Player? native) && (native!.dead || native.ghost))
            || _tracker.IsReconnectPlayer(playerName))
        {
            RevivePlayer(playerName);
        }
    }

    private void HandlePostSpawn(int playerIndex, string playerName, bool wasDeadOrGhost)
    {
        IBoulderEngineAccess? engine = _engine;
        if (!Main.ServerSideCharacter || engine is null)
        {
            return;
        }

        bool isReconnect = _tracker.IsReconnectPlayer(playerName);
        if (isReconnect && !_tracker.IsFinished(playerName, DateTime.UtcNow))
        {
            ApplyGhostMode(playerName, totalSeconds: null);
            return;
        }

        bool isDeadNow = TryGetNativePlayer(engine, playerIndex, out Player? native)
            && (native!.dead || native.ghost);
        if (wasDeadOrGhost || isDeadNow || isReconnect)
        {
            RevivePlayer(playerName);
            TeleportToSpawn(playerIndex);
        }
    }

    private void ApplyGhostMode(string playerName, double? totalSeconds)
    {
        IBoulderEngineAccess? engine = _engine;
        IBoulderPlayer? player = FindOnlinePlayerExact(playerName);
        if (engine is null || player is null || !TryGetNativePlayer(engine, player.Index, out Player? native))
        {
            return;
        }

        bool isReconnect = _tracker.IsReconnectPlayer(playerName);
        native!.ghost = true;
        if (isReconnect)
        {
            native.active = false;
        }
        else
        {
            double remaining = totalSeconds ?? _tracker.GetRemainingSeconds(playerName, DateTime.UtcNow);
            player.SendMessage($"You have died. Respawning in {remaining:F1}s.", RgbaColor.Warning);
        }

        engine.SendNetMessage((int)PacketId.PlayerUpdate, -1, -1, null, player.Index);
    }

    private void RevivePlayer(string playerName)
    {
        IBoulderEngineAccess? engine = _engine;
        IBoulderPlayer? player = FindOnlinePlayerExact(playerName);
        if (engine is null || player is null || !TryGetNativePlayer(engine, player.Index, out Player? native))
        {
            return;
        }

        native!.ghost = false;
        native.dead = false;
        native.active = true;
        engine.SendNetMessage((int)PacketId.PlayerUpdate, -1, -1, null, player.Index);

        ClearDebuffs(native);
        engine.SendNetMessage((int)PacketId.PlayerBuff, -1, -1, null, player.Index);

        if (_tracker.ConsumeReconnect(playerName))
        {
            native.statLife = Math.Max(MinReconnectReviveHealth, native.statLife / 2);
            engine.SendNetMessage((int)PacketId.PlayerHp, player.Index, -1, null, player.Index);
        }
    }

    private void TeleportToSpawn(int playerIndex)
    {
        IBoulderEngineAccess? engine = _engine;
        IBoulderPlayer? player = _context?.Server.GetPlayer(playerIndex);
        if (engine is null || player is null || !player.IsConnected || !TryGetNativePlayer(engine, playerIndex, out Player? native))
        {
            return;
        }

        int spawnX = native!.SpawnX;
        int spawnY = native.SpawnY;
        if (spawnX < 0 || spawnY < 0)
        {
            spawnX = Main.spawnTileX;
            spawnY = Main.spawnTileY;
        }

        player.Teleport(spawnX, spawnY);
    }

    private IBoulderPlayer? FindOnlinePlayerExact(string playerName)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return null;
        }

        foreach (IBoulderPlayer candidate in context.Server.OnlinePlayers)
        {
            if (candidate.IsConnected && string.Equals(candidate.Name, playerName, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool TryGetNativePlayer(IBoulderEngineAccess engine, int playerIndex, out Player? native)
    {
        Player[] players = engine.Players;
        if ((uint)playerIndex < (uint)players.Length && players[playerIndex] is { } player)
        {
            native = player;
            return true;
        }

        native = null;
        return false;
    }

    private static bool IsBossNearPlayer(IBoulderEngineAccess engine, Player nativePlayer, float distanceTiles)
    {
        float maxDistancePixels = distanceTiles * 16f;
        NPC[] npcs = engine.Npcs;
        int count = Math.Min(npcs.Length, Main.maxNPCs);

        for (int i = 0; i < count; i++)
        {
            NPC? npc = npcs[i];
            if (npc is null || !npc.active)
            {
                continue;
            }

            bool isBoss = npc.boss
                || npc.type is NPCID.EaterofWorldsHead or NPCID.EaterofWorldsBody or NPCID.EaterofWorldsTail;
            if (isBoss && Vector2.Distance(nativePlayer.position, npc.position) <= maxDistancePixels)
            {
                return true;
            }
        }

        return false;
    }

    private static void ClearDebuffs(Player nativePlayer)
    {
        int maxBuffs = Math.Min(Player.maxBuffs, nativePlayer.buffType.Length);
        for (int i = 0; i < maxBuffs; i++)
        {
            int buffType = nativePlayer.buffType[i];
            if (buffType > 0 && buffType < Main.debuff.Length && Main.debuff[buffType])
            {
                nativePlayer.ClearBuff(buffType);
            }
        }
    }
}
