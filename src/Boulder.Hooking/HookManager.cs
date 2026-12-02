using System.Collections.Concurrent;
using System.Reflection;
using Boulder.Sdk.Diagnostics;
using Microsoft.Extensions.Logging;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;

namespace Boulder.Hooking;

/// <summary>
/// Production <see cref="IHookManager"/> backed by <c>MonoMod.RuntimeDetour</c> (<see cref="Hook"/> &amp; <see cref="ILHook"/>).
/// Enforces owner attribution, conflict diagnostics, high-risk auditing, per-hook telemetry,
/// runtime enable/disable toggling, and deterministic disposal on plugin hot-unload.
/// </summary>
public sealed class HookManager : IHookManager
{
    private static readonly string[] HighRiskTypeMarkers =
    {
        "CompactTileStorage",
        "CompactTileWorldSerializer",
        "Terraria.IO.WorldFile",
        "Terraria.NetMessage",
        "Terraria.Netplay",
        "Terraria.Main.tile"
    };

    private readonly ILogger<HookManager> _logger;
    private readonly ConcurrentDictionary<string, ManagedHookEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<HookRegistrationInfo> _failedRegistrations = new();
    private long _sequence;
    private bool _disposed;

    public HookManager(ILogger<HookManager> logger)
    {
        _logger = logger;
    }

    public string ResourceName => "runtime hook(s)";

    private sealed class ActionDisposable : IDisposable
    {
        private Action? _action;
        public ActionDisposable(Action action) => _action = action;
        public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
    }

    private sealed class ManagedHookEntry : IMethodHookHandle
    {
        private readonly HookManager _manager;
        private readonly object _sync = new();
        private readonly IDisposable _nativeHook;
        private readonly Action _apply;
        private readonly Action _undo;
        private readonly Func<bool> _isApplied;
        private bool _disposed;
        private bool _enabled = true;

        private long _invocations;
        private long _exceptions;
        private double _totalElapsedMs;
        private double _maxElapsedMs;
        private string? _lastError;

        public ManagedHookEntry(
            HookManager manager,
            string hookId,
            string ownerId,
            MethodBase target,
            string signature,
            HookKind kind,
            int priority,
            bool isHighRisk,
            string? description,
            IReadOnlyList<string> beforeIds,
            IReadOnlyList<string> afterIds,
            IDisposable nativeHook,
            Action apply,
            Action undo,
            Func<bool> isApplied)
        {
            _manager = manager;
            HookId = hookId;
            OwnerId = ownerId;
            TargetMethod = target;
            Signature = signature;
            Kind = kind;
            Priority = priority;
            IsHighRisk = isHighRisk;
            Description = description;
            BeforeIds = beforeIds;
            AfterIds = afterIds;
            _nativeHook = nativeHook;
            _apply = apply;
            _undo = undo;
            _isApplied = isApplied;
            RegisteredAtUtc = DateTimeOffset.UtcNow;
        }

        public string HookId { get; }
        public string OwnerId { get; }
        public MethodBase TargetMethod { get; }
        public string Signature { get; }
        public HookKind Kind { get; }
        public int Priority { get; }
        public bool IsHighRisk { get; }
        public string? Description { get; }
        public IReadOnlyList<string> BeforeIds { get; }
        public IReadOnlyList<string> AfterIds { get; }
        public DateTimeOffset RegisteredAtUtc { get; }
        public bool IsActive => !_disposed && _enabled && _isApplied();

        public bool IsEnabledFlag => !_disposed && _enabled;

        public void RecordInvocation(double elapsedMs, Exception? ex)
        {
            lock (_sync)
            {
                _invocations++;
                _totalElapsedMs += elapsedMs;
                if (elapsedMs > _maxElapsedMs)
                {
                    _maxElapsedMs = elapsedMs;
                }

                if (ex is not null)
                {
                    _exceptions++;
                    _lastError = $"{ex.GetType().Name}: {ex.Message}";
                }
            }
        }

        public void SetEnabled(bool enabled)
        {
            lock (_sync)
            {
                if (_disposed || _enabled == enabled)
                {
                    return;
                }

                _enabled = enabled;
                if (enabled)
                {
                    _apply();
                }
                else
                {
                    _undo();
                }
            }
        }

        public HookRegistrationInfo GetInfo()
        {
            lock (_sync)
            {
                return new HookRegistrationInfo(
                    HookId,
                    OwnerId,
                    Signature,
                    Kind,
                    Priority,
                    IsActive,
                    IsHighRisk,
                    Description,
                    BeforeIds,
                    AfterIds,
                    _invocations,
                    _totalElapsedMs,
                    _maxElapsedMs,
                    _exceptions,
                    _lastError,
                    RegisteredAtUtc);
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _enabled = false;
                try
                {
                    _nativeHook.Dispose();
                }
                catch (Exception ex)
                {
                    _manager._logger.LogError(ex, "Error disposing native MonoMod hook '{HookId}' owned by '{OwnerId}'.", HookId, OwnerId);
                }
            }

            _manager._entries.TryRemove(HookId, out _);
        }
    }

    public IMethodHookHandle AddPrefix(string ownerId, MethodBase target, Action<HookInvocationContext> prefix, HookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        return AddBeforeAfterInternal(ownerId, target, prefix, null, HookKind.Prefix, options);
    }

    public IMethodHookHandle AddPostfix(string ownerId, MethodBase target, Action<HookInvocationContext> postfix, HookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(postfix);
        return AddBeforeAfterInternal(ownerId, target, null, postfix, HookKind.Postfix, options);
    }

    public IMethodHookHandle AddBeforeAfter(
        string ownerId,
        MethodBase target,
        Action<HookInvocationContext>? before,
        Action<HookInvocationContext>? after,
        HookOptions? options = null)
    {
        if (before is null && after is null)
        {
            throw new ArgumentException("At least one of 'before' or 'after' callbacks must be provided.");
        }

        return AddBeforeAfterInternal(ownerId, target, before, after, before is not null ? HookKind.Prefix : HookKind.Postfix, options);
    }

    private IMethodHookHandle AddBeforeAfterInternal(
        string ownerId,
        MethodBase target,
        Action<HookInvocationContext>? before,
        Action<HookInvocationContext>? after,
        HookKind kind,
        HookOptions? options)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(target);

        if (target is not MethodInfo methodInfo)
        {
            throw new NotSupportedException("Prefix/Postfix hooks require a MethodInfo. Use AddOnHook or AddILHook for constructors.");
        }

        options ??= new HookOptions();
        string hookId = NextHookId(ownerId, kind);
        string sig = FormatSignature(target);
        bool highRisk = IsHighRiskTarget(sig);
        DetourConfig config = CreateDetourConfig(ownerId, options);

        ManagedHookEntry? entryRef = null;
        var state = new PrefixPostfixDispatchState(
            methodInfo,
            ownerId,
            before,
            after,
            () => entryRef?.IsEnabledFlag ?? true,
            (ms, ex) => entryRef?.RecordInvocation(ms, ex),
            _logger);

        try
        {
            Delegate shim = DynamicHookShimFactory.CreateShimDelegate(methodInfo, state);
            var native = new Hook(target, shim, config, applyByDefault: true);
            var nativeWithRelease = new ActionDisposable(() =>
            {
                native.Dispose();
                state.Release();
            });
            entryRef = new ManagedHookEntry(
                this,
                hookId,
                ownerId,
                target,
                sig,
                kind,
                options.Priority,
                highRisk,
                options.Description,
                options.Before ?? Array.Empty<string>(),
                options.After ?? Array.Empty<string>(),
                nativeWithRelease,
                native.Apply,
                native.Undo,
                () => native.IsApplied);

            RegisterEntry(entryRef);
            return entryRef;
        }
        catch (Exception ex)
        {
            RecordFailedRegistration(hookId, ownerId, sig, kind, options, highRisk, ex);
            throw;
        }
    }

    public IMethodHookHandle AddOnHook(string ownerId, MethodBase target, Delegate detour, HookOptions? options = null)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(detour);

        options ??= new HookOptions();
        string hookId = NextHookId(ownerId, HookKind.OnDetour);
        string sig = FormatSignature(target);
        bool highRisk = IsHighRiskTarget(sig);
        DetourConfig config = CreateDetourConfig(ownerId, options);

        try
        {
            var native = new Hook(target, detour, config, applyByDefault: true);
            var entry = new ManagedHookEntry(
                this,
                hookId,
                ownerId,
                target,
                sig,
                HookKind.OnDetour,
                options.Priority,
                highRisk,
                options.Description,
                options.Before ?? Array.Empty<string>(),
                options.After ?? Array.Empty<string>(),
                native,
                native.Apply,
                native.Undo,
                () => native.IsApplied);

            RegisterEntry(entry);
            return entry;
        }
        catch (Exception ex)
        {
            RecordFailedRegistration(hookId, ownerId, sig, HookKind.OnDetour, options, highRisk, ex);
            throw;
        }
    }

    public IMethodHookHandle AddILHook(string ownerId, MethodBase target, ILContext.Manipulator manipulator, HookOptions? options = null)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(manipulator);

        options ??= new HookOptions();
        string hookId = NextHookId(ownerId, HookKind.ILHook);
        string sig = FormatSignature(target);
        bool highRisk = true; // All IL patches are explicitly audited as high-risk advanced operations.
        DetourConfig config = CreateDetourConfig(ownerId, options);

        try
        {
            var native = new ILHook(target, manipulator, config, applyByDefault: true);
            var entry = new ManagedHookEntry(
                this,
                hookId,
                ownerId,
                target,
                sig,
                HookKind.ILHook,
                options.Priority,
                highRisk,
                options.Description,
                options.Before ?? Array.Empty<string>(),
                options.After ?? Array.Empty<string>(),
                native,
                native.Apply,
                native.Undo,
                () => native.IsApplied);

            RegisterEntry(entry);
            return entry;
        }
        catch (Exception ex)
        {
            RecordFailedRegistration(hookId, ownerId, sig, HookKind.ILHook, options, highRisk, ex);
            throw;
        }
    }

    public int UnregisterOwner(string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return 0;
        }

        int removed = 0;
        foreach (ManagedHookEntry entry in _entries.Values.ToArray())
        {
            if (string.Equals(entry.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase))
            {
                entry.Dispose();
                removed++;
            }
        }

        return removed;
    }

    public int CleanupOwner(string ownerId) => UnregisterOwner(ownerId);

    public ApiRuntimeStatusSnapshot GetStatus()
    {
        HookRegistrationInfo[] all = GetAllHooks().ToArray();
        HookConflictInfo[] conflicts = GetConflicts().ToArray();
        int active = all.Count(h => h.IsActive);
        int failed = _failedRegistrations.Count;
        int highRisk = all.Count(h => h.IsHighRisk);
        long invocations = all.Sum(h => h.InvocationCount);
        long exceptions = all.Sum(h => h.ExceptionCount);

        return new ApiRuntimeStatusSnapshot(
            "2.0",
            all.Length,
            active,
            failed,
            conflicts.Length,
            highRisk,
            invocations,
            exceptions);
    }

    public IReadOnlyList<HookRegistrationInfo> GetAllHooks() =>
        _entries.Values
            .Select(e => e.GetInfo())
            .OrderBy(h => h.TargetMethodSignature, StringComparer.Ordinal)
            .ThenByDescending(h => h.Priority)
            .ToArray();

    public IReadOnlyList<HookRegistrationInfo> GetHooksForOwner(string ownerId) =>
        _entries.Values
            .Where(e => string.Equals(e.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.GetInfo())
            .OrderBy(h => h.TargetMethodSignature, StringComparer.Ordinal)
            .ToArray();

    public IReadOnlyList<HookRegistrationInfo> InspectMethod(string methodFilter)
    {
        if (string.IsNullOrWhiteSpace(methodFilter))
        {
            return GetAllHooks();
        }

        return _entries.Values
            .Select(e => e.GetInfo())
            .Where(h => h.TargetMethodSignature.Contains(methodFilter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(h => h.Priority)
            .ThenBy(h => h.RegisteredAtUtc)
            .ToArray();
    }

    public IReadOnlyList<HookConflictInfo> GetConflicts()
    {
        var conflicts = new List<HookConflictInfo>();
        HookRegistrationInfo[] hooks = GetAllHooks().ToArray();

        foreach (IGrouping<string, HookRegistrationInfo> group in hooks.GroupBy(h => h.TargetMethodSignature, StringComparer.Ordinal))
        {
            HookRegistrationInfo[] list = group.ToArray();
            if (list.Length <= 1)
            {
                continue;
            }

            // Duplicate hooks by same owner on same method
            foreach (IGrouping<string, HookRegistrationInfo> byOwner in list.GroupBy(h => h.OwnerId, StringComparer.OrdinalIgnoreCase))
            {
                if (byOwner.Count() > 1)
                {
                    conflicts.Add(new HookConflictInfo(
                        "Warning",
                        "DuplicateOwnerHook",
                        group.Key,
                        byOwner.Select(x => x.HookId).ToArray(),
                        new[] { byOwner.Key },
                        $"Plugin '{byOwner.Key}' registered {byOwner.Count()} hooks on '{group.Key}'."));
                }
            }

            // Multiple IL hooks on same method (high risk of instruction cursor mismatch)
            HookRegistrationInfo[] ilHooks = list.Where(h => h.Kind == HookKind.ILHook).ToArray();
            if (ilHooks.Length > 1)
            {
                conflicts.Add(new HookConflictInfo(
                    "High",
                    "MultipleILHooks",
                    group.Key,
                    ilHooks.Select(x => x.HookId).ToArray(),
                    ilHooks.Select(x => x.OwnerId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    $"{ilHooks.Length} IL hooks patch '{group.Key}'; instruction offsets may conflict."));
            }

            // Multiple distinct plugins detouring same method
            string[] owners = list.Select(h => h.OwnerId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (owners.Length > 1)
            {
                conflicts.Add(new HookConflictInfo(
                    "Info",
                    "MultiPluginDetourChain",
                    group.Key,
                    list.Select(x => x.HookId).ToArray(),
                    owners,
                    $"{owners.Length} plugins ({string.Join(", ", owners)}) hook '{group.Key}'. Execution follows priority descending."));
            }
        }

        foreach (HookRegistrationInfo failed in _failedRegistrations)
        {
            conflicts.Add(new HookConflictInfo(
                "Error",
                "FailedHookRegistration",
                failed.TargetMethodSignature,
                new[] { failed.HookId },
                new[] { failed.OwnerId },
                $"Hook '{failed.HookId}' ({failed.Kind}) failed to apply: {failed.LastError}"));
        }

        return conflicts;
    }

    public IReadOnlyList<HookPerformanceInfo> GetSlowestHooks(int topCount = 10)
    {
        return _entries.Values
            .Select(e => e.GetInfo())
            .Select(h => new HookPerformanceInfo(
                h.HookId,
                h.OwnerId,
                h.TargetMethodSignature,
                h.InvocationCount,
                h.InvocationCount > 0 ? h.TotalElapsedMs / h.InvocationCount : 0d,
                h.MaxElapsedMs,
                h.TotalElapsedMs,
                h.ExceptionCount))
            .OrderByDescending(p => p.TotalMs)
            .ThenByDescending(p => p.MaxMs)
            .Take(Math.Max(1, topCount))
            .ToArray();
    }

    public bool TrySetHookEnabled(string hookId, bool enabled)
    {
        if (_entries.TryGetValue(hookId, out ManagedHookEntry? entry))
        {
            entry.SetEnabled(enabled);
            return true;
        }

        return false;
    }

    public int DisableAllHooksForOwner(string ownerId)
    {
        int count = 0;
        foreach (ManagedHookEntry entry in _entries.Values)
        {
            if (string.Equals(entry.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase) && entry.IsActive)
            {
                entry.SetEnabled(false);
                count++;
            }
        }

        return count;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (ManagedHookEntry entry in _entries.Values.ToArray())
        {
            entry.Dispose();
        }
    }

    private void RegisterEntry(ManagedHookEntry entry)
    {
        _entries[entry.HookId] = entry;
        if (entry.IsHighRisk)
        {
            _logger.LogWarning(
                "Advanced high-risk {Kind} hook '{HookId}' registered by '{OwnerId}' on {Method} (priority={Priority}).",
                entry.Kind, entry.HookId, entry.OwnerId, entry.Signature, entry.Priority);
        }
        else
        {
            _logger.LogInformation(
                "Registered {Kind} hook '{HookId}' by '{OwnerId}' on {Method} (priority={Priority}).",
                entry.Kind, entry.HookId, entry.OwnerId, entry.Signature, entry.Priority);
        }
    }

    private void RecordFailedRegistration(
        string hookId,
        string ownerId,
        string sig,
        HookKind kind,
        HookOptions options,
        bool highRisk,
        Exception ex)
    {
        _failedRegistrations.Enqueue(new HookRegistrationInfo(
            hookId,
            ownerId,
            sig,
            kind,
            options.Priority,
            false,
            highRisk,
            options.Description,
            options.Before ?? Array.Empty<string>(),
            options.After ?? Array.Empty<string>(),
            0,
            0d,
            0d,
            1,
            $"{ex.GetType().Name}: {ex.Message}",
            DateTimeOffset.UtcNow));

        _logger.LogError(ex, "Failed to install {Kind} hook '{HookId}' by '{OwnerId}' on {Method}.", kind, hookId, ownerId, sig);
    }

    private string NextHookId(string ownerId, HookKind kind) =>
        $"{ownerId}:{kind.ToString().ToLowerInvariant()}:{Interlocked.Increment(ref _sequence)}";

    // The MonoMod config id is the owner, because Before/After match ids and plugins can only know owner ids.
    private static DetourConfig CreateDetourConfig(string ownerId, HookOptions options) =>
        new(ownerId, priority: options.Priority, before: options.Before, after: options.After);

    private static bool IsHighRiskTarget(string signature)
    {
        for (int i = 0; i < HighRiskTypeMarkers.Length; i++)
        {
            if (signature.Contains(HighRiskTypeMarkers[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string FormatSignature(MethodBase method)
    {
        string typeName = method.DeclaringType?.FullName ?? "<global>";
        string args = string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name));
        return $"{typeName}.{method.Name}({args})";
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
