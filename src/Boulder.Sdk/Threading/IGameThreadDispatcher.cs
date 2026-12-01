namespace Boulder.Sdk.Threading;

/// <summary>
/// Thread-safe dispatcher enforcing main-thread safety for Terraria engine mutations while
/// allowing plugins to execute asynchronous and background work safely.
/// </summary>
public interface IGameThreadDispatcher
{
    /// <summary>Gets the managed thread ID of Terraria's main game loop thread, or -1 if unbound.</summary>
    int MainThreadId { get; }

    /// <summary>Gets whether the caller is currently executing on Terraria's main game loop thread.</summary>
    bool IsMainThread { get; }

    /// <summary>Gets the number of actions currently queued for main-thread execution.</summary>
    int PendingMainThreadWorkCount { get; }

    /// <summary>Throws <see cref="InvalidOperationException"/> if called off the main game thread when bound.</summary>
    void AssertMainThread(string? operationName = null);

    /// <summary>Queues an action for execution on Terraria's main 60 TPS game loop thread.</summary>
    void RunOnMainThread(Action action);

    /// <summary>Executes <paramref name="action"/> on the main game thread and completes the returned task once finished.</summary>
    Task InvokeOnMainThreadAsync(Action action, CancellationToken cancellationToken = default);

    /// <summary>Executes <paramref name="func"/> on the main game thread and returns its computed result.</summary>
    Task<T> InvokeOnMainThreadAsync<T>(Func<T> func, CancellationToken cancellationToken = default);

    /// <summary>Runs background work on the thread pool linked to the owning plugin's unload cancellation token.</summary>
    Task RunBackgroundAsync(string ownerId, Func<CancellationToken, Task> work, CancellationToken cancellationToken = default);

    /// <summary>Runs background work returning a value linked to the owning plugin's unload cancellation token.</summary>
    Task<T> RunBackgroundAsync<T>(string ownerId, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default);

    /// <summary>Schedules a repeating main-thread callback automatically cancelled when <paramref name="ownerId"/> unloads.</summary>
    IDisposable ScheduleRepeating(string ownerId, TimeSpan interval, Action action);

    /// <summary>Schedules a one-shot delayed main-thread callback automatically cancelled when <paramref name="ownerId"/> unloads.</summary>
    IDisposable ScheduleOnce(string ownerId, TimeSpan delay, Action action);

    /// <summary>Returns a <see cref="CancellationToken"/> that is automatically cancelled when <paramref name="ownerId"/> unloads.</summary>
    CancellationToken GetOwnerCancellationToken(string ownerId);
}

/// <summary>Immutable thread-safe snapshot of a player's state for background reads.</summary>
public sealed record PlayerStateSnapshot(
    int Index,
    string Name,
    bool IsConnected,
    bool IsAuthenticated,
    string GroupName,
    float PositionX,
    float PositionY,
    float VelocityX,
    float VelocityY,
    int Health,
    int MaxHealth,
    int Mana,
    int MaxMana,
    bool IsDead,
    bool IsPvpEnabled,
    byte Team);

/// <summary>Immutable thread-safe snapshot of an active NPC for background reads.</summary>
public sealed record NpcStateSnapshot(
    int Index,
    int Type,
    string FullName,
    bool IsBoss,
    bool IsTownNpc,
    bool IsFriendly,
    int Life,
    int LifeMax,
    int Damage,
    int Defense,
    float X,
    float Y,
    float VelocityX,
    float VelocityY,
    int TargetPlayerIndex);

/// <summary>Immutable thread-safe snapshot of an active projectile for background reads.</summary>
public sealed record ProjectileStateSnapshot(
    int Index,
    int Type,
    int OwnerPlayerIndex,
    bool IsHostile,
    int Damage,
    float X,
    float Y,
    float VelocityX,
    float VelocityY);

/// <summary>Immutable thread-safe snapshot of a dropped world item for background reads.</summary>
public sealed record WorldItemSnapshot(
    int Index,
    int Type,
    string Name,
    int Stack,
    byte Prefix,
    float X,
    float Y);

/// <summary>Immutable thread-safe snapshot of core Terraria world state for background reads.</summary>
public sealed record WorldStateSnapshot(
    string Name,
    int Width,
    int Height,
    bool IsHardmode,
    bool IsDayTime,
    double Time,
    bool IsRaining,
    bool IsBloodMoon,
    bool IsEclipse,
    int InvasionType,
    int SpawnX,
    int SpawnY,
    DateTimeOffset CapturedAtUtc);

/// <summary>Complete immutable server state snapshot safe to inspect from any thread.</summary>
public sealed record ServerStateSnapshot(
    WorldStateSnapshot World,
    IReadOnlyList<PlayerStateSnapshot> Players,
    IReadOnlyList<NpcStateSnapshot> Npcs,
    IReadOnlyList<ProjectileStateSnapshot> Projectiles,
    IReadOnlyList<WorldItemSnapshot> DroppedItems,
    DateTimeOffset CapturedAtUtc);

/// <summary>
/// Captures immutable, thread-safe snapshots of engine state so background workers can inspect
/// players, NPCs, projectiles, and world flags without touching Terraria globals off-thread.
/// </summary>
public interface IStateSnapshotProvider
{
    /// <summary>Returns the latest cached immutable world snapshot (thread-safe).</summary>
    WorldStateSnapshot GetWorldSnapshot();

    /// <summary>Returns the latest immutable player snapshots (thread-safe).</summary>
    IReadOnlyList<PlayerStateSnapshot> GetPlayerSnapshots();

    /// <summary>Captures a fresh complete server snapshot on the main game thread asynchronously.</summary>
    Task<ServerStateSnapshot> CaptureFullSnapshotAsync(CancellationToken cancellationToken = default);
}
