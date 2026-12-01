using Boulder.Sdk.Diagnostics;
using Boulder.Sdk.Engine;
using Boulder.Sdk.Extensibility;
using Boulder.Sdk.Gameplay;
using Boulder.Sdk.Models;
using Boulder.Sdk.Networking;
using Boulder.Sdk.Threading;
using Boulder.Sdk.Versioning;

namespace Boulder.Sdk;

public sealed record WorldSummary(
    string Name,
    int Width,
    int Height,
    bool IsHardmode,
    bool IsDayTime,
    double Time,
    int SpawnX,
    int SpawnY);

public interface IBoulderServer
{
    string Version { get; }
    string EngineName { get; }
    bool IsRunning { get; }
    int MaxPlayers { get; }
    IReadOnlyList<IBoulderPlayer> OnlinePlayers { get; }

    IBoulderPlayer? GetPlayer(int index);
    IBoulderPlayer? FindPlayerByName(string nameOrPartial);

    void Broadcast(string message, RgbaColor? color = null);
    void BroadcastRawPacket(byte[] framedPacket, int excludePlayerIndex = -1) { }
    ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken cancellationToken = default);
    ValueTask<bool> ReloadConfigAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

    /// <summary>
    /// Safely marshals work onto the 60 TPS game loop thread.
    /// </summary>
    void RunOnMainThread(Action action);

    WorldSummary GetWorldSummary();
    IWorld? World => null;
    ILowLevelAccess? LowLevel => null;
    ServerMetricsSnapshot GetMetricsSnapshot();
    IReadOnlyList<LegacyPluginInfo> GetLegacyPlugins() => Array.Empty<LegacyPluginInfo>();
    bool HasLegacyBridge => false;
    ValueTask SaveWorldAsync(CancellationToken cancellationToken = default);
    void RequestShutdown(string reason = "Server shutting down.");

    // --- API 2.0 additive high-level server services ---
    IItemManager? Items => null;
    IProjectileManager? Projectiles => null;
    IGameThreadDispatcher? Dispatcher => null;
    IStateSnapshotProvider? Snapshots => null;
    IEngineCapabilityRegistry? Capabilities => null;
    IGameplayRulesEngine? GameplayRules => null;
    IExtensibilityRegistry? Extensibility => null;
    IPacketService? PacketService => null;
    IHookDiagnosticsProvider? HookDiagnostics => null;
}
