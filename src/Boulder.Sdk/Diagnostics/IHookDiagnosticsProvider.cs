namespace Boulder.Sdk.Diagnostics;

/// <summary>Kind of runtime hook registered through Boulder's hooking layer.</summary>
public enum HookKind
{
    Prefix,
    Postfix,
    OnDetour,
    ILHook
}

/// <summary>Metadata and health state for an individual registered runtime hook.</summary>
public sealed record HookRegistrationInfo(
    string HookId,
    string OwnerId,
    string TargetMethodSignature,
    HookKind Kind,
    int Priority,
    bool IsActive,
    bool IsHighRisk,
    string? Description,
    IReadOnlyList<string> BeforeIds,
    IReadOnlyList<string> AfterIds,
    long InvocationCount,
    double TotalElapsedMs,
    double MaxElapsedMs,
    long ExceptionCount,
    string? LastError,
    DateTimeOffset RegisteredAtUtc);

/// <summary>Describes a detected conflict, duplicate registration, or incompatibility between hooks.</summary>
public sealed record HookConflictInfo(
    string Severity,
    string ConflictKind,
    string TargetMethodSignature,
    IReadOnlyList<string> InvolvedHookIds,
    IReadOnlyList<string> InvolvedOwners,
    string Message);

/// <summary>Aggregated performance summary for a hook or plugin callback.</summary>
public sealed record HookPerformanceInfo(
    string HookId,
    string OwnerId,
    string TargetMethodSignature,
    long Invocations,
    double AverageMs,
    double MaxMs,
    double TotalMs,
    long Exceptions);

/// <summary>Diagnostic summary for a single plugin across hooks, events, and providers.</summary>
public sealed record PluginApiDiagnosticSummary(
    string PluginId,
    int ActiveHooks,
    int FailedHooks,
    int ActiveEventSubscriptions,
    int ActiveProviders,
    long TotalHookExceptions,
    IReadOnlyList<HookRegistrationInfo> Hooks);

/// <summary>High-level Boulder API 2.0 runtime status snapshot used by /bapi diagnostics.</summary>
public sealed record ApiRuntimeStatusSnapshot(
    string ApiVersion,
    int TotalHooks,
    int ActiveHooks,
    int FailedHooks,
    int DetectedConflicts,
    int HighRiskHooks,
    long TotalHookInvocations,
    long TotalHookExceptions);

/// <summary>
/// Implemented by resource-owning API 2.0 subsystems (HookManager, GameplayRulesEngine,
/// ExtensibilityRegistry, PacketService, GameThreadDispatcher) so PluginManager cleans up
/// every plugin resource deterministically on unload/reload.
/// </summary>
public interface IOwnerResourceCleaner
{
    /// <summary>Human-readable subsystem name used in unload logs.</summary>
    string ResourceName { get; }

    /// <summary>Removes and disposes all resources owned by <paramref name="ownerId"/>.</summary>
    int CleanupOwner(string ownerId);
}

/// <summary>
/// Read-only diagnostics and control contract implemented by <c>Boulder.Hooking</c> and consumed
/// by <c>/bapi</c> commands without introducing a MonoMod dependency in <c>Boulder.Core</c>.
/// </summary>
public interface IHookDiagnosticsProvider
{
    ApiRuntimeStatusSnapshot GetStatus();
    IReadOnlyList<HookRegistrationInfo> GetAllHooks();
    IReadOnlyList<HookRegistrationInfo> GetHooksForOwner(string ownerId);
    IReadOnlyList<HookRegistrationInfo> InspectMethod(string methodFilter);
    IReadOnlyList<HookConflictInfo> GetConflicts();
    IReadOnlyList<HookPerformanceInfo> GetSlowestHooks(int topCount = 10);
    bool TrySetHookEnabled(string hookId, bool enabled);
    int DisableAllHooksForOwner(string ownerId);
}
