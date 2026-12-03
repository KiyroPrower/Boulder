using System.Collections.Concurrent;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Engine;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging;

namespace Boulder.HappinessRemoval;

public sealed class HappinessConfig
{
    /// <summary>
    /// "dialogue"   = sends per-player WorldInfo (remixWorld + tenthAnniversaryWorld) ONLY while talking to a Town NPC
    ///                so vanilla ShopHelper skips all crowding/biome/neighbor penalties (while keeping Clentaminator/Solutions),
    ///                and restores real WorldInfo immediately when dialogue closes (zero gameplay side effects).
    /// "lovestruck" = never touches WorldInfo (zero sky dim); applies Lovestruck buff (-10% price) to talked NPCs.
    /// "off"        = disabled.
    /// </summary>
    public string Mode { get; set; } = "dialogue";

    /// <summary>
    /// When true, keeps BuffID.Lovestruck (119) on Town NPCs client-side, lowering the price multiplier to 0.90x.
    /// The client shows heart particles on those NPCs.
    /// </summary>
    public bool GrantLovestruckDiscount { get; set; } = true;
}

public sealed class HappinessRemovalPlugin : BoulderPluginBase
{
    public const string PluginId = "boulder.happiness-removal";
    private const int BuffLovestruck = 119;
    private const int LovestruckDurationTicks = 600; // 10s
    private static readonly TimeSpan LovestruckRefresh = TimeSpan.FromSeconds(2);

    private readonly ConcurrentDictionary<int, int> _activeNpcDialogues = new();
    private IPluginContext? _ctx;
    private HappinessConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        PluginId,
        "HappinessRemoval",
        new Version(1, 0, 0),
        "Boulder Team",
        "Removes NPC Happiness penalties on vanilla 1.4.6.1 clients via dialogue-scoped WorldInfo + Lovestruck overrides.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _ctx = context;
        _config = context.LoadConfig<HappinessConfig>();

        context.UsePacketMiddleware(new NpcTalkMiddleware(this));
        context.RegisterCommands(this);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.RunEvery(LovestruckRefresh, RefreshLovestruck);

        context.Logger.LogInformation(
            "HappinessRemoval enabled (mode={Mode}, lovestruckDiscount={Discount}).",
            _config.Mode, _config.GrantLovestruckDiscount);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        RestoreAllActiveOverrides();
        _ctx?.Logger.LogInformation("HappinessRemoval disabled — restored normal WorldInfo for all players.");
        return ValueTask.CompletedTask;
    }

    internal void HandleNpcTalkPacket(int clientId, short npcIndex)
    {
        IPluginContext? ctx = _ctx;
        if (ctx is null)
        {
            return;
        }

        string mode = (_config.Mode ?? "dialogue").Trim().ToLowerInvariant();
        if (mode == "off")
        {
            RestorePlayerIfOverridden(clientId);
            return;
        }

        IBoulderPlayer? player = ctx.Server.GetPlayer(clientId);
        if (player is null)
        {
            _activeNpcDialogues.TryRemove(clientId, out _);
            return;
        }

        // Player closed NPC dialogue -> immediately restore normal WorldInfo!
        if (npcIndex < 0)
        {
            RestorePlayerIfOverridden(clientId);
            return;
        }

        // Player opened NPC dialogue
        if (mode == "dialogue")
        {
            // Sending remixWorld + tenthAnniversaryWorld cancels all ShopHelper mood penalties
            // while keeping Clentaminator, Solutions, and Purification Powders in shops.
            // shortcut: vanilla client briefly dims surface sky while the NPC chat window is open; restores on close.
            bool firstOpen = _activeNpcDialogues.TryAdd(clientId, npcIndex);
            _activeNpcDialogues[clientId] = npcIndex;
            if (firstOpen)
            {
                player.SendWorldInfoOverride(remixWorld: true, tenthAnniversaryWorld: true);
            }
        }

        if (_config.GrantLovestruckDiscount)
        {
            player.SendNpcBuff(npcIndex, BuffLovestruck, LovestruckDurationTicks);
        }
    }

    // A vanilla client computes shop prices once, at the click that opens the dialogue, before the server hears
    // about it. A buff sent in response only changes the next conversation, so it has to be there already.
    private void RefreshLovestruck()
    {
        if (_ctx is not { } ctx || !_config.GrantLovestruckDiscount ||
            string.Equals(_config.Mode?.Trim(), "off", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> players = ctx.Server.OnlinePlayers;
        if (players.Count == 0 || ctx.Server.World is not { } world)
        {
            return;
        }

        foreach (INpc npc in world.GetActiveNpcs())
        {
            if (!npc.IsTownNpc)
            {
                continue;
            }

            foreach (IBoulderPlayer player in players)
            {
                player.SendNpcBuff(npc.Index, BuffLovestruck, LovestruckDurationTicks);
            }
        }
    }

    private void OnPlayerLeft(PlayerLeftEvent evt) =>
        _activeNpcDialogues.TryRemove(evt.PlayerIndex, out _);

    private void RestorePlayerIfOverridden(int clientId)
    {
        if (_activeNpcDialogues.TryRemove(clientId, out _))
        {
            _ctx?.Server.GetPlayer(clientId)?.SyncWorldInfo();
        }
    }

    private void RestoreAllActiveOverrides()
    {
        foreach (int clientId in _activeNpcDialogues.Keys.ToArray())
        {
            RestorePlayerIfOverridden(clientId);
        }
    }

    [Command("happiness", Aliases = new[] { "happy", "hapiness" }, Description = "Controls HappinessRemoval (mode dialogue|lovestruck|off, discount on|off).", Usage = "/happiness [status|mode <dialogue|lovestruck|off>|discount <on|off>|reload]")]
    public void HappinessCommand(CommandContext ctx)
    {
        string sub = ctx.ArgOrDefault(0, "status").ToLowerInvariant();
        switch (sub)
        {
            case "status":
                ctx.ReplyInfo($"[HappinessRemoval] Mode={_config.Mode} | LovestruckDiscount={(_config.GrantLovestruckDiscount ? "ON" : "OFF")} | ActiveOverrides={_activeNpcDialogues.Count}");
                break;

            case "mode":
                string next = ctx.ArgOrDefault(1).ToLowerInvariant();
                if (next is not ("dialogue" or "lovestruck" or "off"))
                {
                    ctx.ReplyError("Usage: /happiness mode <dialogue|lovestruck|off>");
                    return;
                }

                _config.Mode = next;
                if (next != "dialogue")
                {
                    RestoreAllActiveOverrides();
                }

                _ctx?.SaveConfig(_config);
                ctx.ReplySuccess($"[HappinessRemoval] Mode set to '{next}'.");
                break;

            case "discount":
                string flag = ctx.ArgOrDefault(1).ToLowerInvariant();
                if (flag is "on" or "true" or "1") _config.GrantLovestruckDiscount = true;
                else if (flag is "off" or "false" or "0") _config.GrantLovestruckDiscount = false;
                else
                {
                    ctx.ReplyError("Usage: /happiness discount <on|off>");
                    return;
                }

                _ctx?.SaveConfig(_config);
                ctx.ReplySuccess($"[HappinessRemoval] LovestruckDiscount set to {(_config.GrantLovestruckDiscount ? "ON" : "OFF")}.");
                break;

            case "reload":
                if (_ctx is not null)
                {
                    _config = _ctx.LoadConfig<HappinessConfig>();
                    if (!_config.Mode.Equals("dialogue", StringComparison.OrdinalIgnoreCase))
                    {
                        RestoreAllActiveOverrides();
                    }
                }
                ctx.ReplySuccess($"[HappinessRemoval] Reloaded config (mode={_config.Mode}).");
                break;

            default:
                ctx.ReplyError("Usage: /happiness [status|mode <dialogue|lovestruck|off>|discount <on|off>|reload]");
                break;
        }
    }

    private sealed class NpcTalkMiddleware : IPacketMiddleware
    {
        private readonly HappinessRemovalPlugin _owner;

        public NpcTalkMiddleware(HappinessRemovalPlugin owner) => _owner = owner;

        public string OwnerId => PluginId;
        public int Priority => 0;

        public void Handle(ref PacketContext context)
        {
            if (context.Direction != PacketDirection.Inbound || context.PacketId != PacketId.NpcTalk)
            {
                return;
            }

            var reader = new SpanPacketReader(context.Payload);
            if (!reader.TryReadByte(out _) || !reader.TryReadInt16(out short npcIndex))
            {
                return;
            }

            _owner.HandleNpcTalkPacket(context.ClientId, npcIndex);
        }
    }
}
