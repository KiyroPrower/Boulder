using System.Collections.Concurrent;
using System.Text;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.Localization;

namespace Boulder.Plugin.ItemDecoration;

public sealed class ItemDecorationPlugin : BoulderPluginBase
{
    public const string PermissionAdmin = "itemdecoration.admin";

    private const int PlayerUpdateSelectedSlotOffset = 5;
    private static readonly Vector2 HeadParticleOffset = new(0f, -24f);

    private readonly ConcurrentDictionary<int, int> _lastSelectedItem = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private ItemDecorationConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.itemdecoration",
        "ItemDecoration",
        new Version(3, 0, 2, 1),
        "FrankV22, Soofa, ShaoSiMing (少司命)",
        "Displays floating held-item particles above players' heads, rarity-colored combat text on item switch, and item prefixes in chat.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        LoadConfiguration(context);

        if (context.PacketService is not null)
        {
            context.PacketService.RegisterFilter(Metadata.Id, OnPacketFilter, priority: 100);
        }
        else
        {
            context.Logger.LogWarning("[ItemDecoration] IPacketService is unavailable; item-switch decorations are disabled.");
        }

        context.Subscribe<PlayerChatEvent>(OnPlayerChat);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "[ItemDecoration] Enabled (ItemAboveHead={AboveHead}, TextName={TextName}, TextDamage={TextDmg}, ChatName={ChatName}, ChatDamage={ChatDmg}).",
            _config.ItemAboveHead.ItemAboveHead,
            _config.ItemText.ShowName,
            _config.ItemText.ShowDamage,
            _config.ItemChat.ShowName,
            _config.ItemChat.ShowDamage);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _lastSelectedItem.Clear();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "itemdeco",
        Aliases = ["itemdecoration"],
        Permission = PermissionAdmin,
        Description = "Shows ItemDecoration status or reloads configuration with '/itemdeco reload'.",
        Usage = "/itemdeco [reload]")]
    public void ItemDecoCommand(CommandContext ctx)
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
                context.Logger.LogInformation("[ItemDecoration] Configuration reloaded.");
                ctx.ReplySuccess("[ItemDecoration] Configuration reloaded.");
            }
            catch (Exception ex)
            {
                context.Logger.LogError(ex, "[ItemDecoration] Failed to reload configuration.");
                ctx.ReplyError("[ItemDecoration] Failed to reload configuration.");
            }

            return;
        }

        ItemDecorationConfig cfg = _config;
        ctx.ReplyInfo(
            $"[ItemDecoration] AboveHead: {cfg.ItemAboveHead.ItemAboveHead} | Text(Name={cfg.ItemText.ShowName}, Dmg={cfg.ItemText.ShowDamage}) | Chat(Name={cfg.ItemChat.ShowName}, Dmg={cfg.ItemChat.ShowDamage}). Use '/itemdeco reload' to reload.");
    }

    private void LoadConfiguration(IPluginContext context)
    {
        ItemDecorationConfig loaded = context.LoadConfig<ItemDecorationConfig>();
        loaded.EnsureDefaults();
        context.SaveConfig(loaded);
        _config = loaded;
    }

    private void OnPlayerLeft(PlayerLeftEvent e)
    {
        _lastSelectedItem.TryRemove(e.PlayerIndex, out _);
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

        if (payload.Length <= PlayerUpdateSelectedSlotOffset)
        {
            return true;
        }

        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        if (context is null || engine is null)
        {
            return true;
        }

        HandlePlayerUpdatePacket(context, engine, _config, clientId, payload[PlayerUpdateSelectedSlotOffset]);
        return true;
    }

    private void HandlePlayerUpdatePacket(
        IPluginContext context,
        IBoulderEngineAccess engine,
        ItemDecorationConfig config,
        int playerIndex,
        byte incomingSlot)
    {
        if ((uint)playerIndex >= (uint)engine.Players.Length)
        {
            return;
        }

        Player? nativePlayer = engine.Players[playerIndex];
        if (nativePlayer is not { active: true, dead: false })
        {
            return;
        }

        if (incomingSlot >= nativePlayer.inventory.Length || nativePlayer.selectedItem == incomingSlot)
        {
            return;
        }

        Item? selectedItem = nativePlayer.inventory[incomingSlot];
        if (selectedItem is null)
        {
            return;
        }

        TrySendItemCombatText(playerIndex, nativePlayer, selectedItem);
        TrySpawnItemAboveHead(context, config.ItemAboveHead, playerIndex, nativePlayer, selectedItem);
    }

    private void TrySendItemCombatText(int playerIndex, Player nativePlayer, Item item)
    {
        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        ItemTextSettings textConfig = _config.ItemText;
        if (context is null || engine is null || (!textConfig.ShowName && !textConfig.ShowDamage))
        {
            return;
        }

        string text = FormatCombatText(textConfig, item);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        int packedColor = ResolveRarityPackedColor(textConfig, item.rare);
        float worldX = nativePlayer.Center.X;
        float worldY = nativePlayer.Top.Y;

        RunOnMainThread(context, () => engine.SendNetMessage(
            msgType: (int)PacketId.CreateCombatTextExtended,
            remoteClient: playerIndex,
            ignoreClient: -1,
            text: NetworkText.FromLiteral(text),
            number: packedColor,
            number2: worldX,
            number3: worldY));
    }

    private void TrySpawnItemAboveHead(
        IPluginContext context,
        ItemAboveHeadSettings aboveHeadConfig,
        int playerIndex,
        Player nativePlayer,
        Item item)
    {
        if (!aboveHeadConfig.ItemAboveHead || item.type == ItemID.None)
        {
            return;
        }

        if (_lastSelectedItem.TryGetValue(playerIndex, out int previousType) && previousType == item.type)
        {
            return;
        }

        _lastSelectedItem[playerIndex] = item.type;

        var settings = new ParticleOrchestraSettings
        {
            IndexOfPlayerWhoInvokedThis = (byte)playerIndex,
            MovementVector = HeadParticleOffset,
            PositionInWorld = nativePlayer.Center + HeadParticleOffset,
            UniqueInfoPiece = item.type
        };

        RunOnMainThread(context, () =>
            ParticleOrchestrator.BroadcastParticleSpawn(ParticleOrchestraType.ItemTransfer, settings));
    }

    private void OnPlayerChat(PlayerChatEvent e)
    {
        if (e.IsCancelled || string.IsNullOrWhiteSpace(e.Message))
        {
            return;
        }

        ItemChatSettings chatConfig = _config.ItemChat;
        if (!chatConfig.ShowName && !chatConfig.ShowDamage)
        {
            return;
        }

        IBoulderEngineAccess? engine = _engine;
        if (engine is null || (uint)e.Player.Index >= (uint)engine.Players.Length)
        {
            return;
        }

        Player? nativePlayer = engine.Players[e.Player.Index];
        if (nativePlayer is not { active: true })
        {
            return;
        }

        int slot = nativePlayer.selectedItem;
        if ((uint)slot >= (uint)nativePlayer.inventory.Length)
        {
            return;
        }

        Item? selectedItem = nativePlayer.inventory[slot];
        if (selectedItem is not { type: > ItemID.None })
        {
            return;
        }

        string prefix = FormatChatItemPrefix(chatConfig, selectedItem);
        if (!string.IsNullOrEmpty(prefix))
        {
            e.Message = $"[ {prefix} ] {e.Message}";
        }
    }

    private static string FormatCombatText(ItemTextSettings textConfig, Item item)
    {
        var sb = new StringBuilder();
        if (textConfig.ShowName && item.type > ItemID.None)
        {
            string name = string.IsNullOrWhiteSpace(item.Name) ? Lang.GetItemNameValue(item.type) : item.Name;
            sb.Append(name);
        }

        if (textConfig.ShowDamage && item.damage > 0)
        {
            if (sb.Length > 0)
            {
                sb.Append(" - ");
            }

            sb.Append($"{textConfig.DamageText}: {item.damage}");
        }

        return sb.ToString();
    }

    private static string FormatChatItemPrefix(ItemChatSettings chatConfig, Item item)
    {
        var sb = new StringBuilder();
        if (chatConfig.ShowName)
        {
            sb.Append($"[i:{item.type}]");
        }

        if (chatConfig.ShowDamage && item.damage > 0)
        {
            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append($"[c/{chatConfig.DamageColor.ToHex()}:{item.damage}]");
        }

        return sb.ToString();
    }

    private static int ResolveRarityPackedColor(ItemTextSettings textConfig, int rarity)
    {
        ColorSetting color = textConfig.RarityColors.TryGetValue(rarity, out ColorSetting? mapped) && mapped is not null
            ? mapped
            : textConfig.DefaultColor;
        return color.ToPackedColor();
    }

    private static void RunOnMainThread(IPluginContext context, Action action)
    {
        if (context.Dispatcher?.IsMainThread != false)
        {
            action();
            return;
        }

        context.Server.RunOnMainThread(action);
    }
}
