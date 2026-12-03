using System.Text;
using Boulder.Engine.Api;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Models;
using Microsoft.Extensions.DependencyInjection;
using Terraria;

namespace Boulder.Plugin.ShowArmors;

public sealed class ShowArmorsPlugin : BoulderPluginBase
{
    private const int EquipmentSlotCount = 10; // 0..2 armor, 3..9 accessories
    private const int ArmorSlotCount = 3;

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.showarmors",
        "ShowArmors",
        new Version(1, 0, 6, 1),
        "Ak, GanDiXiEn (肝帝熙恩)",
        "Displays a player's equipped armor, accessories, and held item using Terraria chat item tags.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();
        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "showarmors",
        Aliases = ["show", "zb"],
        Permission = "showarmors",
        Description = "Broadcast your equipped armor and accessories, or inspect another online player.",
        Usage = "/showarmors [player]")]
    public async ValueTask ShowArmorsCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        if (context is null)
        {
            return;
        }

        if (engine is null)
        {
            ctx.ReplyError("Terraria engine access is unavailable on this server.");
            return;
        }

        if (ctx.Args.Count > 1)
        {
            ctx.ReplyError("Invalid syntax! Usage: [c/55D284:/showarmors] [c/55D284:[player]]");
            return;
        }

        bool isSelfBroadcast = ctx.Args.Count == 0;
        IBoulderPlayer? target = ResolveTargetPlayer(context, ctx, isSelfBroadcast);
        if (target is null)
        {
            return;
        }

        string? formatted = context.Dispatcher is not null
            ? await context.Dispatcher.InvokeOnMainThreadAsync(
                () => FormatPlayerEquipment(engine, target.Index, target.Name),
                ctx.CancellationToken).ConfigureAwait(false)
            : FormatPlayerEquipment(engine, target.Index, target.Name);
        if (formatted is null)
        {
            ctx.ReplyError("Player equipment is currently unavailable.");
            return;
        }

        if (isSelfBroadcast)
        {
            context.Server.Broadcast(formatted, RgbaColor.Success);
        }
        else
        {
            ctx.ReplySuccess(formatted);
        }
    }

    private static IBoulderPlayer? ResolveTargetPlayer(IPluginContext context, CommandContext ctx, bool isSelfBroadcast)
    {
        if (isSelfBroadcast)
        {
            if (ctx.Player is null)
            {
                ctx.ReplyError("Specify a player name when running from console: /showarmors <player>");
                return null;
            }

            return ctx.Player;
        }

        string query = ctx.Args[0];
        List<IBoulderPlayer> matches = FindPlayersByNameOrIndex(context.Server.OnlinePlayers, query);
        if (matches.Count == 0)
        {
            ctx.ReplyError("Player not found!");
            return null;
        }

        if (matches.Count > 1)
        {
            string names = string.Join(", ", matches.Select(p => p.Name));
            ctx.ReplyError($"Multiple players matched '{query}': {names}");
            return null;
        }

        return matches[0];
    }

    private static List<IBoulderPlayer> FindPlayersByNameOrIndex(IReadOnlyList<IBoulderPlayer> online, string query)
    {
        if (int.TryParse(query, out int slotIndex))
        {
            IBoulderPlayer? byIndex = online.FirstOrDefault(p => p.Index == slotIndex);
            if (byIndex is not null)
            {
                return [byIndex];
            }
        }

        List<IBoulderPlayer> exact = online
            .Where(p => string.Equals(p.Name, query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (exact.Count > 0)
        {
            return exact;
        }

        return online
            .Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static string? FormatPlayerEquipment(IBoulderEngineAccess engine, int playerIndex, string fallbackName)
    {
        Player[] players = engine.Players;
        if ((uint)playerIndex >= (uint)players.Length)
        {
            return null;
        }

        Player? native = players[playerIndex];
        if (native is null || !native.active)
        {
            return null;
        }

        string displayName = string.IsNullOrWhiteSpace(native.name) ? fallbackName : native.name;
        string equipped = FormatArmorAndAccessories(native.armor);
        string held = FormatHeldItem(native);

        return equipped.Length == 0
            ? $"{displayName} has nothing equipped. Holding: {held}"
            : $"{displayName}: {equipped} | Holding: {held}";
    }

    private static string FormatArmorAndAccessories(Item[]? armor)
    {
        if (armor is null || armor.Length == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        int count = Math.Min(EquipmentSlotCount, armor.Length);
        for (int i = 0; i < count; i++)
        {
            Item? item = armor[i];
            if (item is null || item.type <= 0)
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            if (i < ArmorSlotCount && item.prefix == 0)
            {
                sb.Append($"[i:{item.type}]");
            }
            else
            {
                sb.Append(FormatTaggedItem(item));
            }
        }

        return sb.ToString();
    }

    private static string FormatHeldItem(Player native)
    {
        Item[]? inventory = native.inventory;
        int selected = native.selectedItem;
        if (inventory is null || (uint)selected >= (uint)inventory.Length)
        {
            return "None";
        }

        Item? held = inventory[selected];
        return held is null || held.type <= 0 ? "None" : FormatTaggedItem(held);
    }

    private static string FormatTaggedItem(Item item)
    {
        string prefixName = item.prefix > 0 && item.prefix < Lang.prefix.Length
            ? Lang.prefix[item.prefix]?.Value ?? string.Empty
            : string.Empty;

        return prefixName.Length > 0
            ? $"[i/p{item.prefix}:{item.type}]{prefixName}"
            : $"[i/p{item.prefix}:{item.type}]";
    }
}
