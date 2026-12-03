using System.Collections.Concurrent;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.PlayerSpeed;

public sealed class PlayerSpeedPlugin : BoulderPluginBase
{
    public const string PermissionUse = "vel.use";
    public const string PermissionAdmin = "vel.admin";

    private const int EquipmentArmorSlots = 20;
    private static readonly RgbaColor NoticeColor = new(244, 255, 150);

    private readonly record struct SpeedLimits(int CoolTime, int MaxCount, float Speed, float Height);

    private readonly record struct BoostContext(
        IPluginContext Context,
        IBoulderEngineAccess Engine,
        PlayerSpeedConfig Config,
        IBoulderPlayer Player,
        Player NativePlayer,
        PlayerSpeedRecord Record);

    private readonly ConcurrentDictionary<int, byte> _pendingUpdates = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;

    internal PlayerSpeedConfig Config { get; private set; } = new();
    internal PlayerSpeedStore Store { get; } = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.playerspeed",
        "PlayerSpeed",
        new Version(1, 2, 6, 1),
        "NiGuangBenPao (逆光奔跑), YuXue (羽学)",
        "Enhances player dash and jump movement velocity with configurable cooldowns, item requirements, and boss progression tiers.");

    public override async ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        LoadConfiguration(context);
        await Store.LoadAllAsync(context.Storage, cancellationToken).ConfigureAwait(false);

        if (context.PacketService is not null)
        {
            context.PacketService.RegisterFilter(Metadata.Id, OnPacketFilter, priority: 100);
        }
        else
        {
            context.Logger.LogWarning("[PlayerSpeed] IPacketService is unavailable; speed boost packet interception is disabled.");
        }

        context.Subscribe<NpcKilledEvent>(OnNpcKilled);
        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "[PlayerSpeed] Enabled (Enabled={Enabled}, KilledBoss={BossMode}, Records={Records}).",
            Config.Enabled,
            Config.KilledBoss,
            Store.Count);
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _pendingUpdates.Clear();
        Store.ClearCache();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "vel",
        Aliases = ["playerspeed"],
        Description = "View PlayerSpeed status or configure dash/jump velocity settings.",
        Usage = "/vel [on|off|mess|boss|del|reset|set|reload]")]
    public Task VelCommandAsync(CommandContext ctx)
    {
        IPluginContext? context = _context;
        return context is null
            ? Task.CompletedTask
            : PlayerSpeedCommands.ExecuteAsync(this, context, ctx);
    }

    internal void ReloadFromCommand(IPluginContext context, CommandContext ctx)
    {
        try
        {
            LoadConfiguration(context);
            context.Logger.LogInformation(
                "[PlayerSpeed] Configuration reloaded (Enabled={Enabled}, KilledBoss={BossMode}).",
                Config.Enabled,
                Config.KilledBoss);
            ctx.ReplySuccess($"[PlayerSpeed] Configuration reloaded (Enabled: {Config.Enabled}, BossMode: {Config.KilledBoss}).");
        }
        catch (Exception ex)
        {
            context.Logger.LogError(ex, "[PlayerSpeed] Failed to reload configuration.");
            ctx.ReplyError("[PlayerSpeed] Failed to reload configuration.");
        }
    }

    private void LoadConfiguration(IPluginContext context)
    {
        PlayerSpeedConfig loaded = context.LoadConfig<PlayerSpeedConfig>();
        loaded.EnsureDefaults();
        context.SaveConfig(loaded);
        Config = loaded;
    }

    private void OnPlayerJoined(PlayerJoinedEvent e)
    {
        IPluginContext? context = _context;
        if (context is null || !Config.Enabled)
        {
            return;
        }

        Store.EnsureJoinedBackground(context, e.Player.Name);
    }

    private void OnPlayerLeft(PlayerLeftEvent e)
    {
        _pendingUpdates.TryRemove(e.PlayerIndex, out _);
    }

    private void OnNpcKilled(NpcKilledEvent e)
    {
        IPluginContext? context = _context;
        PlayerSpeedConfig cfg = Config;
        if (context is null || !cfg.Enabled || cfg.BossList is null || cfg.BossList.Count == 0)
        {
            return;
        }

        bool unlockedAny = false;
        foreach (BossTierConfig tier in cfg.BossList)
        {
            if (!tier.Enabled && Array.IndexOf(tier.NpcIds, e.NpcType) >= 0)
            {
                tier.Enabled = true;
                unlockedAny = true;
            }
        }

        if (unlockedAny)
        {
            context.SaveConfig(cfg);
        }
    }

    private bool OnPacketFilter(
        int clientId,
        PacketDirection direction,
        PacketId packetId,
        ReadOnlySpan<byte> payload,
        out string? rejectReason)
    {
        rejectReason = null;
        if (direction != PacketDirection.Inbound || packetId != PacketId.PlayerUpdate)
        {
            return true;
        }

        IPluginContext? context = _context;
        if (context is null || _engine is null || !Config.Enabled || clientId < 0)
        {
            return true;
        }

        if (_pendingUpdates.TryAdd(clientId, 0))
        {
            context.Server.RunOnMainThread(() => EvaluatePlayerSpeed(clientId));
        }

        return true;
    }

    private void EvaluatePlayerSpeed(int playerIndex)
    {
        _pendingUpdates.TryRemove(playerIndex, out _);

        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        PlayerSpeedConfig cfg = Config;
        if (context is null || engine is null || !cfg.Enabled)
        {
            return;
        }

        IBoulderPlayer? player = context.Server.GetPlayer(playerIndex);
        if (player is null || !player.IsConnected || !player.HasPermission(PermissionUse))
        {
            return;
        }

        if ((uint)playerIndex >= (uint)engine.Players.Length || engine.Players[playerIndex] is not { active: true, dead: false } nativePlayer)
        {
            return;
        }

        if (!TryResolveActiveLimits(cfg, out SpeedLimits limits))
        {
            return;
        }

        PlayerSpeedRecord record = Store.GetOrCreate(player.Name);
        var boost = new BoostContext(context, engine, cfg, player, nativePlayer, record);
        ApplySpeedBoost(in boost, in limits);
    }

    private static bool TryResolveActiveLimits(PlayerSpeedConfig cfg, out SpeedLimits limits)
    {
        if (!cfg.KilledBoss)
        {
            limits = new SpeedLimits(cfg.CoolTime, cfg.Count, cfg.Speed, cfg.Height);
            return true;
        }

        BossTierConfig? tier = cfg.GetMaxUnlockedTier();
        if (tier is null || !tier.Enabled)
        {
            limits = default;
            return false;
        }

        limits = new SpeedLimits(tier.CoolTime, tier.Count, tier.Speed, tier.Height);
        return true;
    }

    private void ApplySpeedBoost(in BoostContext boost, in SpeedLimits limits)
    {
        DateTime now = DateTime.UtcNow;
        if (!UpdateCooldownState(in boost, in limits, now))
        {
            return;
        }

        Player nativePlayer = boost.NativePlayer;
        bool movingRight = nativePlayer.controlRight && nativePlayer.direction == 1;
        bool movingLeft = nativePlayer.controlLeft && nativePlayer.direction == -1;
        if (!movingLeft && !movingRight)
        {
            return;
        }

        if (boost.Config.Dash && TryConsumeRangeCooldown(nativePlayer.dashDelay == -1, boost.Record, now, boost.Config.Range))
        {
            ApplyDashVelocity(nativePlayer, boost.Config, limits.Speed, limits.Height);
            CommitVelocityBoost(in boost);
        }

        if (boost.Config.Jump && HasConfiguredArmorItem(nativePlayer, boost.Config.JumpHasArmorItem) &&
            TryConsumeRangeCooldown(nativePlayer.controlJump, boost.Record, now, boost.Config.Range))
        {
            ApplyJumpVelocity(nativePlayer, boost.Config, limits.Speed, limits.Height);
            CommitVelocityBoost(in boost);
        }
    }

    private bool UpdateCooldownState(in BoostContext boost, in SpeedLimits limits, DateTime now)
    {
        PlayerSpeedRecord record = boost.Record;
        double elapsedSeconds = record.CoolTimeUtc == default
            ? 0.0
            : Math.Round((now - record.CoolTimeUtc).TotalSeconds, 2);

        if (!record.Enabled && elapsedSeconds >= limits.CoolTime)
        {
            record.Count = 0;
            record.Enabled = true;
            Store.SaveBackground(boost.Context, record);
            SendCooldownCompleteNotices(boost.Config, boost.Player);
        }

        if (record.Enabled && record.Count >= limits.MaxCount && !boost.Player.HasPermission(PermissionAdmin))
        {
            record.Enabled = false;
            record.CoolTimeUtc = now;
            Store.SaveBackground(boost.Context, record);
            if (boost.Config.Mess)
            {
                boost.Player.SendMessage(
                    $"\nPlayer [c/4EA4F2:{boost.Player.Name}] entered cooldown after exceeding [c/47DCBD:{limits.MaxCount}] [c/FF5265:dash] or [c/DBF34E:jump] uses",
                    NoticeColor);
            }

            return false;
        }

        return record.Enabled;
    }

    private static void SendCooldownCompleteNotices(PlayerSpeedConfig cfg, IBoulderPlayer player)
    {
        if (!cfg.Mess)
        {
            return;
        }

        player.SendMessage($"\nPlayer [c/4EA4F2:{player.Name}]'s speed [c/FF5265:cooldown] is complete!", NoticeColor);
        if (cfg.Dash)
        {
            player.SendMessage("Use Shield of Cthulhu-type accessories to [c/47DCBD:dash] farther", NoticeColor);
        }

        if (cfg.Jump)
        {
            player.SendMessage("Equip configured items to [c/47DCBC:boost your jump]!", NoticeColor);
        }
    }

    private void CommitVelocityBoost(in BoostContext boost)
    {
        boost.Record.Count++;
        Store.SaveBackground(boost.Context, boost.Record);
        boost.Engine.SendNetMessage((int)PacketId.PlayerUpdate, remoteClient: -1, ignoreClient: -1, text: null, number: boost.Player.Index);
    }

    private static void ApplyDashVelocity(Player nativePlayer, PlayerSpeedConfig cfg, float speed, float height)
    {
        nativePlayer.velocity.X = speed * cfg.DashMultiple * nativePlayer.direction;
        if (nativePlayer.controlUp || nativePlayer.controlDown)
        {
            nativePlayer.velocity.Y = -height;
        }
    }

    private static void ApplyJumpVelocity(Player nativePlayer, PlayerSpeedConfig cfg, float speed, float height)
    {
        nativePlayer.velocity.X = speed * nativePlayer.direction;
        if (nativePlayer.controlUp)
        {
            nativePlayer.velocity.Y = -height;
        }

        if (nativePlayer.controlDown && Math.Abs(cfg.JumpMultiple) > 0.0001f)
        {
            nativePlayer.velocity.Y = -(height / cfg.JumpMultiple);
        }
    }

    private static bool TryConsumeRangeCooldown(bool triggered, PlayerSpeedRecord record, DateTime now, double rangeMs)
    {
        if (!triggered || (now - record.RangeTimeUtc).TotalMilliseconds < rangeMs)
        {
            return false;
        }

        record.RangeTimeUtc = now;
        return true;
    }

    private static bool HasConfiguredArmorItem(Player nativePlayer, List<int>? configuredIds)
    {
        if (configuredIds is null || configuredIds.Count == 0 || nativePlayer.armor is null)
        {
            return false;
        }

        int limit = Math.Min(EquipmentArmorSlots, nativePlayer.armor.Length);
        for (int i = 0; i < limit; i++)
        {
            Item? item = nativePlayer.armor[i];
            if (item is { type: > 0 } && configuredIds.Contains(item.type))
            {
                return true;
            }
        }

        return false;
    }
}
