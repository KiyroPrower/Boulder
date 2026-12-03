using System.Collections.Concurrent;
using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.ReFishTask;

public sealed class ReFishTaskPlugin : BoulderPluginBase
{
    private const int MaxQuestRollAttempts = 128;

    private readonly ConcurrentDictionary<string, byte> _completedPlayers = new(StringComparer.Ordinal);
    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private ReFishTaskConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.refishtask",
        "ReFishTask",
        new Version(1, 4, 5, 1),
        "onusai, YuXue (羽学)",
        "Allows players to complete unlimited Angler fishing quests per day with optional progression-aware quest cycling.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();
        _config = context.LoadConfig<ReFishTaskConfig>();
        context.SaveConfig(_config);

        if (context.PacketService is not null)
        {
            context.PacketService.RegisterFilter(Metadata.Id, OnPacketFilter);
        }
        else
        {
            context.Logger.LogWarning("IPacketService is unavailable; Angler quest completions will not auto-refresh.");
        }

        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _completedPlayers.Clear();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "refishtask",
        Permission = "refishtask.admin",
        Description = "Displays ReFishTask status or reloads configuration with '/refishtask reload'.",
        Usage = "/refishtask [reload]")]
    public void ReFishTaskCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count > 0 && string.Equals(ctx.Args[0], "reload", StringComparison.OrdinalIgnoreCase))
        {
            _config = context.LoadConfig<ReFishTaskConfig>();
            context.SaveConfig(_config);
            context.Logger.LogInformation("[ReFishTask] Configuration reloaded (SwitchQuestFish={Switch}).", _config.SwitchQuestFish);
            ctx.ReplySuccess($"ReFishTask configuration reloaded (SwitchQuestFish: {_config.SwitchQuestFish}).");
            return;
        }

        ctx.ReplyInfo($"ReFishTask active — SwitchQuestFish: {_config.SwitchQuestFish}. Usage: /refishtask reload");
    }

    private bool OnPacketFilter(
        int clientId,
        PacketDirection direction,
        PacketId packetId,
        ReadOnlySpan<byte> payload,
        out string? rejectReason)
    {
        rejectReason = null;

        if (direction != PacketDirection.Inbound || packetId != PacketId.CompleteAnglerQuest)
        {
            return true;
        }

        IPluginContext? context = _context;
        if (context is null || _engine is null)
        {
            return true;
        }

        IBoulderPlayer? player = context.Server.GetPlayer(clientId);
        if (player is null || !player.IsConnected)
        {
            return true;
        }

        string playerName = player.Name;
        int whoAmI = player.Index;

        // Defer onto the main thread so vanilla MessageBuffer case 75 runs first, then clear & resend cleanly.
        context.Server.RunOnMainThread(() => RefreshQuestAfterCompletion(playerName, whoAmI));
        return true;
    }

    private void OnPlayerJoined(PlayerJoinedEvent evt)
    {
        IPluginContext? context = _context;
        if (context is null || _engine is null)
        {
            return;
        }

        string playerName = evt.Player.Name;
        int whoAmI = evt.Player.Index;

        context.Server.RunOnMainThread(() =>
        {
            if (!string.IsNullOrEmpty(playerName) && _completedPlayers.ContainsKey(playerName))
            {
                Main.anglerWhoFinishedToday.Remove(playerName);
            }

            if ((uint)whoAmI < (uint)Main.maxPlayers)
            {
                NetMessage.SendAnglerQuest(whoAmI);
            }
        });
    }

    private void RefreshQuestAfterCompletion(string playerName, int whoAmI)
    {
        if (!string.IsNullOrEmpty(playerName))
        {
            _completedPlayers[playerName] = 0;
            Main.anglerWhoFinishedToday.Remove(playerName);
        }

        Main.anglerQuestFinished = false;

        if (_config.SwitchQuestFish)
        {
            RollNextProgressionQuestFish();
        }

        if ((uint)whoAmI < (uint)Main.maxPlayers)
        {
            NetMessage.SendAnglerQuest(whoAmI);
        }
    }

    private static void RollNextProgressionQuestFish()
    {
        int[] questIds = Main.anglerQuestItemNetIDs;
        if (questIds is null || questIds.Length == 0 || Main.rand is null)
        {
            return;
        }

        bool anyEarlyBossDowned = NPC.downedBoss1
            || NPC.downedBoss2
            || NPC.downedBoss3
            || Main.hardMode
            || NPC.downedSlimeKing
            || NPC.downedQueenBee;

        for (int attempt = 0; attempt < MaxQuestRollAttempts; attempt++)
        {
            int index = Main.rand.Next(questIds.Length);
            if (IsQuestFishAllowed(questIds[index], anyEarlyBossDowned))
            {
                Main.anglerQuest = index;
                return;
            }
        }
    }

    private static bool IsQuestFishAllowed(int itemNetId, bool anyEarlyBossDowned) => itemNetId switch
    {
        2454 => Main.hardMode && !WorldGen.crimson,
        2457 => !WorldGen.crimson,
        2462 => Main.hardMode,
        2463 => Main.hardMode && WorldGen.crimson,
        2465 => Main.hardMode,
        2468 => Main.hardMode,
        2471 => Main.hardMode,
        2473 => Main.hardMode && anyEarlyBossDowned,
        2477 => WorldGen.crimson,
        2480 => Main.hardMode,
        2483 => Main.hardMode,
        2484 => Main.hardMode,
        2485 => !WorldGen.crimson,
        2476 or 2453 => anyEarlyBossDowned,
        _ => true
    };
}
