using System.Collections.Concurrent;
using Boulder.Engine.Api;
using Boulder.Engine.Otapi.Essentials.Storage;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Terraria;

namespace Boulder.Engine.Otapi.Essentials.Commands;

internal sealed class NavigationCommands
{
    private readonly BoulderEssentialsService _plugin;
    private readonly ConcurrentDictionary<int, (int RequesterIndex, DateTimeOffset ExpiresUtc)> _tpaRequests = new();

    internal NavigationCommands(BoulderEssentialsService plugin) => _plugin = plugin;

    [Command(
        "delhome",
        Permission = EssentialsPermissions.HomeDelete,
        Description = "Deletes one of your home points.",
        Usage = "/delhome [home name]",
        PlayerOnly = true)]
    public async Task DeleteHomeAsync(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        IBoulderPlayer? player = ctx.Player;
        if (context is null || player is null)
        {
            return;
        }

        if (ctx.Args.Count > 1)
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /delhome <home name>");
            return;
        }

        string homeName = ctx.Args.Count == 1 ? ctx.Args[0] : "home";
        bool deleted = await _plugin.Homes
            .DeleteHomeAsync(context.Storage, _plugin.GetWorldKey(), player, homeName, ctx.CancellationToken)
            .ConfigureAwait(false);

        if (deleted)
        {
            ctx.ReplySuccess($"Deleted your home '{homeName}'.");
        }
        else
        {
            ctx.ReplyError($"Invalid home '{homeName}'!");
        }
    }

    [Command(
        "sethome",
        Description = "Sets or updates one of your home points.",
        Usage = "/sethome [home name]",
        PlayerOnly = true)]
    public async Task SetHomeAsync(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        IBoulderPlayer? player = ctx.Player;
        if (context is null || player is null)
        {
            return;
        }

        if (!EssentialsPermissions.HasHomeSetPermission(player))
        {
            ctx.ReplyError($"Missing permission '{EssentialsPermissions.HomeSet}' for command '/sethome'.");
            return;
        }

        if (ctx.Args.Count > 1)
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /sethome <home name>");
            return;
        }

        string homeName = ctx.Args.Count == 1 ? ctx.Args[0] : "home";
        HomePoint? existing = _plugin.Homes.GetHome(player, homeName);
        if (existing is null)
        {
            int limit = EssentialsPermissions.GetHomeLimit(player);
            if (_plugin.Homes.GetAll(player).Count >= limit)
            {
                ctx.ReplyError("You have reached your home limit!");
                return;
            }
        }

        WorldPoint pos = _plugin.GetPlayerWorldPosition(player);
        var entry = new HomePoint { Name = homeName, X = pos.X, Y = pos.Y };
        bool updated = await _plugin.Homes
            .SetHomeAsync(context.Storage, _plugin.GetWorldKey(), player, entry, ctx.CancellationToken)
            .ConfigureAwait(false);

        ctx.ReplySuccess(updated
            ? $"Updated your home '{homeName}'."
            : $"Set your home '{homeName}'.");
    }

    [Command(
        "myhome",
        Permission = EssentialsPermissions.HomeTp,
        Description = "Teleports you to one of your home points or lists them with -list.",
        Usage = "/myhome [home name|-list]",
        PlayerOnly = true)]
    public void MyHome(CommandContext ctx)
    {
        IBoulderPlayer? player = ctx.Player;
        if (player is null)
        {
            return;
        }

        if (ctx.Args.Count > 1)
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /myhome <home name>");
            return;
        }

        if (ctx.Args.Count == 1 &&
            (string.Equals(ctx.Args[0], "-l", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(ctx.Args[0], "-list", StringComparison.OrdinalIgnoreCase)))
        {
            IReadOnlyList<HomePoint> homes = _plugin.Homes.GetAll(player);
            ctx.ReplyInfo(homes.Count == 0
                ? "You have no homes set."
                : $"List of homes: {string.Join(", ", homes.Select(h => h.Name))}");
            return;
        }

        string homeName = ctx.Args.Count == 1 ? ctx.Args[0] : "home";
        HomePoint? home = _plugin.Homes.GetHome(player, homeName);
        if (home is null)
        {
            ctx.ReplyError($"Invalid home '{homeName}'!");
            return;
        }

        _plugin.RecordBackPosition(player);
        _plugin.TeleportPlayer(player, home.X, home.Y);
        ctx.ReplySuccess($"Teleported you to your home '{homeName}'.");
    }

    [Command(
        "tpallow",
        Permission = EssentialsPermissions.TpAllow,
        Description = "Manages whether others can teleport to you.",
        Usage = "/tpallow [on|off]",
        PlayerOnly = true)]
    public async Task TpAllowAsync(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        IBoulderPlayer? player = ctx.Player;
        if (context is null || player is null)
        {
            return;
        }

        bool isAllowed;
        if (ctx.Args.Count == 0)
        {
            isAllowed = await _plugin.TpAllows
                .ToggleAsync(context.Storage, player, ctx.CancellationToken)
                .ConfigureAwait(false);
        }
        else if (ctx.Args.Count == 1 && TryParseToggle(ctx.Args[0], out bool explicitValue))
        {
            await _plugin.TpAllows
                .SetAsync(context.Storage, player, explicitValue, ctx.CancellationToken)
                .ConfigureAwait(false);
            isAllowed = explicitValue;
        }
        else
        {
            ctx.ReplyError("Invalid syntax! Proper syntax: /tpallow [on|off]");
            return;
        }

        ctx.ReplySuccess($"Your teleport status has been toggled to: {(isAllowed ? "Allowed" : "Denied")}");
    }

    [Command(
        "ruler",
        Permission = EssentialsPermissions.Ruler,
        Description = "Measures the distance between two blocks.",
        Usage = "/ruler [1|2]",
        PlayerOnly = true)]
    public void Ruler(CommandContext ctx)
    {
        IBoulderPlayer? player = ctx.Player;
        if (player is null)
        {
            return;
        }

        PlayerSessionState session = _plugin.GetPlayerSession(player.Index);
        if (ctx.Args.Count == 0)
        {
            if (!session.TryGetRulerPoints(out TilePoint p1, out TilePoint p2))
            {
                ctx.ReplyError("Ruler points are not set up!");
                return;
            }

            int dx = Math.Abs(p1.X - p2.X);
            int dy = Math.Abs(p1.Y - p2.Y);
            double cartesian = Math.Sqrt((dx * dx) + (dy * dy));
            ctx.ReplyInfo($"Distances: X: {dx}, Y: {dy}, Cartesian: {cartesian:N3}");
            return;
        }

        if (ctx.Args.Count == 1 && ctx.Args[0] == "1")
        {
            session.AwaitingRulerPoint = 1;
            ctx.ReplyInfo("Modify a block to set the first ruler point.");
            return;
        }

        if (ctx.Args.Count == 1 && ctx.Args[0] == "2")
        {
            session.AwaitingRulerPoint = 2;
            ctx.ReplyInfo("Modify a block to set the second ruler point.");
            return;
        }

        ctx.ReplyError("Invalid syntax! Proper syntax: /ruler [1/2]");
    }

    [Command(
        "eback",
        Aliases = ["b"],
        Permission = EssentialsPermissions.TpBack,
        Description = "Teleports you back to your previous position after dying or teleporting.",
        Usage = "/eback [steps]",
        PlayerOnly = true)]
    public void Back(CommandContext ctx)
    {
        IBoulderPlayer? player = ctx.Player;
        if (player is null)
        {
            return;
        }

        if (!TryParsePositiveInt(ctx, "/eback [steps]", "number of steps", out int steps))
        {
            return;
        }

        PlayerSessionState session = _plugin.GetPlayerSession(player.Index);
        if (!session.TryPopBackHistory(steps, out WorldPoint target, out int actualSteps))
        {
            ctx.ReplyError("Could not teleport back!");
            return;
        }

        _plugin.TeleportPlayer(player, target.X, target.Y, suppressBackHistory: true);
        ctx.ReplySuccess($"Teleported back {actualSteps} step(s).");
    }

    private readonly record struct DirectionScanSpec(
        string Name,
        int DeltaX,
        int DeltaY,
        int StartOffsetX,
        int StartOffsetY,
        float PixelOffsetX,
        float PixelOffsetY,
        bool DetectSolidAfterEmpty);

    private static readonly DirectionScanSpec DownSpec = new("down", 0, 1, 0, 3, 0f, -10f, true);
    private static readonly DirectionScanSpec LeftSpec = new("left", -1, 0, 0, 0, 12f, 0f, false);
    private static readonly DirectionScanSpec RightSpec = new("right", 1, 0, 1, 0, 0f, 0f, false);
    private static readonly DirectionScanSpec UpSpec = new("up", 0, -1, 0, 0, 0f, 6f, false);

    [Command(
        "down",
        Permission = EssentialsPermissions.TpDown,
        Description = "Teleports you down through a layer of blocks.",
        Usage = "/down [levels]",
        PlayerOnly = true)]
    public Task DownAsync(CommandContext ctx) => ExecuteDirectionalTeleportAsync(ctx, DownSpec);

    [Command(
        "left",
        Permission = EssentialsPermissions.TpLeft,
        Description = "Teleports you left through a layer of blocks.",
        Usage = "/left [levels]",
        PlayerOnly = true)]
    public Task LeftAsync(CommandContext ctx) => ExecuteDirectionalTeleportAsync(ctx, LeftSpec);

    [Command(
        "right",
        Permission = EssentialsPermissions.TpRight,
        Description = "Teleports you right through a layer of blocks.",
        Usage = "/right [levels]",
        PlayerOnly = true)]
    public Task RightAsync(CommandContext ctx) => ExecuteDirectionalTeleportAsync(ctx, RightSpec);

    [Command(
        "up",
        Permission = EssentialsPermissions.TpUp,
        Description = "Teleports you up through a layer of blocks.",
        Usage = "/up [levels]",
        PlayerOnly = true)]
    public Task UpAsync(CommandContext ctx) => ExecuteDirectionalTeleportAsync(ctx, UpSpec);

    [Command(
        "spawn",
        Permission = EssentialsPermissions.TpSpawn,
        Description = "Teleports you to the world spawn point.",
        Usage = "/spawn",
        PlayerOnly = true)]
    public void Spawn(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        IBoulderPlayer? player = ctx.Player;
        if (context is null || player is null)
        {
            return;
        }

        WorldSummary world = context.Server.GetWorldSummary();
        _plugin.RecordBackPosition(player);
        _plugin.TeleportPlayer(player, world.SpawnX * 16f, world.SpawnY * 16f);
        ctx.ReplySuccess($"Teleported to world spawn (<{world.SpawnX}, {world.SpawnY}>).");
    }

    [Command(
        "tp",
        Permission = EssentialsPermissions.TpSelf,
        Description = "Teleports you to another player, or one player to another.",
        Usage = "/tp <player> [target]")]
    public void Teleport(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        if (context is null || ctx.Args.Count == 0 || ctx.Args.Count > 2)
        {
            ctx.ReplyError("Usage: /tp <player> [target]");
            return;
        }

        if (ctx.Args.Count == 1)
        {
            if (ctx.Player is not { } player)
            {
                ctx.ReplyError("Console usage: /tp <player> <target>");
                return;
            }

            IBoulderPlayer? dest = context.Server.FindPlayerByName(ctx.Args[0]);
            if (dest is null || !dest.IsConnected)
            {
                ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
                return;
            }

            if (!_plugin.TpAllows.IsTpAllowed(dest) && !player.HasPermission(EssentialsPermissions.TpOverride))
            {
                ctx.ReplyError($"'{dest.Name}' has teleportation disabled (/tpallow).");
                return;
            }

            _plugin.RecordBackPosition(player);
            _plugin.TeleportPlayer(player, dest.PositionX, dest.PositionY);
            ctx.ReplySuccess($"Teleported to '{dest.Name}'.");
            return;
        }

        if (!ctx.Sender.HasPermission(EssentialsPermissions.TpOthers))
        {
            ctx.ReplyError($"Missing permission '{EssentialsPermissions.TpOthers}' to teleport other players.");
            return;
        }

        IBoulderPlayer? source = context.Server.FindPlayerByName(ctx.Args[0]);
        IBoulderPlayer? target = context.Server.FindPlayerByName(ctx.Args[1]);
        if (source is null || !source.IsConnected || target is null || !target.IsConnected)
        {
            ctx.ReplyError("One or both specified players were not found.");
            return;
        }

        _plugin.RecordBackPosition(source);
        _plugin.TeleportPlayer(source, target.PositionX, target.PositionY);
        ctx.ReplySuccess($"Teleported '{source.Name}' to '{target.Name}'.");
    }

    [Command(
        "tpa",
        Permission = EssentialsPermissions.TpAsk,
        Description = "Sends a teleport request to another player.",
        Usage = "/tpa <player>",
        PlayerOnly = true)]
    public void TeleportAsk(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        IBoulderPlayer? requester = ctx.Player;
        if (context is null || requester is null)
        {
            return;
        }

        if (ctx.Args.Count != 1)
        {
            ctx.ReplyError("Usage: /tpa <player>");
            return;
        }

        IBoulderPlayer? target = context.Server.FindPlayerByName(ctx.Args[0]);
        if (target is null || !target.IsConnected)
        {
            ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
            return;
        }

        if (target.Index == requester.Index)
        {
            ctx.ReplyError("You cannot send a teleport request to yourself.");
            return;
        }

        if (!_plugin.TpAllows.IsTpAllowed(target) && !requester.HasPermission(EssentialsPermissions.TpOverride))
        {
            ctx.ReplyError($"'{target.Name}' has teleportation disabled (/tpallow).");
            return;
        }

        _tpaRequests[target.Index] = (requester.Index, DateTimeOffset.UtcNow.AddSeconds(60));
        ctx.ReplySuccess($"Teleport request sent to '{target.Name}' (expires in 60s).");
        target.SendInfo($"'{requester.Name}' wants to teleport to you. Type /tpaccept to accept or /tpdeny to decline.");
    }

    [Command(
        "tpaccept",
        Aliases = ["tpyes"],
        Permission = EssentialsPermissions.TpAsk,
        Description = "Accepts a pending /tpa request.",
        Usage = "/tpaccept",
        PlayerOnly = true)]
    public void TeleportAccept(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        IBoulderPlayer? target = ctx.Player;
        if (context is null || target is null)
        {
            return;
        }

        if (!_tpaRequests.TryRemove(target.Index, out var req) || req.ExpiresUtc < DateTimeOffset.UtcNow)
        {
            ctx.ReplyError("You have no pending teleport requests.");
            return;
        }

        IBoulderPlayer? requester = context.Server.GetPlayer(req.RequesterIndex);
        if (requester is null || !requester.IsConnected)
        {
            ctx.ReplyError("The requesting player is no longer online.");
            return;
        }

        _plugin.RecordBackPosition(requester);
        _plugin.TeleportPlayer(requester, target.PositionX, target.PositionY);
        requester.SendSuccess($"'{target.Name}' accepted your teleport request.");
        ctx.ReplySuccess($"Accepted teleport request from '{requester.Name}'.");
    }

    [Command(
        "tpdeny",
        Aliases = ["tpno"],
        Permission = EssentialsPermissions.TpAsk,
        Description = "Declines a pending /tpa request.",
        Usage = "/tpdeny",
        PlayerOnly = true)]
    public void TeleportDeny(CommandContext ctx)
    {
        EssentialsHostContext? context = _plugin.Context;
        IBoulderPlayer? target = ctx.Player;
        if (context is null || target is null)
        {
            return;
        }

        if (!_tpaRequests.TryRemove(target.Index, out var req) || req.ExpiresUtc < DateTimeOffset.UtcNow)
        {
            ctx.ReplyError("You have no pending teleport requests.");
            return;
        }

        IBoulderPlayer? requester = context.Server.GetPlayer(req.RequesterIndex);
        requester?.SendWarning($"'{target.Name}' declined your teleport request.");
        ctx.ReplyInfo("Teleport request declined.");
    }

    private async Task ExecuteDirectionalTeleportAsync(CommandContext ctx, DirectionScanSpec spec)
    {
        IBoulderPlayer? player = ctx.Player;
        IBoulderEngineAccess? engine = _plugin.Engine;
        if (player is null)
        {
            return;
        }

        if (engine is null)
        {
            ctx.ReplyError($"Could not teleport {spec.Name}: world tile engine is unavailable.");
            return;
        }

        if (!TryParsePositiveInt(ctx, $"/{spec.Name} [levels]", "number of levels", out int levels))
        {
            return;
        }

        (int movedLevels, float targetX, float targetY) = await _plugin
            .InvokeOnMainThreadAsync(
                () => ScanDirection(engine.Tiles, spec, player.TileX, player.TileY, levels),
                ctx.CancellationToken)
            .ConfigureAwait(false);

        if (movedLevels == 0)
        {
            ctx.ReplyError($"Could not teleport {spec.Name}!");
            return;
        }

        _plugin.RecordBackPosition(player);
        _plugin.TeleportPlayer(player, targetX, targetY);
        ctx.ReplySuccess($"Teleported {spec.Name} {movedLevels} level(s).");
    }

    private static (int Levels, float TargetX, float TargetY) ScanDirection(
        IGuardedTileAccess tiles,
        DirectionScanSpec spec,
        int tileX,
        int tileY,
        int levels)
    {
        int maxX = tiles.Width - 2;
        int maxY = tiles.Height - 3;
        if (maxX < 0 || maxY < 0)
        {
            return (0, 0f, 0f);
        }

        int x = Math.Clamp(tileX + spec.StartOffsetX, 0, maxX);
        int y = Math.Clamp(tileY + spec.StartOffsetY, 0, maxY);
        int bestX = x;
        int bestY = y;
        int currentLevel = 0;
        bool armed = false;

        while (currentLevel < levels && x >= 0 && x <= maxX && y >= 0 && y <= maxY)
        {
            bool isEmpty = IsPlayerBoxEmpty(tiles, x, y);
            bool armsState = spec.DetectSolidAfterEmpty ? isEmpty : !isEmpty;
            if (armsState)
            {
                armed = true;
            }
            else if (armed)
            {
                armed = false;
                currentLevel++;
                bestX = x;
                bestY = y;
            }

            x += spec.DeltaX;
            y += spec.DeltaY;
        }

        return (currentLevel, (16f * bestX) + spec.PixelOffsetX, (16f * bestY) + spec.PixelOffsetY);
    }

    private static bool IsPlayerBoxEmpty(IGuardedTileAccess tiles, int x, int y) =>
        IsTileEmpty(tiles.GetTile(x, y))
        && IsTileEmpty(tiles.GetTile(x + 1, y))
        && IsTileEmpty(tiles.GetTile(x, y + 1))
        && IsTileEmpty(tiles.GetTile(x + 1, y + 1))
        && IsTileEmpty(tiles.GetTile(x, y + 2))
        && IsTileEmpty(tiles.GetTile(x + 1, y + 2));

    private static bool IsTileEmpty(ITile? tile) =>
        tile is null || ((!tile.active() || !Main.tileSolid[tile.type]) && tile.liquid == 0);

    private static bool TryParsePositiveInt(CommandContext ctx, string usage, string label, out int value)
    {
        value = 1;
        if (ctx.Args.Count > 1)
        {
            ctx.ReplyError($"Invalid syntax! Proper syntax: {usage}");
            return false;
        }

        if (ctx.Args.Count == 1 && (!int.TryParse(ctx.Args[0], out value) || value <= 0))
        {
            ctx.ReplyError($"Invalid {label} '{ctx.Args[0]}'!");
            return false;
        }

        return true;
    }

    private static bool TryParseToggle(string arg, out bool enabled)
    {
        if (arg.Equals("on", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("true", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("allow", StringComparison.OrdinalIgnoreCase))
        {
            enabled = true;
            return true;
        }

        if (arg.Equals("off", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("false", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("deny", StringComparison.OrdinalIgnoreCase))
        {
            enabled = false;
            return true;
        }

        enabled = false;
        return false;
    }
}
