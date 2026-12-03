using System.Collections.Concurrent;
using System.Reflection;
using Boulder.Engine.Api;
using Boulder.Hooking;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Chat;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.NetModules;
using Terraria.GameContent.Tile_Entities;
using Terraria.Localization;
using Terraria.Net;

namespace Boulder.Plugin.AdditionalPylons;

public sealed class AdditionalPylonsPlugin : BoulderPluginBase
{
    public const string PermissionBypass = "additionalpylons.bypass";
    public const string PermissionAdmin = "additionalpylons.admin";

    private const byte DefaultPylonEntityTypeId = 7;
    private const int PylonTileWidth = 3;
    private const int PylonTileHeight = 4;
    private const int TeleportStylePylon = 9;
    private const ushort LihzahrdBrickWallUnsafe = 87;

    // Track the actual held item, including denied types, to handle direct pylon-to-pylon
    // switches without repeating limit messages on every player update.
    private readonly ConcurrentDictionary<int, int> _playersHoldingPylon = new();
    private readonly List<IMethodHookHandle> _hookHandles = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private AdditionalPylonsConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.additionalpylons",
        "AdditionalPylons",
        new Version(1, 2, 1),
        "Stealownz, GanDiXiEn (肝帝熙恩)",
        "Customize the placement limit for each pylon type, with options to bypass town NPC and biome requirements.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        LoadConfiguration(context);
        InstallPylonHooks(context);

        if (context.PacketService is not null)
        {
            context.PacketService.RegisterFilter(Metadata.Id, OnPacketFilter, priority: 100);
        }
        else
        {
            context.Logger.LogWarning("IPacketService is unavailable; pylon placement bypass packets will not be intercepted.");
        }

        context.Subscribe<PlayerMoveEvent>(OnPlayerMove);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "[AdditionalPylons] Enabled (NoTownEnvironment={NoTown}, TeleportFromAnywhere={FromAnywhere}).",
            _config.NoTownEnvironment,
            _config.TeleportFromAnywhere);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        int[] trackedPlayers = _playersHoldingPylon.Keys.ToArray();
        _playersHoldingPylon.Clear();

        IPluginContext? context = _context;
        if (context is not null && trackedPlayers.Length > 0)
        {
            RunMainThreadAware(context, () =>
            {
                foreach (int playerId in trackedPlayers)
                {
                    if (context.Server.GetPlayer(playerId)?.IsConnected == true)
                    {
                        SendPlayerPylonSystem(playerId, addPylons: true);
                    }
                }
            });
        }

        foreach (IMethodHookHandle handle in _hookHandles)
        {
            handle.Dispose();
        }

        _hookHandles.Clear();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "additionalpylons",
        Permission = PermissionAdmin,
        Description = "Shows AdditionalPylons status or reloads configuration with '/additionalpylons reload'.",
        Usage = "/additionalpylons [reload]")]
    public void AdditionalPylonsCommand(CommandContext ctx)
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
                    "[AdditionalPylons] Configuration reloaded (NoTownEnvironment={NoTown}, TeleportFromAnywhere={FromAnywhere}).",
                    _config.NoTownEnvironment,
                    _config.TeleportFromAnywhere);
                ctx.ReplySuccess(
                    $"[AdditionalPylons] Configuration reloaded (NoTownEnvironment: {_config.NoTownEnvironment}, TeleportFromAnywhere: {_config.TeleportFromAnywhere}).");
            }
            catch (Exception ex)
            {
                context.Logger.LogError(ex, "[AdditionalPylons] Failed to reload configuration.");
                ctx.ReplyError("[AdditionalPylons] Failed to reload configuration.");
            }

            return;
        }

        AdditionalPylonsConfig cfg = _config;
        ctx.ReplyInfo(
            $"[AdditionalPylons] NoTownEnvironment: {cfg.NoTownEnvironment} | TeleportFromAnywhere: {cfg.TeleportFromAnywhere}. Use '/additionalpylons reload' to reload.");
    }

    private void LoadConfiguration(IPluginContext context)
    {
        AdditionalPylonsConfig loaded = context.LoadConfig<AdditionalPylonsConfig>();
        context.SaveConfig(loaded);
        _config = loaded;
    }

    private void InstallPylonHooks(IPluginContext context)
    {
        IHookManager? hooks = context.Services.GetService<IHookManager>() ?? _engine?.Hooks;
        if (hooks is null)
        {
            context.Logger.LogWarning("IHookManager is unavailable; NoTownEnvironment and TeleportFromAnywhere hooks are disabled.");
            return;
        }

        RegisterPylonHook(
            hooks,
            nameof(TeleportPylonsSystem.DoesPylonHaveEnoughNPCsAroundIt),
            [typeof(TeleportPylonInfo), typeof(int)],
            new Func<Func<TeleportPylonsSystem, TeleportPylonInfo, int, bool>, TeleportPylonsSystem, TeleportPylonInfo, int, bool>(OnDoesPylonHaveEnoughNpcs),
            "Optionally bypass town NPC count requirement for pylons");

        RegisterPylonHook(
            hooks,
            nameof(TeleportPylonsSystem.DoesPylonAcceptTeleportation),
            [typeof(TeleportPylonInfo), typeof(Player)],
            new Func<Func<TeleportPylonsSystem, TeleportPylonInfo, Player, bool>, TeleportPylonsSystem, TeleportPylonInfo, Player, bool>(OnDoesPylonAcceptTeleportation),
            "Optionally bypass biome requirement for pylons");

        RegisterPylonHook(
            hooks,
            nameof(TeleportPylonsSystem.HandleTeleportRequest),
            [typeof(TeleportPylonInfo), typeof(int)],
            new Action<Action<TeleportPylonsSystem, TeleportPylonInfo, int>, TeleportPylonsSystem, TeleportPylonInfo, int>(OnHandleTeleportRequest),
            "Optionally allow teleporting to pylons from anywhere without standing near one");
    }

    private void RegisterPylonHook(
        IHookManager hooks,
        string methodName,
        Type[] parameterTypes,
        Delegate detour,
        string description)
    {
        MethodInfo? target = typeof(TeleportPylonsSystem).GetMethod(
            methodName,
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            parameterTypes,
            modifiers: null);

        if (target is null)
        {
            _context?.Logger.LogWarning("Could not find TeleportPylonsSystem.{Method} on this Terraria build.", methodName);
            return;
        }

        IMethodHookHandle handle = hooks.AddOnHook(
            Metadata.Id,
            target,
            detour,
            new HookOptions { Description = description });
        _hookHandles.Add(handle);
    }

    private bool OnDoesPylonHaveEnoughNpcs(
        Func<TeleportPylonsSystem, TeleportPylonInfo, int, bool> orig,
        TeleportPylonsSystem self,
        TeleportPylonInfo info,
        int necessaryNpcCount)
    {
        if (_config.NoTownEnvironment && Main.netMode == 2 && PylonLimits.IsKnownPylon(info))
        {
            return true;
        }

        return orig(self, info, necessaryNpcCount);
    }

    private bool OnDoesPylonAcceptTeleportation(
        Func<TeleportPylonsSystem, TeleportPylonInfo, Player, bool> orig,
        TeleportPylonsSystem self,
        TeleportPylonInfo info,
        Player player)
    {
        if (_config.NoTownEnvironment && Main.netMode == 2 && PylonLimits.IsKnownPylon(info))
        {
            return true;
        }

        return orig(self, info, player);
    }

    // Replicates Terraria 1.4.6.1 HandleTeleportRequest minus the two proximity checks while still
    // invoking the public NPC/biome methods so NoTownEnvironment hooks remain in effect.
    private void OnHandleTeleportRequest(
        Action<TeleportPylonsSystem, TeleportPylonInfo, int> orig,
        TeleportPylonsSystem self,
        TeleportPylonInfo info,
        int playerIndex)
    {
        if (Main.netMode != 2 || !_config.TeleportFromAnywhere || (uint)playerIndex >= (uint)Main.player.Length)
        {
            orig(self, info, playerIndex);
            return;
        }

        Player player = Main.player[playerIndex];
        string? denyKey = ValidateDestinationPylon(self, info, player)
            ?? ValidateAnySourcePylon(self, player);

        if (denyKey is not null)
        {
            if (denyKey.Length > 0)
            {
                ChatHelper.SendChatMessageToClient(NetworkText.FromKey(denyKey), ChatColors.ServerMessage, playerIndex);
            }

            _context?.Logger.LogInformation(
                "[AdditionalPylons] Pylon teleport denied for player {Player} ({Reason}).",
                player.name,
                denyKey);
            return;
        }

        ExecutePylonTeleport(player, info);
    }

    private static string? ValidateDestinationPylon(TeleportPylonsSystem self, TeleportPylonInfo info, Player player)
    {
        int neededNpcs = self.HowManyNPCsDoesPylonNeed(info, player);
        if (!self.DoesPylonHaveEnoughNPCsAroundIt(info, neededNpcs))
        {
            return "Net.CannotTeleportToPylonBecauseNotEnoughNPCs";
        }

        if (!NPC.downedPlantBoss
            && info.PositionInTiles.Y > Main.worldSurface
            && Framing.GetTileSafely(info.PositionInTiles.X, info.PositionInTiles.Y).wall == LihzahrdBrickWallUnsafe)
        {
            return "Net.CannotTeleportToPylonBecauseAccessingLihzahrdTempleEarly";
        }

        self._sceneMetrics.Scan(new SceneMetricsScanSettings
        {
            BiomeScanCenterPositionInWorld = info.PositionInTiles.ToWorldCoordinates()
        });

        return self.DoesPylonAcceptTeleportation(info, player)
            ? null
            : "Net.CannotTeleportToPylonBecauseNotMeetingBiomeRequirements";
    }

    private static string? ValidateAnySourcePylon(TeleportPylonsSystem self, Player player)
    {
        int stage = 0;
        for (int i = 0; i < self.Pylons.Count; i++)
        {
            TeleportPylonInfo pylon = self.Pylons[i];
            if (stage < 1)
            {
                stage = 1;
            }

            int neededNpcs = self.HowManyNPCsDoesPylonNeed(pylon, player);
            if (!self.DoesPylonHaveEnoughNPCsAroundIt(pylon, neededNpcs))
            {
                continue;
            }

            if (stage < 2)
            {
                stage = 2;
            }

            self._sceneMetrics.Scan(new SceneMetricsScanSettings
            {
                BiomeScanCenterPositionInWorld = pylon.PositionInTiles.ToWorldCoordinates()
            });

            if (self.DoesPylonAcceptTeleportation(pylon, player))
            {
                return null;
            }
        }

        return stage switch
        {
            1 => "Net.CannotTeleportToPylonBecauseNotEnoughNPCsAtCurrentPylon",
            2 => "Net.CannotTeleportToPylonBecauseNotMeetingBiomeRequirements",
            _ => "Net.CannotTeleportToPylonBecausePlayerIsNotNearAPylon"
        };
    }

    private void ExecutePylonTeleport(Player player, TeleportPylonInfo info)
    {
        Vector2 newPos = info.PositionInTiles.ToWorldCoordinates() - new Vector2(0f, player.HeightOffsetBoost);
        player.Teleport(newPos, TeleportStylePylon, (int)info.TypeOfPylon);
        player.velocity = Vector2.Zero;

        if (Main.netMode == 2)
        {
            RemoteClient.CheckSection(player.whoAmI, player.position);
            SendTeleportPacket(player.whoAmI, newPos, (int)info.TypeOfPylon);
        }

        _context?.Logger.LogInformation(
            "[AdditionalPylons] Player {Player} teleported via pylon network to ({X},{Y}) (type {Type}).",
            player.name,
            info.PositionInTiles.X,
            info.PositionInTiles.Y,
            (int)info.TypeOfPylon);
    }

    private void SendTeleportPacket(int playerIndex, Vector2 newPos, int pylonType)
    {
        if (_engine is not null)
        {
            _engine.SendNetMessage(
                (int)PacketId.Teleport,
                -1,
                -1,
                null,
                0,
                playerIndex,
                newPos.X,
                newPos.Y,
                TeleportStylePylon,
                0,
                pylonType);
            return;
        }

        NetMessage.SendData((int)PacketId.Teleport, -1, -1, null, 0, playerIndex, newPos.X, newPos.Y, TeleportStylePylon, 0, pylonType);
    }

    private bool OnPacketFilter(
        int clientId,
        PacketDirection direction,
        PacketId packetId,
        ReadOnlySpan<byte> payload,
        out string? rejectReason)
    {
        rejectReason = null;
        if (direction != PacketDirection.Inbound)
        {
            return true;
        }

        switch (packetId)
        {
            case PacketId.TileSendSquare:
                HandleSendTileRect(clientId, payload);
                break;
            case PacketId.PlaceTileEntity:
                HandlePlaceTileEntity(clientId, payload);
                break;
            case PacketId.PlayerUpdate:
                if (PylonPacketParser.TryReadSelectedSlot(payload, out int selectedSlot))
                {
                    HandleSelectedSlot(clientId, selectedSlot);
                }

                break;
        }

        return true;
    }

    private void HandleSendTileRect(int clientId, ReadOnlySpan<byte> payload)
    {
        IPluginContext? context = _context;
        if (context is null || !PylonPacketParser.IsPylonTileRect(payload))
        {
            return;
        }

        IBoulderPlayer? player = context.Server.GetPlayer(clientId);
        if (player is null || !player.IsConnected || !player.HasPermission(PermissionBypass))
        {
            return;
        }

        // Match upstream placement compatibility so duplicate pylon placement is not rejected.
        RunMainThreadAware(context, () => Main.PylonSystem?._pylons.Clear());
    }

    private void HandlePlaceTileEntity(int clientId, ReadOnlySpan<byte> payload)
    {
        IPluginContext? context = _context;
        if (context is null || !PylonPacketParser.TryReadPlaceTileEntity(payload, out short x, out short y, out byte entityType))
        {
            return;
        }

        if (entityType != GetPylonEntityTypeId())
        {
            return;
        }

        IBoulderPlayer? player = context.Server.GetPlayer(clientId);
        if (player is null || !player.IsConnected)
        {
            return;
        }

        if (!player.HasPermission(PermissionBypass))
        {
            context.Server.RunOnMainThread(() => SendPylonTileRect(x, y));
            return;
        }

        RunMainThreadAware(context, () => PlaceBypassPylon(clientId, x, y));
    }

    private void PlaceBypassPylon(int clientId, short x, short y)
    {
        if (!WorldGen.InWorld(x, y) || TileEntity.TryGetAt<TileEntity>(x, y, out _))
        {
            return;
        }

        int entityId = TETeleportationPylon.Place(x, y);
        if (entityId >= 0)
        {
            if (_engine is not null)
            {
                _engine.SendNetMessage((int)PacketId.UpdateTileEntity, -1, -1, null, entityId, x, y);
            }
            else
            {
                NetMessage.SendData((int)PacketId.UpdateTileEntity, -1, -1, null, entityId, x, y);
            }
        }

        Main.PylonSystem?.RequestImmediateUpdate();
        SendPylonTileRect(x, y);
        SendPlayerPylonSystem(clientId, addPylons: true);
        _playersHoldingPylon.TryRemove(clientId, out _);
    }

    private void OnPlayerMove(PlayerMoveEvent e)
    {
        if (!e.IsCancelled)
        {
            HandleSelectedSlot(e.Player.Index, e.Player.SelectedSlot);
        }
    }

    private void OnPlayerLeft(PlayerLeftEvent e)
    {
        _playersHoldingPylon.TryRemove(e.PlayerIndex, out _);
    }

    private void HandleSelectedSlot(int playerId, int selectedSlot)
    {
        IPluginContext? context = _context;
        if (context is null || selectedSlot < 0)
        {
            return;
        }

        IBoulderPlayer? player = context.Server.GetPlayer(playerId);
        if (player is null || !player.IsConnected)
        {
            return;
        }

        RunMainThreadAware(context, () => UpdateHeldPylonState(player, selectedSlot));
    }

    private void UpdateHeldPylonState(IBoulderPlayer player, int selectedSlot)
    {
        Player[] players = _engine?.Players ?? Main.player;
        if ((uint)player.Index >= (uint)players.Length)
        {
            return;
        }

        Player? native = players[player.Index];
        if (native?.inventory is null || (uint)selectedSlot >= (uint)native.inventory.Length)
        {
            return;
        }

        int holdingItem = native.inventory[selectedSlot]?.type ?? 0;
        bool isHoldingPylon = player.HasPermission(PermissionBypass)
            && PylonLimits.GetPylonTypeFromItemId(holdingItem) != TeleportPylonType.Count;
        bool wasHoldingPylon = _playersHoldingPylon.TryGetValue(player.Index, out int previousItem);

        if (wasHoldingPylon && isHoldingPylon && previousItem == holdingItem)
        {
            return;
        }

        // Restoring the list must never depend on any quota, including when switching pylons or losing permission.
        if (wasHoldingPylon)
        {
            SendPlayerPylonSystem(player.Index, addPylons: true);
            _playersHoldingPylon.TryRemove(player.Index, out _);
        }

        if (isHoldingPylon)
        {
            _playersHoldingPylon[player.Index] = holdingItem;
            SendPlayerPylonSystem(player.Index, addPylons: false, holdingItem);
        }
    }

    private void SendPlayerPylonSystem(int playerId, bool addPylons, int holdingItem = 0)
    {
        TeleportPylonsSystem? pylonSystem = Main.PylonSystem;
        if (pylonSystem is null)
        {
            return;
        }

        TeleportPylonType type = PylonLimits.GetPylonTypeFromItemId(holdingItem);
        if (!addPylons)
        {
            if (type == TeleportPylonType.Count)
            {
                return;
            }

            int count = pylonSystem.Pylons.Count(pylon => pylon.TypeOfPylon == type);
            if (count >= PylonLimits.GetLimit(_config, type))
            {
                _context?.Server.GetPlayer(playerId)?.SendError(
                    "The placement limit for the currently held pylon has been reached.");
                return;
            }
        }

        NetTeleportPylonModule.SubPacketType subType = addPylons
            ? NetTeleportPylonModule.SubPacketType.PylonWasAdded
            : NetTeleportPylonModule.SubPacketType.PylonWasRemoved;

        foreach (TeleportPylonInfo pylon in pylonSystem.Pylons)
        {
            if (!PylonLimits.ShouldSendPylon(addPylons, type, pylon.TypeOfPylon))
            {
                continue;
            }

            NetManager.Instance.SendToClient(
                NetTeleportPylonModule.SerializePylonWasAddedOrRemoved(pylon, subType),
                playerId);
        }
    }

    private void SendPylonTileRect(short x, short y)
    {
        if (_engine is not null)
        {
            _engine.SendTileSquare(-1, x, y, PylonTileWidth, PylonTileHeight);
            return;
        }

        NetMessage.SendTileSquare(-1, x, y, PylonTileWidth, PylonTileHeight);
    }

    private static byte GetPylonEntityTypeId() =>
        TETeleportationPylon.EntityTypeID != 0 ? TETeleportationPylon.EntityTypeID : DefaultPylonEntityTypeId;

    private static void RunMainThreadAware(IPluginContext context, Action action)
    {
        if (context.Dispatcher is null || context.Dispatcher.IsMainThread)
        {
            action();
            return;
        }

        context.Server.RunOnMainThread(action);
    }
}
