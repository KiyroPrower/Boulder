using System.Collections.Concurrent;
using Boulder.Engine.Api;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.VeinMiner;

internal sealed class PlayerVeinStatus
{
    public bool Enable { get; set; } = true;
    public bool EnableBroadcast { get; set; }
}

public sealed class VeinMinerPlugin : BoulderPluginBase
{
    public const string PermissionUse = "veinminer";
    public const string PermissionAdmin = "veinminer.admin";

    private const int MaxVeinSize = 5000;
    private const int SyncChunkSize = 50;

    private static readonly (int Dx, int Dy)[] Directions8 =
    [
        (1, 0), (-1, 0), (0, 1), (0, -1),
        (1, 1), (1, -1), (-1, 1), (-1, -1)
    ];

    private readonly ConcurrentDictionary<int, PlayerVeinStatus> _playerStatus = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private CompiledVeinMinerConfig _compiled = new VeinMinerConfig().Compile();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.veinminer",
        "VeinMiner",
        new Version(1, 6, 1, 2),
        "Megghy, YSpoof, Maxthegreat99, GanDiXiEn (肝帝熙恩), Cai",
        "Chain-mines contiguous ore veins with region protection, inventory delivery, and reward exchange rules.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        LoadConfiguration(context);

        foreach (IBoulderPlayer online in context.Server.OnlinePlayers)
        {
            _playerStatus.TryAdd(online.Index, new PlayerVeinStatus());
        }

        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.Subscribe<WorldTileBreakEvent>(OnWorldTileBreak);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "[VeinMiner] Enabled (Enable={Enable}, PutIntoInventory={PutIntoInventory}, TargetTiles={Count}).",
            _compiled.Enable,
            _compiled.PutIntoInventory,
            _compiled.TargetTiles.Count);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _playerStatus.Clear();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "veinminer",
        Aliases = ["vm"],
        Description = "Toggle vein mining or mining messages, or reload configuration with '/veinminer reload'.",
        Usage = "/veinminer [msg|reload]")]
    public void VeinMinerCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count > 0 && string.Equals(ctx.Args[0], "reload", StringComparison.OrdinalIgnoreCase))
        {
            HandleReloadCommand(context, ctx);
            return;
        }

        IBoulderPlayer? player = ctx.Player;
        if (player is null)
        {
            ctx.ReplyError("[VeinMiner] Only in-game players can toggle VeinMiner. Use '/veinminer reload' to reload config.");
            return;
        }

        if (!player.HasPermission(PermissionUse))
        {
            ctx.ReplyError("[VeinMiner] You do not have permission to use VeinMiner.");
            return;
        }

        PlayerVeinStatus status = _playerStatus.GetOrAdd(player.Index, static _ => new PlayerVeinStatus());
        if (ctx.Args.Count >= 1)
        {
            status.EnableBroadcast = !status.EnableBroadcast;
            string state = status.EnableBroadcast ? "enabled" : "disabled";
            player.SendMessage($"[c/95CFA6:<VeinMiner> Mining messages {state}.]", RgbaColor.White);
            return;
        }

        status.Enable = !status.Enable;
        string toggleMessage = status.Enable
            ? "Enabled"
            : "Disabled! | To only toggle mining messages, use: /vm <any argument>";
        player.SendMessage($"[c/95CFA6:<VeinMiner> {toggleMessage}.]", RgbaColor.White);
    }

    private void HandleReloadCommand(IPluginContext context, CommandContext ctx)
    {
        if (!ctx.Sender.IsConsole && !ctx.Sender.HasPermission(PermissionAdmin))
        {
            ctx.ReplyError("[VeinMiner] You do not have permission to reload VeinMiner.");
            return;
        }

        try
        {
            LoadConfiguration(context);
            context.Logger.LogInformation(
                "[VeinMiner] Configuration reloaded (Enable={Enable}, PutIntoInventory={PutIntoInventory}, TargetTiles={Count}).",
                _compiled.Enable,
                _compiled.PutIntoInventory,
                _compiled.TargetTiles.Count);
            ctx.ReplySuccess(
                $"[VeinMiner] Configuration reloaded (Enable: {_compiled.Enable}, PutIntoInventory: {_compiled.PutIntoInventory}, TargetTiles: {_compiled.TargetTiles.Count}).");
        }
        catch (Exception ex)
        {
            context.Logger.LogError(ex, "[VeinMiner] Failed to reload configuration.");
            ctx.ReplyError("[VeinMiner] Failed to reload configuration.");
        }
    }

    private void LoadConfiguration(IPluginContext context)
    {
        VeinMinerConfig loaded = context.LoadConfig<VeinMinerConfig>();
        loaded.TargetTileIds ??= VeinMinerConfig.CreateDefaultTargetTiles();
        loaded.IgnoreAboveTileIds ??= new List<int>();
        loaded.ExchangeRules ??= new List<ExchangeRule>();
        context.SaveConfig(loaded);

        _compiled = loaded.Compile();
    }

    private void OnPlayerJoined(PlayerJoinedEvent e)
    {
        _playerStatus[e.Player.Index] = new PlayerVeinStatus();
    }

    private void OnPlayerLeft(PlayerLeftEvent e)
    {
        _playerStatus.TryRemove(e.PlayerIndex, out _);
    }

    private readonly record struct TileBounds(int MinX, int MinY, int MaxX, int MaxY);

    private readonly record struct VeinOperation(
        IPluginContext Context,
        IBoulderEngineAccess Engine,
        CompiledVeinMinerConfig Config,
        IBoulderPlayer Player,
        Player NativePlayer,
        PlayerVeinStatus Status,
        int OriginX,
        int OriginY,
        ushort TileType,
        int ItemType,
        int DropStack,
        string ItemName);

    private void OnWorldTileBreak(WorldTileBreakEvent e)
    {
        if (e.IsCancelled || e.FailOnly)
        {
            return;
        }

        IPluginContext? context = _context;
        IBoulderEngineAccess? engine = _engine;
        IBoulderPlayer? player = e.Actor;
        CompiledVeinMinerConfig config = _compiled;

        if (context is null || engine is null || player is null || !player.IsConnected || !config.Enable)
        {
            return;
        }

        if (!player.HasPermission(PermissionUse) || !config.TargetTiles.Contains(e.ExistingTileType))
        {
            return;
        }

        PlayerVeinStatus status = _playerStatus.GetOrAdd(player.Index, static _ => new PlayerVeinStatus());
        if (!status.Enable)
        {
            return;
        }

        ITile? originTile = engine.Tiles.GetTile(e.TileX, e.TileY);
        if (originTile is null || !originTile.active() || originTile.type != e.ExistingTileType)
        {
            return;
        }

        if ((uint)player.Index >= (uint)engine.Players.Length || engine.Players[player.Index] is not { active: true } nativePlayer)
        {
            return;
        }

        e.Cancel("Handled by VeinMiner");
        (int itemType, int dropStack, string itemName) = VeinMinerInventory.GetItemDropFromTile(engine, e.TileX, e.TileY);
        var op = new VeinOperation(context, engine, config, player, nativePlayer, status, e.TileX, e.TileY, originTile.type, itemType, dropStack, itemName);
        MineVein(in op);
    }

    private static void MineVein(in VeinOperation op)
    {
        List<(int X, int Y)> vein = FindVein(in op);
        if (vein.Count == 0)
        {
            return;
        }

        List<(int X, int Y)> mineable = FilterIgnoreAbove(op.Engine, op.Config.IgnoreAboveTiles, vein);
        if (mineable.Count == 0)
        {
            op.Player.SendMessage(
                "[c/95CFA6:<VeinMiner>] Cannot mine ore, likely because there is an unbreakable object above it.",
                RgbaColor.White);
            return;
        }

        ushort tileType = op.TileType;
        int mineCount = mineable.Count;
        List<ExchangeRule> matchingRules = op.Config.ExchangeRules
            .Where(r => r.TileId == tileType && mineCount >= r.MinSize)
            .ToList();

        if (matchingRules.Count > 0)
        {
            ExecuteExchangeRules(in op, mineable, matchingRules);
            return;
        }

        DeliverMinedOre(in op, mineable);
    }

    private static List<(int X, int Y)> FindVein(in VeinOperation op)
    {
        var result = new List<(int X, int Y)>();
        var visited = new HashSet<(int X, int Y)>();
        var stack = new Stack<(int X, int Y)>();
        stack.Push((op.OriginX, op.OriginY));
        visited.Add((op.OriginX, op.OriginY));

        while (stack.Count > 0 && result.Count < MaxVeinSize)
        {
            (int x, int y) = stack.Pop();
            if (!CanMineTile(in op, x, y))
            {
                continue;
            }

            result.Add((x, y));
            if (result.Count >= MaxVeinSize)
            {
                break;
            }

            foreach ((int dx, int dy) in Directions8)
            {
                (int nx, int ny) = (x + dx, y + dy);
                if (visited.Add((nx, ny)) && op.Engine.Tiles.InBounds(nx, ny))
                {
                    stack.Push((nx, ny));
                }
            }
        }

        return result;
    }

    private static bool CanMineTile(in VeinOperation op, int x, int y)
    {
        if (!op.Engine.Tiles.InBounds(x, y))
        {
            return false;
        }

        ITile? tile = op.Engine.Tiles.GetTile(x, y);
        if (tile is null || !tile.active() || tile.type != op.TileType)
        {
            return false;
        }

        return op.Context.Regions.CanBuild(op.Player, x, y, out _);
    }

    private static List<(int X, int Y)> FilterIgnoreAbove(
        IBoulderEngineAccess engine,
        HashSet<int> ignoreAbove,
        List<(int X, int Y)> vein)
    {
        if (ignoreAbove.Count == 0)
        {
            return vein;
        }

        var filtered = new List<(int X, int Y)>(vein.Count);
        foreach ((int x, int y) in vein)
        {
            if (y <= 0)
            {
                filtered.Add((x, y));
                continue;
            }

            ITile? above = engine.Tiles.GetTile(x, y - 1);
            if (above is null || !above.active() || !ignoreAbove.Contains(above.type))
            {
                filtered.Add((x, y));
            }
        }

        return filtered;
    }

    private static void ExecuteExchangeRules(
        in VeinOperation op,
        List<(int X, int Y)> mineable,
        List<ExchangeRule> rules)
    {
        bool tilesCleared = false;
        int totalOreStack = mineable.Count * Math.Max(1, op.DropStack);

        foreach (ExchangeRule rule in rules)
        {
            tilesCleared = ApplySingleExchangeRule(in op, mineable, rule, totalOreStack, tilesCleared);
        }
    }

    private static bool ApplySingleExchangeRule(
        in VeinOperation op,
        List<(int X, int Y)> mineable,
        ExchangeRule rule,
        int totalOreStack,
        bool tilesCleared)
    {
        Dictionary<int, int> rewards = rule.RewardItems ?? new Dictionary<int, int>();
        if (rewards.Count > VeinMinerInventory.GetBlankSlotCount(op.NativePlayer))
        {
            op.Player.SendInfo($"[c/95CFA6:<VeinMiner>] Inventory full. Free slots needed: [c/95CFA6:{rewards.Count}].");
            return tilesCleared;
        }

        if (op.ItemType > 0 && !rule.OnlyGiveItem && !VeinMinerInventory.HasSpaceFor(op.NativePlayer, op.ItemType, totalOreStack))
        {
            if (!tilesCleared)
            {
                DeliverMinedOre(in op, mineable);
                return true;
            }

            return tilesCleared;
        }

        foreach (KeyValuePair<int, int> reward in rewards)
        {
            VeinMinerInventory.GiveItemStacked(op.Player, reward.Key, reward.Value);
        }

        if (!tilesCleared)
        {
            ClearVeinForExchange(in op, mineable, rule.OnlyGiveItem);
            tilesCleared = true;
        }

        op.Player.SendInfo("[c/95CFA6:<VeinMiner>] Reward items granted.");
        return tilesCleared;
    }

    private static void ClearVeinForExchange(in VeinOperation op, List<(int X, int Y)> mineable, bool onlyGiveItem)
    {
        if (onlyGiveItem)
        {
            KillAndSyncVein(op.Context, op.Engine, mineable, noItem: true);
            return;
        }

        DeliverMinedOre(in op, mineable);
    }

    private static void DeliverMinedOre(in VeinOperation op, List<(int X, int Y)> mineable)
    {
        if (op.Status.EnableBroadcast && mineable.Count > 1)
        {
            op.Player.SendMessage($"[c/95CFA6:<VeinMiner>] Mining [c/95CFA6:{mineable.Count} {op.ItemName}].", RgbaColor.White);
        }

        if (!op.Config.PutIntoInventory || op.ItemType <= 0)
        {
            KillAndSyncVein(op.Context, op.Engine, mineable, noItem: false);
            return;
        }

        int expectedStack = mineable.Count * Math.Max(1, op.DropStack);
        if (!VeinMinerInventory.HasSpaceFor(op.NativePlayer, op.ItemType, expectedStack))
        {
            op.Engine.KillTile(op.OriginX, op.OriginY, fail: false, effectOnly: false, noItem: false, sync: true);
            op.Player.SendInfo($"[c/95CFA6:<VeinMiner>] Inventory full. Need [c/95CFA6:{expectedStack}] space for [c/95CFA6:{op.ItemName}].");
            return;
        }

        int killedCount = KillAndSyncVein(op.Context, op.Engine, mineable, noItem: true);
        int grantedStack = killedCount * Math.Max(1, op.DropStack);
        if (grantedStack > 0)
        {
            VeinMinerInventory.GiveItemStacked(op.Player, op.ItemType, grantedStack);
            op.Player.SendMessage($"[c/95CFA6:<VeinMiner>] Mined [c/95CFA6:{grantedStack} {op.ItemName}].", RgbaColor.White);
            op.Context.Logger.LogInformation("[VeinMiner] {Player} mined {Count} {Item}.", op.Player.Name, grantedStack, op.ItemName);
        }
    }

    private static int KillAndSyncVein(
        IPluginContext context,
        IBoulderEngineAccess engine,
        List<(int X, int Y)> tiles,
        bool noItem)
    {
        if (tiles.Count == 0)
        {
            return 0;
        }

        int minX = int.MaxValue;
        int minY = int.MaxValue;
        int maxX = int.MinValue;
        int maxY = int.MinValue;

        foreach ((int x, int y) in tiles)
        {
            engine.KillTile(x, y, fail: false, effectOnly: false, noItem: noItem, sync: false);
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }

        int killedCount = 0;
        foreach ((int x, int y) in tiles)
        {
            ITile? tile = engine.Tiles.GetTile(x, y);
            if (tile is null || !tile.active())
            {
                killedCount++;
            }
        }

        SyncBrokenRegion(context, engine, new TileBounds(minX, minY, maxX, maxY));
        return killedCount;
    }

    private static void SyncBrokenRegion(IPluginContext context, IBoulderEngineAccess engine, TileBounds bounds)
    {
        if (context.Server.World is { } world)
        {
            world.SyncSectionToAll(bounds.MinX, bounds.MinY, bounds.MaxX - bounds.MinX + 1, bounds.MaxY - bounds.MinY + 1);
            return;
        }

        for (int cx = bounds.MinX; cx <= bounds.MaxX; cx += SyncChunkSize)
        {
            for (int cy = bounds.MinY; cy <= bounds.MaxY; cy += SyncChunkSize)
            {
                engine.SendTileSquare(
                    -1,
                    cx,
                    cy,
                    Math.Min(SyncChunkSize, bounds.MaxX - cx + 1),
                    Math.Min(SyncChunkSize, bounds.MaxY - cy + 1));
            }
        }
    }
}
