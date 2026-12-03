using System.Buffers.Binary;
using System.Diagnostics;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.BottleRefund;

public sealed class BottleRefundPlugin : BoulderPluginBase
{
    public const string PermissionAdmin = "bottlerefund.admin";

    private const int ChestItemPayloadLength = 8; // short chestId (2) + byte slot (1) + short stack (2) + byte prefix (1) + short itemType (2)
    private static readonly TimeSpan SettlementPumpInterval = TimeSpan.FromMilliseconds(250);

    private readonly BottleRefundLedger _ledger = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private volatile BottleRefundConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.bottlerefund",
        "BottleRefund",
        new Version(1, 0, 0),
        "NotNow (不是现在)",
        "Automatically refunds empty glass bottles when drinking potions using delayed inventory-ledger settlement.");

    private double Now => _clock.Elapsed.TotalSeconds;

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        BottleRefundConfig cfg = LoadConfiguration(context);
        int potionCount = _ledger.RebuildPotionSet(cfg);

        context.Subscribe<PlayerInventoryUpdateEvent>(OnPlayerInventoryUpdate, EventPriority.Monitor);
        context.Subscribe<PlayerItemDropEvent>(OnPlayerItemDrop, EventPriority.Monitor);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);

        if (context.PacketService is not null)
        {
            context.PacketService.RegisterFilter(Metadata.Id, OnPacketFilter);
        }
        else
        {
            context.Logger.LogWarning("[BottleRefund] IPacketService is unavailable; chest deposit offsets will not be tracked.");
        }

        context.RunEvery(SettlementPumpInterval, OnSettlementTick);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "[BottleRefund] Enabled (delay={Delay}s, chance={Chance:P0}, count={Count}, itemId={ItemId}, potions={Potions}, blacklist={Blacklist}, engineAccess={HasEngine}).",
            cfg.SettlementDelaySeconds,
            cfg.RefundChance,
            cfg.RefundCountPerDrink,
            cfg.RefundItemId,
            potionCount,
            cfg.Blacklist.Count,
            _engine is not null);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _ledger.ClearAll();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "bottlerefund",
        Permission = PermissionAdmin,
        Description = "Shows BottleRefund status or reloads configuration with '/bottlerefund reload'.",
        Usage = "/bottlerefund [reload]")]
    public void BottleRefundCommand(CommandContext ctx)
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
                BottleRefundConfig cfg = LoadConfiguration(context);
                int potionCount = _ledger.RebuildPotionSet(cfg);
                context.Logger.LogInformation(
                    "[BottleRefund] Configuration reloaded (enabled={Enabled}, delay={Delay}s, chance={Chance:P0}, count={Count}, itemId={ItemId}, potions={Potions}).",
                    cfg.Enabled,
                    cfg.SettlementDelaySeconds,
                    cfg.RefundChance,
                    cfg.RefundCountPerDrink,
                    cfg.RefundItemId,
                    potionCount);
                ctx.ReplySuccess(
                    $"[BottleRefund] Configuration reloaded (Enabled: {cfg.Enabled}, Delay: {cfg.SettlementDelaySeconds:F1}s, Refund: {cfg.RefundChance:P0} x {cfg.RefundCountPerDrink} item #{cfg.RefundItemId}, Potions: {potionCount}).");
            }
            catch (Exception ex)
            {
                context.Logger.LogError(ex, "[BottleRefund] Failed to reload configuration.");
                ctx.ReplyError("[BottleRefund] Failed to reload configuration.");
            }

            return;
        }

        BottleRefundConfig current = _config;
        ctx.ReplyInfo(
            $"[BottleRefund] Enabled: {current.Enabled} | Delay: {current.SettlementDelaySeconds:F1}s | Refund: {current.RefundChance:P0} x {current.RefundCountPerDrink} (item #{current.RefundItemId}) | Tracked potions: {_ledger.PotionCount}. Use '/bottlerefund reload' to reload.");
    }

    private BottleRefundConfig LoadConfiguration(IPluginContext context)
    {
        BottleRefundConfig loaded = context.LoadConfig<BottleRefundConfig>();
        if (loaded.Sanitize())
        {
            context.SaveConfig(loaded);
        }

        _config = loaded;
        return loaded;
    }

    private void OnPlayerInventoryUpdate(PlayerInventoryUpdateEvent e)
    {
        BottleRefundConfig cfg = _config;
        if (e.IsCancelled || !cfg.Enabled)
        {
            return;
        }

        _ledger.RecordSlotChange(e.Player.Index, e.Slot, e.ItemType, e.Stack, Now);
    }

    private void OnPlayerItemDrop(PlayerItemDropEvent e)
    {
        BottleRefundConfig cfg = _config;
        if (e.IsCancelled || !cfg.Enabled)
        {
            return;
        }

        _ledger.RecordDrop(e.Player.Index, e.ItemType, e.Stack, Now);
    }

    private bool OnPacketFilter(
        int clientId,
        PacketDirection direction,
        PacketId packetId,
        ReadOnlySpan<byte> payload,
        out string? rejectReason)
    {
        rejectReason = null;
        if (direction != PacketDirection.Inbound || packetId != PacketId.ChestItem)
        {
            return true;
        }

        BottleRefundConfig cfg = _config;
        if (!cfg.Enabled || payload.Length < ChestItemPayloadLength)
        {
            return true;
        }

        IBoulderPlayer? player = _context?.Server.GetPlayer(clientId);
        if (player is null || !player.IsConnected)
        {
            return true;
        }

        short chestId = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0, 2));
        byte slot = payload[2];
        short stack = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(3, 2));
        short itemType = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(6, 2));

        long chestSlotKey = ((long)chestId << 8) | slot;
        _ledger.RecordChestChange(clientId, chestSlotKey, itemType, stack, Now);
        return true;
    }

    private void OnPlayerLeft(PlayerLeftEvent e)
    {
        if (e.PlayerIndex >= 0)
        {
            _ledger.RemovePlayer(e.PlayerIndex);
        }
    }

    private void OnSettlementTick()
    {
        IPluginContext? context = _context;
        BottleRefundConfig cfg = _config;
        if (context is null || !cfg.Enabled)
        {
            return;
        }

        if (_ledger.TryEnsurePotionSet(cfg, out int loadedCount))
        {
            context.Logger.LogInformation("[BottleRefund] Potion set ready: {Count} types.", loadedCount);
        }

        List<(int PlayerIndex, BottleRefundLedger.PlayerLedger Ledger)>? ready =
            _ledger.DrainReadyLedgers(Now, cfg, out int droppedCount);

        if (droppedCount > 0 && cfg.VerboseLog)
        {
            context.Logger.LogInformation(
                "[BottleRefund] {Count} player(s) exceeded the ledger limit; batch discarded (no refund).",
                droppedCount);
        }

        if (ready is null)
        {
            return;
        }

        foreach ((int playerIndex, BottleRefundLedger.PlayerLedger ledger) in ready)
        {
            SettlePlayer(context, playerIndex, ledger, cfg);
        }
    }

    private static void SettlePlayer(
        IPluginContext context,
        int playerIndex,
        BottleRefundLedger.PlayerLedger ledger,
        BottleRefundConfig cfg)
    {
        SettlementResult result = BottleRefundLedger.SettleLedger(ledger, cfg, NextRandomDouble);
        string playerName = "?";
        int granted = 0;

        if (result.ToGive > 0)
        {
            IBoulderPlayer? player = context.Server.GetPlayer(playerIndex);
            if (player is { IsConnected: true } && player.GiveItem(cfg.RefundItemId, result.ToGive))
            {
                playerName = player.Name;
                granted = result.ToGive;
            }
        }

        if (cfg.VerboseLog && (result.TotalDrinks > 0 || result.Detail.Length > 0))
        {
            context.Logger.LogInformation(
                "[BottleRefund] Settled {Player}: drunk x{Drinks}, refunded x{Refunded}{Detail}",
                playerName,
                result.TotalDrinks,
                granted,
                result.Detail);
        }
    }

    private static double NextRandomDouble() =>
        Main.rand is not null ? Main.rand.NextDouble() : Random.Shared.NextDouble();
}
