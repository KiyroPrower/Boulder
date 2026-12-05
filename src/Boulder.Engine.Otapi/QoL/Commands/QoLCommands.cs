using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Handlers;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Sdk;
using Boulder.Sdk.Commands;

namespace Boulder.Engine.Otapi.QoL.Commands;

public sealed class QoLCommands
{
    public const string PermissionUse = "smartqol.use";
    public const string PermissionEvent = "smartqol.admin.event";
    public const string PermissionSpawn = "smartqol.admin.spawn";
    public const string PermissionBuild = "smartqol.admin.build";
    public const string PermissionReload = "smartqol.admin.reload";

    private const string UsageHelp =
        "/qol <status|find|locate|radar|world|heal|bosses|census|magnet|graves|stations|keepbuffs|infbuffs|teamshare|doors|replant|arena|critters|spawn|hellevator|cancelevent|reload>";

    private readonly QoLHostContext _context;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;
    private readonly Func<long> _getTick;
    private readonly Func<SmartSleepHandler?> _getSleepHandler;
    private readonly Func<ChestFinderHandler?> _getChestFinder;
    private readonly Func<ChecklistHandler?> _getChecklist;
    private readonly Func<BossEventHandler?> _getBossEvents;
    private readonly Func<SpawnRateHandler?> _getSpawnRate;
    private readonly Func<RadarWorldHandler?> _getRadarWorld;
    private readonly Func<PortableNurseHandler?> _getPortableNurse;
    private readonly Func<StructureLocatorHandler?> _getStructureLocator;
    private readonly Func<HellevatorHandler?> _getHellevator;
    private readonly Func<bool> _reloadConfig;
    private readonly Dictionary<string, Action<CommandContext>> _subcommands;

    public QoLCommands(
        QoLHostContext context,
        Func<QoLSettings> getConfig,
        Func<int, PlayerQoLState?> getPlayerState,
        Func<long> getTick,
        Func<SmartSleepHandler?> getSleepHandler,
        Func<ChestFinderHandler?> getChestFinder,
        Func<ChecklistHandler?> getChecklist,
        Func<BossEventHandler?> getBossEvents,
        Func<SpawnRateHandler?> getSpawnRate,
        Func<RadarWorldHandler?> getRadarWorld,
        Func<PortableNurseHandler?> getPortableNurse,
        Func<StructureLocatorHandler?> getStructureLocator,
        Func<HellevatorHandler?> getHellevator,
        Func<bool> reloadConfig)
    {
        _context = context;
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
        _getTick = getTick;
        _getSleepHandler = getSleepHandler;
        _getChestFinder = getChestFinder;
        _getChecklist = getChecklist;
        _getBossEvents = getBossEvents;
        _getSpawnRate = getSpawnRate;
        _getRadarWorld = getRadarWorld;
        _getPortableNurse = getPortableNurse;
        _getStructureLocator = getStructureLocator;
        _getHellevator = getHellevator;
        _reloadConfig = reloadConfig;
        _subcommands = BuildSubcommandTable();
    }

    [Command(
        "qol",
        Aliases = ["smartqol"],
        Permission = "",
        Description = "SmartQoL v2.2 hub. Usage: " + UsageHelp,
        Usage = UsageHelp)]
    public async ValueTask OnQoLCommandAsync(CommandContext ctx)
    {
        if (_context.Dispatcher is { } dispatcher)
        {
            await dispatcher.InvokeOnMainThreadAsync(() => DispatchSubcommand(ctx), ctx.CancellationToken).ConfigureAwait(false);
            return;
        }

        DispatchSubcommand(ctx);
    }

    private Dictionary<string, Action<CommandContext>> BuildSubcommandTable()
    {
        var map = new Dictionary<string, Action<CommandContext>>(StringComparer.OrdinalIgnoreCase);

        void Bind(Action<CommandContext> handler, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                map[names[i]] = handler;
            }
        }

        Bind(HandleStatus, "status");
        Bind(HandleFind, "find", "search", "wmi");
        Bind(HandleLocate, "locate", "loc");
        Bind(HandleRadar, "radar", "rare");
        Bind(HandleWorld, "world", "info");
        Bind(HandleHeal, "heal", "nurse");
        Bind(HandleBosses, "bosses", "boss");
        Bind(HandleCensus, "census", "npcs");
        Bind(HandleMagnet, "magnet");
        Bind(HandleGraves, "graves", "tombstones");
        Bind(HandleStations, "stations", "buffs");
        Bind(HandleKeepBuffs, "keepbuffs", "deathbuffs", "potions");
        Bind(HandleInfiniteBuffs, "infbuffs", "infinite");
        Bind(HandleTeamShare, "teamshare", "share");
        Bind(HandleAutoDoors, "doors", "autodoor");
        Bind(HandleAutoReplant, "replant", "trees");
        Bind(HandlePortableArena, "arena", "campfire");
        Bind(HandleCritters, "critters", "critter");
        Bind(HandleSpawnRate, "spawn", "spawnrate");
        Bind(HandleHellevator, "hellevator", "instavator");
        Bind(HandleCancelEvent, "cancelevent", "stopevent");
        Bind(HandleReload, "reload");

        return map;
    }

    private void DispatchSubcommand(CommandContext ctx)
    {
        string sub = ctx.Args.Count > 0 ? ctx.Args[0] : "status";
        if (_subcommands.TryGetValue(sub, out Action<CommandContext>? handler))
        {
            handler(ctx);
            return;
        }

        ctx.ReplyError("Invalid subcommand. Usage: " + UsageHelp);
    }

    private void HandleStatus(CommandContext ctx)
    {
        if (!SmartQoLHelpers.HasPermissionOrConsole(ctx.Sender, PermissionUse) &&
            !SmartQoLHelpers.HasPermissionOrConsole(ctx.Sender, PermissionReload))
        {
            ctx.ReplyError("You do not have permission to check SmartQoL status.");
            return;
        }

        QoLSettings cfg = _getConfig();
        SmartSleepHandler? sleep = _getSleepHandler();
        SpawnRateHandler? spawn = _getSpawnRate();

        ctx.ReplyInfo(
            $"[SmartQoL v2.2] Core — BossRecap: {OnOff(cfg.Combat.EnableBossRecap)} | LootMagnet: {OnOff(cfg.LootAndBuffs.EnableLootMagnet)} | " +
            $"StationAura: {OnOff(cfg.LootAndBuffs.EnableStationAura)} | AntiTombstone: {OnOff(cfg.World.EnableAntiTombstone)} | " +
            $"SmartSleep: {OnOff(cfg.World.EnableSmartSleep)} ({cfg.World.SleepSpeedMultiplier}x) | KeepBuffs: {OnOff(cfg.LootAndBuffs.EnableKeepBuffsOnDeath)}");

        ctx.ReplyInfo(
            $"[SmartQoL v2.2] World — InfBuffs({cfg.LootAndBuffs.InfiniteBuffStackThreshold}+): {OnOff(cfg.LootAndBuffs.EnableInfinitePotionBuffs)} | " +
            $"NoEvilSpread: {OnOff(cfg.World.ProtectTownsFromBiomeSpread)} | ImmortalNPCs: {OnOff(cfg.NpcsAndSpawns.EnableImmortalTownNpcs)} | " +
            $"FastNPCs: {OnOff(cfg.NpcsAndSpawns.EnableFastTownNpcArrival)} | FastTrees: {OnOff(cfg.World.EnableFastSaplingGrowth)} | " +
            $"BonusLoot: {OnOff(cfg.Combat.EnableBonusMobLoot)} ({cfg.Combat.BonusMobLootChance * 100f:0}%) | ExplosionShield: {OnOff(cfg.World.EnableExplosionShield)}");

        ctx.ReplyInfo(
            $"[SmartQoL v2.2] Utility — PortableNurse: {OnOff(cfg.Combat.EnablePortableNurse)} | Locator: {OnOff(cfg.Tools.EnableStructureLocator)} | " +
            $"Hellevator: {OnOff(cfg.Tools.EnableHellevatorBuilder)} | SpawnMode: {(spawn?.CurrentMode.ToString() ?? "Normal")} | Stars: {cfg.World.FallenStarMultiplier:0.#}x");

        if (sleep is not null && cfg.World.EnableSmartSleep && sleep.OnlineCount > 0)
        {
            ctx.ReplyInfo(
                $"[SmartQoL] Sleep Status: {sleep.SleepingCount}/{sleep.OnlineCount} sleeping (need {sleep.RequiredCount}, active: {(sleep.IsAccelerating ? "Yes" : "No")})");
        }

        if (ctx.Player is { } player && _getPlayerState(player.Index) is { } state)
        {
            ctx.ReplyInfo(
                $"[SmartQoL] Your Toggles — Magnet: {state.MagnetMode} | Graves: {OnOff(state.BlockTombstones)} | " +
                $"Stations: {OnOff(state.StationAuraEnabled)} | KeepBuffs: {OnOff(state.KeepBuffsOnDeath)} | " +
                $"InfBuffs: {OnOff(state.InfiniteBuffsEnabled)} | TeamShare: {OnOff(state.TeamBuffShareEnabled)} | " +
                $"Doors: {OnOff(state.AutoDoorsEnabled)} | Replant: {OnOff(state.AutoReplantEnabled)} | " +
                $"Arena: {OnOff(state.PortableArenaBuffsEnabled)} | Critters: {OnOff(state.CritterProtectionEnabled)}");
        }
    }

    private void HandleFind(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionUse, "You do not have permission to use /qol find."))
        {
            return;
        }

        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Usage: /qol find <item name or ID>");
            return;
        }

        string query = ctx.JoinArgs(1);
        _getChestFinder()?.FindItemInChests(ctx.Sender, ctx.Player, query);
    }

    private void HandleLocate(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionUse, "You do not have permission to use /qol locate."))
        {
            return;
        }

        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Usage: /qol locate <crystal|lifefruit|bulb|shadoworb|altar|larva|shimmer|temple>");
            return;
        }

        _getStructureLocator()?.LocateTarget(ctx.Sender, ctx.Player, ctx.Args[1], _getTick());
    }

    private void HandleHeal(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionUse, "You do not have permission to use /qol heal."))
        {
            return;
        }

        _getPortableNurse()?.TryHealPlayer(ctx.Sender, ctx.Player, _getTick());
    }

    private void HandleRadar(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionUse, "You do not have permission to use /qol radar."))
        {
            return;
        }

        _getRadarWorld()?.SendRareRadar(ctx.Sender, ctx.Player);
    }

    private void HandleWorld(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionUse, "You do not have permission to use /qol world."))
        {
            return;
        }

        _getRadarWorld()?.SendWorldInfo(ctx.Sender);
    }

    private void HandleBosses(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionUse, "You do not have permission to use /qol bosses."))
        {
            return;
        }

        string? filter = ctx.Args.Count >= 2 ? ctx.Args[1] : null;
        _getChecklist()?.SendBossChecklist(ctx.Sender, filter);
    }

    private void HandleCensus(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionUse, "You do not have permission to use /qol census."))
        {
            return;
        }

        _getChecklist()?.SendTownNpcCensus(ctx.Sender);
    }

    private void HandleMagnet(CommandContext ctx)
    {
        if (!ValidatePersonalToggle(ctx, _getConfig().LootAndBuffs.EnableLootMagnet, "Loot Magnet", out PlayerQoLState? state))
        {
            return;
        }

        if (!TryResolveMagnetMode(ctx, state!.MagnetMode, out MagnetMode nextMode))
        {
            ctx.ReplyError("Usage: /qol magnet [all|coins|off]");
            return;
        }

        state.MagnetMode = nextMode;
        ctx.ReplySuccess($"[SmartQoL] Loot Magnet set to: {nextMode} (throw grace: {_getConfig().LootAndBuffs.ThrowGraceSeconds}s).");
    }

    private void HandleGraves(CommandContext ctx) =>
        HandleBooleanToggle(
            ctx,
            _getConfig().World.EnableAntiTombstone,
            "Anti-Tombstone Shield",
            "Usage: /qol graves [on|off]",
            s => s.BlockTombstones,
            (s, v) => s.BlockTombstones = v,
            "[SmartQoL] Anti-Tombstone Shield ENABLED.",
            "[SmartQoL] Anti-Tombstone Shield DISABLED.");

    private void HandleStations(CommandContext ctx) =>
        HandleBooleanToggle(
            ctx,
            _getConfig().LootAndBuffs.EnableStationAura,
            "Auto-Station Buff Aura",
            "Usage: /qol stations [on|off]",
            s => s.StationAuraEnabled,
            (s, v) => s.StationAuraEnabled = v,
            "[SmartQoL] Auto-Station Buff Aura ENABLED.",
            "[SmartQoL] Auto-Station Buff Aura DISABLED.");

    private void HandleKeepBuffs(CommandContext ctx) =>
        HandleBooleanToggle(
            ctx,
            _getConfig().LootAndBuffs.EnableKeepBuffsOnDeath,
            "Keep Buffs on Death",
            "Usage: /qol keepbuffs [on|off]",
            s => s.KeepBuffsOnDeath,
            (s, v) => s.KeepBuffsOnDeath = v,
            "[SmartQoL] Keep Buffs on Death ENABLED.",
            "[SmartQoL] Keep Buffs on Death DISABLED.");

    private void HandleInfiniteBuffs(CommandContext ctx) =>
        HandleBooleanToggle(
            ctx,
            _getConfig().LootAndBuffs.EnableInfinitePotionBuffs,
            "30-Stack Infinite Potion Buffs",
            "Usage: /qol infbuffs [on|off]",
            s => s.InfiniteBuffsEnabled,
            (s, v) => s.InfiniteBuffsEnabled = v,
            $"[SmartQoL] Infinite Potion Buffs ({_getConfig().LootAndBuffs.InfiniteBuffStackThreshold}+ stack) ENABLED.",
            "[SmartQoL] Infinite Potion Buffs DISABLED.");

    private void HandleTeamShare(CommandContext ctx) =>
        HandleBooleanToggle(
            ctx,
            _getConfig().LootAndBuffs.EnableTeamBuffShare,
            "Team Buff Sharing",
            "Usage: /qol teamshare [on|off]",
            s => s.TeamBuffShareEnabled,
            (s, v) => s.TeamBuffShareEnabled = v,
            "[SmartQoL] Team Buff Sharing ENABLED.",
            "[SmartQoL] Team Buff Sharing DISABLED.");

    private void HandleAutoDoors(CommandContext ctx) =>
        HandleBooleanToggle(
            ctx,
            _getConfig().World.EnableAutoDoors,
            "Auto-Open/Close Doors",
            "Usage: /qol doors [on|off]",
            s => s.AutoDoorsEnabled,
            (s, v) => s.AutoDoorsEnabled = v,
            "[SmartQoL] Auto-Open & Auto-Close Doors ENABLED.",
            "[SmartQoL] Auto-Open & Auto-Close Doors DISABLED.");

    private void HandleAutoReplant(CommandContext ctx) =>
        HandleBooleanToggle(
            ctx,
            _getConfig().World.EnableAutoReplant,
            "Auto-Replant Trees & Gemtrees",
            "Usage: /qol replant [on|off]",
            s => s.AutoReplantEnabled,
            (s, v) => s.AutoReplantEnabled = v,
            "[SmartQoL] Auto-Replant Trees & Gemtrees ENABLED.",
            "[SmartQoL] Auto-Replant Trees & Gemtrees DISABLED.");

    private void HandlePortableArena(CommandContext ctx) =>
        HandleBooleanToggle(
            ctx,
            _getConfig().LootAndBuffs.EnablePortableArenaBuffs,
            "Portable Arena Buffs",
            "Usage: /qol arena [on|off]",
            s => s.PortableArenaBuffsEnabled,
            (s, v) => s.PortableArenaBuffsEnabled = v,
            "[SmartQoL] Portable Arena Buffs (Campfire/Heart Lantern/Star/Sunflower/Bast) ENABLED.",
            "[SmartQoL] Portable Arena Buffs DISABLED.");

    private void HandleCritters(CommandContext ctx) =>
        HandleBooleanToggle(
            ctx,
            _getConfig().NpcsAndSpawns.EnableCritterProtection,
            "Critter Companionship Shield",
            "Usage: /qol critters [on|off]",
            s => s.CritterProtectionEnabled,
            (s, v) => s.CritterProtectionEnabled = v,
            "[SmartQoL] Critter Companionship Shield ENABLED (friendly critters are protected from accidental hits).",
            "[SmartQoL] Critter Companionship Shield DISABLED.");

    private void HandleHellevator(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionBuild, "You do not have permission to build hellevators (requires smartqol.admin.build)."))
        {
            return;
        }

        int? width = null;
        if (ctx.Args.Count >= 2)
        {
            if (!int.TryParse(ctx.Args[1], out int parsed) || parsed < 2 || parsed > 5)
            {
                ctx.ReplyError("Usage: /qol hellevator [width: 2-5]");
                return;
            }

            width = parsed;
        }

        _getHellevator()?.StartHellevator(ctx.Sender, ctx.Player, width);
    }

    private void HandleSpawnRate(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionSpawn, "You do not have permission to change spawn rates (requires smartqol.admin.spawn)."))
        {
            return;
        }

        if (!_getConfig().NpcsAndSpawns.EnableSpawnRateControl)
        {
            ctx.ReplyInfo("[SmartQoL] Spawn Rate Control is disabled in configuration.");
            return;
        }

        SpawnRateHandler? spawn = _getSpawnRate();
        if (spawn is null)
        {
            return;
        }

        if (ctx.Args.Count < 2)
        {
            ctx.ReplyInfo($"[SmartQoL] Current Spawn Rate Mode: {spawn.CurrentMode}. Usage: /qol spawn <normal|peace|battle|zerg>");
            return;
        }

        if (!TryParseSpawnRateMode(ctx.Args[1], out SpawnRateMode next))
        {
            ctx.ReplyError("Usage: /qol spawn <normal|peace|battle|zerg>");
            return;
        }

        spawn.SetMode(next, ctx.Sender);
    }

    private void HandleCancelEvent(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionEvent, "You do not have permission to cancel world events (requires smartqol.admin.event)."))
        {
            return;
        }

        _getBossEvents()?.CancelActiveEvents(ctx.Sender);
    }

    private void HandleReload(CommandContext ctx)
    {
        if (!RequirePermission(ctx, PermissionReload, "You do not have permission to reload SmartQoL."))
        {
            return;
        }

        if (_reloadConfig())
        {
            ctx.ReplySuccess("[SmartQoL] Configuration reloaded successfully.");
        }
        else
        {
            ctx.ReplyError("[SmartQoL] Failed to reload configuration. Check the server console.");
        }
    }

    private void HandleBooleanToggle(
        CommandContext ctx,
        bool serverEnabled,
        string featureName,
        string usage,
        Func<PlayerQoLState, bool> getter,
        Action<PlayerQoLState, bool> setter,
        string enabledMessage,
        string disabledMessage)
    {
        if (!ValidatePersonalToggle(ctx, serverEnabled, featureName, out PlayerQoLState? state))
        {
            return;
        }

        if (!ResolveToggle(ctx, getter(state!), usage, out bool next))
        {
            return;
        }

        setter(state!, next);
        ctx.ReplySuccess(next ? enabledMessage : disabledMessage);
    }

    private bool ValidatePersonalToggle(CommandContext ctx, bool serverEnabled, string featureName, out PlayerQoLState? state)
    {
        state = null;
        if (!SmartQoLHelpers.HasPermissionOrConsole(ctx.Sender, PermissionUse))
        {
            ctx.ReplyError($"You do not have permission to toggle {featureName}.");
            return false;
        }

        if (ctx.Player is not { } player)
        {
            ctx.ReplyError("This subcommand can only be used in-game.");
            return false;
        }

        if (!serverEnabled)
        {
            ctx.ReplyInfo($"[SmartQoL] {featureName} is disabled on this server.");
            return false;
        }

        state = _getPlayerState(player.Index);
        if (state is null)
        {
            ctx.ReplyError("[SmartQoL] Could not load your QoL state.");
            return false;
        }

        return true;
    }

    private static bool RequirePermission(CommandContext ctx, string permission, string deniedMessage)
    {
        if (SmartQoLHelpers.HasPermissionOrConsole(ctx.Sender, permission))
        {
            return true;
        }

        ctx.ReplyError(deniedMessage);
        return false;
    }

    private static bool TryResolveMagnetMode(CommandContext ctx, MagnetMode current, out MagnetMode nextMode)
    {
        if (ctx.Args.Count < 2)
        {
            nextMode = current switch
            {
                MagnetMode.Off => MagnetMode.CoinsOnly,
                MagnetMode.CoinsOnly => MagnetMode.All,
                _ => MagnetMode.Off
            };
            return true;
        }

        switch (ctx.Args[1].ToLowerInvariant())
        {
            case "all":
            case "on":
            case "loot":
                nextMode = MagnetMode.All;
                return true;
            case "coins":
            case "coin":
            case "pickups":
                nextMode = MagnetMode.CoinsOnly;
                return true;
            case "off":
            case "none":
            case "disable":
                nextMode = MagnetMode.Off;
                return true;
            default:
                nextMode = current;
                return false;
        }
    }

    private static bool TryParseSpawnRateMode(string raw, out SpawnRateMode mode)
    {
        switch (raw.ToLowerInvariant())
        {
            case "normal":
            case "default":
            case "off":
                mode = SpawnRateMode.Normal;
                return true;
            case "peace":
            case "zen":
            case "calm":
                mode = SpawnRateMode.Peace;
                return true;
            case "battle":
            case "farm":
                mode = SpawnRateMode.Battle;
                return true;
            case "zerg":
            case "max":
                mode = SpawnRateMode.Zerg;
                return true;
            default:
                mode = SpawnRateMode.Normal;
                return false;
        }
    }

    private static bool ResolveToggle(CommandContext ctx, bool current, string usage, out bool result)
    {
        if (ctx.Args.Count < 2)
        {
            result = !current;
            return true;
        }

        switch (ctx.Args[1].ToLowerInvariant())
        {
            case "on":
            case "true":
            case "1":
            case "enable":
                result = true;
                return true;
            case "off":
            case "false":
            case "0":
            case "disable":
                result = false;
                return true;
            default:
                ctx.ReplyError(usage);
                result = current;
                return false;
        }
    }

    private static string OnOff(bool flag) => flag ? "ON" : "OFF";
}
