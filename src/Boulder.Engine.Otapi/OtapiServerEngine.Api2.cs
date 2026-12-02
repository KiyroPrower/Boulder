using Boulder.Core.Networking;
using Boulder.Engine.Otapi.Events;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Engine;
using Boulder.Sdk.Events;
using Boulder.Sdk.Extensibility;
using Boulder.Sdk.Networking;
using Boulder.Sdk.Threading;
using Microsoft.Extensions.Logging;
using OTAPI;
using Terraria;
using Terraria.Localization;

namespace Boulder.Engine.Otapi;

/// <summary>API 2.0 wiring: services, packet event paths, and lifecycle events.</summary>
public sealed partial class OtapiServerEngine : IPacketTransport
{
    private EngineEventBridge? _bridge;
    private PacketEventTranslator? _translator;
    private readonly OtapiItemManager _items;
    private readonly OtapiProjectileManager _projectiles;
    private readonly OtapiSnapshotProvider _snapshots;
    private bool _startedPublished;
    private bool _stoppingPublished;
    private string _shutdownReason = "Server exited.";

    public PacketService? PacketPlugins { get; set; }
    public IPacketService? PacketService => PacketPlugins;
    public IItemManager? Items => _headlessMode ? null : _items;
    public IProjectileManager? Projectiles => _headlessMode ? null : _projectiles;
    public IStateSnapshotProvider? Snapshots => _headlessMode ? null : _snapshots;

    /// <summary>Names of the lazy engine detours currently attached.</summary>
    public IReadOnlyList<string> ActiveEngineDetours => _bridge?.AttachedDetours ?? Array.Empty<string>();

    /// <summary>Runs immediately on the game loop thread, otherwise queues for the next tick.</summary>
    private void RunNowOrQueue(Action action)
    {
        if (Dispatcher?.IsMainThread == true)
        {
            action();
        }
        else
        {
            RunOnMainThread(action);
        }
    }

    private void ActivateApi2()
    {
        var view = new OtapiPacketView(i => (uint)i < (uint)_players.Length ? _players[i] : null);
        _translator = new PacketEventTranslator(_events, () => GameplayRules, view);
        _bridge = new EngineEventBridge(_events, () => GameplayRules, () => Extensibility, GetPlayer, _logger);
        if (Extensibility is Boulder.Core.Extensibility.ExtensibilityRegistry registry)
        {
            registry.Changed += _bridge.Sync;
        }

        if (GameplayRules is { } rules)
        {
            rules.RulesChanged += WarnAboutUnenforceableRules;
            WarnAboutUnenforceableRules();
        }

        _firewall.RateLimited = (client, packet, count, limit, action) =>
        {
            if (_events.HasSubscribers<PacketRateLimitedEvent>())
            {
                _events.Publish(new PacketRateLimitedEvent(client, packet, count, limit, action));
            }
        };

        _bridge.Activate();
    }

    private void DeactivateApi2()
    {
        if (_bridge is null)
        {
            return;
        }

        if (Extensibility is Boulder.Core.Extensibility.ExtensibilityRegistry registry)
        {
            registry.Changed -= _bridge.Sync;
        }

        if (GameplayRules is { } rules)
        {
            rules.RulesChanged -= WarnAboutUnenforceableRules;
        }

        _firewall.RateLimited = null;
        _bridge.Dispose();
        _bridge = null;
        _translator = null;
    }

    private bool _warnedRules;

    private void WarnAboutUnenforceableRules()
    {
        if (!_warnedRules && GameplayRules is { } rules && (rules.HasPlayerPhysicsRules || rules.HasRecipeRules))
        {
            _warnedRules = true;
            _logger.LogWarning("Player physics and recipe rules are evaluated only when a plugin calls them: a vanilla client simulates movement and crafting itself, so the server cannot enforce these.");
        }
    }

    /// <summary>
    /// Inbound API 2.0 stages after the firewall/middleware pipeline: raw event, then typed handlers and filters.
    /// Returns false when the packet was rejected.
    /// </summary>
    private bool RunInboundRawStages(int clientId, byte packetId, Span<byte> payload)
    {
        if (_events.HasSubscribers<PacketReceivedEvent>())
        {
            var evt = new PacketReceivedEvent(clientId, (PacketId)packetId, packetId, payload.ToArray());
            _events.Publish(evt);
            if (evt.IsCancelled)
            {
                PublishRejected(clientId, PacketDirection.Inbound, packetId, evt.CancelReason ?? "Cancelled.", evt.CancelledBy ?? "event");
                return false;
            }

            if (evt.ModifiedPayload is { } replacement)
            {
                if (replacement.Length == payload.Length)
                {
                    replacement.CopyTo(payload);
                }
                else
                {
                    _logger.LogWarning("Inbound packet {Packet} replacement ignored: length must stay {Length} bytes (got {Got}).",
                        (PacketId)packetId, payload.Length, replacement.Length);
                }
            }
        }

        if (PacketPlugins is { HasEntries: true } service && service.Wants(PacketDirection.Inbound, packetId) &&
            !service.Process(clientId, PacketDirection.Inbound, packetId, payload, out string? reason, out string? rejectedBy))
        {
            PublishRejected(clientId, PacketDirection.Inbound, packetId, reason!, rejectedBy!);
            return false;
        }

        return true;
    }

    /// <summary>Semantic events and gameplay rules, run only for packets that passed protection checks.</summary>
    private bool RunInboundSemanticStage(int clientId, byte packetId, Span<byte> payload)
    {
        if (_translator is null || (uint)clientId >= (uint)_players.Length)
        {
            return true;
        }

        try
        {
            if (packetId == (byte)PacketId.ConnectRequest)
            {
                if (_translator.TranslateConnectRequest(clientId, ExtractIpAddress(clientId), payload,
                        $"Terraria{Main.curRelease}", out string? reason))
                {
                    return true;
                }

                NetMessage.BootPlayer(clientId, NetworkText.FromLiteral(reason ?? "Connection rejected."));
                return false;
            }

            IBoulderPlayer? player = _players[clientId];
            if (player is null && packetId == (byte)PacketId.PlayerSpawn)
            {
                // The first spawn packet arrives before greetPlayer creates the session object.
                player = CreateAdapter(clientId);
            }

            return player is null || _translator.Translate(player, packetId, payload);
        }
        catch (Exception ex)
        {
            // A translation bug must not take the connection or the game loop down.
            _logger.LogError(ex, "Failed to translate inbound packet {Packet} from slot {Client}; passing it through.", (PacketId)packetId, clientId);
            PublishError("packet-translation", ex.Message, ex);
            return true;
        }
    }

    private void RunOutboundStages(Hooks.NetMessage.SendBytesEventArgs args, byte packetId)
    {
        bool wantsSending = _events.HasSubscribers<PacketSendingEvent>();
        bool wantsService = PacketPlugins is { HasEntries: true } service && service.Wants(PacketDirection.Outbound, packetId);
        if (wantsSending || wantsService)
        {
            int payloadLength = args.Size - 3;
            // The send buffer may be shared between recipients, so modifications go into a private copy.
            byte[] framed = args.Data.AsSpan(args.Offset, args.Size).ToArray();
            bool changed = false;

            if (wantsSending)
            {
                var evt = new PacketSendingEvent(args.RemoteClient, -1, (PacketId)packetId, packetId, framed.AsSpan(3, payloadLength).ToArray());
                _events.Publish(evt);
                if (evt.IsCancelled)
                {
                    args.Result = HookResult.Cancel;
                    PublishRejected(args.RemoteClient, PacketDirection.Outbound, packetId, evt.CancelReason ?? "Cancelled.", evt.CancelledBy ?? "event");
                    return;
                }

                if (evt.ModifiedPayload is { } replacement)
                {
                    if (replacement.Length + 3 > ushort.MaxValue)
                    {
                        _logger.LogWarning("Outbound packet {Packet} replacement ignored: {Length} bytes exceeds the protocol limit.", (PacketId)packetId, replacement.Length);
                    }
                    else
                    {
                        framed = FramePacket(packetId, replacement);
                        changed = true;
                    }
                }
            }

            if (wantsService)
            {
                byte[] before = framed.ToArray();
                if (!PacketPlugins!.Process(args.RemoteClient, PacketDirection.Outbound, packetId, framed.AsSpan(3), out string? reason, out string? by))
                {
                    args.Result = HookResult.Cancel;
                    PublishRejected(args.RemoteClient, PacketDirection.Outbound, packetId, reason!, by!);
                    return;
                }

                changed |= !before.AsSpan().SequenceEqual(framed);
            }

            if (changed)
            {
                // OTAPI's InvokeSendBytes transmits its own parameters, not args.Data: assigning the new buffer
                // has no effect. Cancel the original send and hand the modified copy to the socket instead.
                args.Result = HookResult.Cancel;
                args.Socket.AsyncSend(framed, 0, framed.Length, args.Callback, args.State);
                PublishSent(args.RemoteClient, packetId, framed.Length);
                return;
            }
        }

        PublishSent(args.RemoteClient, packetId, args.Size);
    }

    /// <summary>Raised as the buffer is handed to the socket layer.</summary>
    private void PublishSent(int clientId, byte packetId, int length)
    {
        if (_events.HasSubscribers<PacketSentEvent>())
        {
            _events.Publish(new PacketSentEvent(clientId, (PacketId)packetId, length));
        }
    }

    internal static byte[] FramePacket(byte packetId, ReadOnlySpan<byte> payload)
    {
        var framed = new byte[payload.Length + 3];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(framed, (ushort)framed.Length);
        framed[2] = packetId;
        payload.CopyTo(framed.AsSpan(3));
        return framed;
    }

    private void PublishRejected(int clientId, PacketDirection direction, byte packetId, string reason, string rejectedBy)
    {
        if (_events.HasSubscribers<PacketRejectedEvent>())
        {
            _events.Publish(new PacketRejectedEvent(clientId, direction, packetId, reason, rejectedBy));
        }
    }

    private void PublishError(string source, string message, Exception? exception = null) =>
        _events.Publish(new ServerErrorEvent(source, message, exception));

    private void OnApi2Tick()
    {
        if (!_startedPublished)
        {
            _startedPublished = true;
            _events.Publish(new ServerStartedEvent(Main.worldName ?? string.Empty, _config.Server.Port, MaxPlayers));
        }

        try
        {
            _bridge?.PollWorldState();
            _snapshots.OnTick(_tickNumber);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "API 2.0 per-tick processing failed.");
        }
    }

    private void PublishStopping(string reason)
    {
        if (!_stoppingPublished)
        {
            _stoppingPublished = true;
            _shutdownReason = reason;
            _events.Publish(new ServerStoppingEvent(reason));
        }
    }

    private void OnWorldLoaded()
    {
        _events.Publish(new WorldLoadedEvent(Main.worldName ?? string.Empty, Main.maxTilesX, Main.maxTilesY, Main.hardMode));

        foreach (IWorldProcessor processor in Extensibility?.GetProviders<IWorldProcessor>() ?? Array.Empty<IWorldProcessor>())
        {
            try
            {
                processor.ProcessWorld(_worldAdapter);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "World processor '{Processor}' failed.", processor.ProcessorName);
                PublishError("world-processor", ex.Message, ex);
            }
        }
    }

    void IPacketTransport.SendRawPacket(int playerIndex, byte[] framedPacket) => GetPlayer(playerIndex)?.SendRawPacket(framedPacket);

    void IPacketTransport.BroadcastRawPacket(byte[] framedPacket, int excludePlayerIndex) => BroadcastRawPacket(framedPacket, excludePlayerIndex);

    void IPacketTransport.SendNetMessage(PacketId packetId, int remoteClient, int ignoreClient, string? text, int number,
        float number2, float number3, float number4, int number5, int number6, int number7)
    {
        if (!_headlessMode)
        {
            RunNowOrQueue(() => NetMessage.SendData((int)packetId, remoteClient, ignoreClient,
                text is null ? null : NetworkText.FromLiteral(text), number, number2, number3, number4, number5, number6, number7));
        }
    }
}
