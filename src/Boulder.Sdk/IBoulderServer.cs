using Boulder.Sdk.Models;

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
    ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken cancellationToken = default);

    /// <summary>
    /// Safely marshals work onto the 60 TPS game loop thread.
    /// </summary>
    void RunOnMainThread(Action action);

    WorldSummary GetWorldSummary();
    ServerMetricsSnapshot GetMetricsSnapshot();
    IReadOnlyList<LegacyPluginInfo> GetLegacyPlugins() => Array.Empty<LegacyPluginInfo>();
    bool HasLegacyBridge => false;
    ValueTask SaveWorldAsync(CancellationToken cancellationToken = default);
    void RequestShutdown(string reason = "Server shutting down.");
}
