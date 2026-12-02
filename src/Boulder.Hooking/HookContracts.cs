using System.Reflection;
using Boulder.Sdk.Diagnostics;
using MonoMod.Cil;

namespace Boulder.Hooking;

/// <summary>Configuration options controlling detour priority, ordering, and duplicate policy.</summary>
public sealed class HookOptions
{
    /// <summary>Numeric priority passed to MonoMod <c>DetourConfig</c>. Higher priority executes outer/earlier.</summary>
    public int Priority { get; init; }

    /// <summary>Plugin (owner) IDs whose hooks on the same method this hook should run before, that is, outside of.</summary>
    public IReadOnlyList<string>? Before { get; init; }

    /// <summary>Plugin (owner) IDs whose hooks on the same method this hook should run after, that is, inside of.</summary>
    public IReadOnlyList<string>? After { get; init; }

    /// <summary>Human-readable description shown in <c>/bapi hooks</c> diagnostics.</summary>
    public string? Description { get; init; }

    /// <summary>If false, registering a second hook by the same owner on the same method raises a conflict warning.</summary>
    public bool AllowDuplicate { get; init; }
}

/// <summary>
/// Invocation context supplied to managed Prefix and Postfix method hooks, supporting argument inspection,
/// argument mutation, cancellation with custom return values, and return-value modification.
/// </summary>
public sealed class HookInvocationContext
{
    public HookInvocationContext(string ownerId, MethodBase targetMethod, object? instance, object?[] arguments)
    {
        OwnerId = ownerId;
        TargetMethod = targetMethod;
        Instance = instance;
        Arguments = arguments;
    }

    /// <summary>Owner plugin ID that registered this hook.</summary>
    public string OwnerId { get; }

    /// <summary>The intercepted method.</summary>
    public MethodBase TargetMethod { get; }

    /// <summary>Target object instance for instance methods, or null for static methods.</summary>
    public object? Instance { get; }

    /// <summary>Mutable argument array forwarded to the original method unless cancelled.</summary>
    public object?[] Arguments { get; }

    /// <summary>Return value produced by the original method (mutable in Postfix or via <see cref="Cancel"/>).</summary>
    public object? ReturnValue { get; set; }

    /// <summary>Gets whether a Prefix hook cancelled execution of the original method.</summary>
    public bool IsCancelled { get; private set; }

    /// <summary>Cancels invocation of the original method and optionally provides the replacement return value.</summary>
    public void Cancel(object? returnValue = null)
    {
        IsCancelled = true;
        ReturnValue = returnValue;
    }
}

/// <summary>Disposable handle representing a single managed runtime hook or IL hook.</summary>
public interface IMethodHookHandle : IDisposable
{
    string HookId { get; }
    string OwnerId { get; }
    MethodBase TargetMethod { get; }
    HookKind Kind { get; }
    int Priority { get; }
    bool IsActive { get; }
    bool IsHighRisk { get; }
    void SetEnabled(bool enabled);
    HookRegistrationInfo GetInfo();
}

/// <summary>
/// Advanced Layer 3 runtime hooking manager built over <c>MonoMod.RuntimeDetour</c>.
/// Tracks all plugin hooks, detects conflicts, records execution telemetry, isolates errors,
/// and automatically disposes detours when plugins unload or hot-reload.
/// </summary>
public interface IHookManager : IHookDiagnosticsProvider, IOwnerResourceCleaner, IDisposable
{
    /// <summary>Installs a Prefix hook executing before <paramref name="target"/> with argument mutation and cancellation support.</summary>
    IMethodHookHandle AddPrefix(string ownerId, MethodBase target, Action<HookInvocationContext> prefix, HookOptions? options = null);

    /// <summary>Installs a Postfix hook executing after <paramref name="target"/> with return-value mutation support.</summary>
    IMethodHookHandle AddPostfix(string ownerId, MethodBase target, Action<HookInvocationContext> postfix, HookOptions? options = null);

    /// <summary>Installs paired Before (Prefix) and After (Postfix) callbacks on <paramref name="target"/>.</summary>
    IMethodHookHandle AddBeforeAfter(
        string ownerId,
        MethodBase target,
        Action<HookInvocationContext>? before,
        Action<HookInvocationContext>? after,
        HookOptions? options = null);

    /// <summary>
    /// Installs a strongly-typed <c>MonoMod.RuntimeDetour.Hook</c> detour whose first parameter is the <c>orig</c> delegate,
    /// followed by <c>self</c> (for instance methods) and the target parameters.
    /// </summary>
    IMethodHookHandle AddOnHook(string ownerId, MethodBase target, Delegate detour, HookOptions? options = null);

    /// <summary>Installs a controlled <c>MonoMod.RuntimeDetour.ILHook</c> with failure capture and conflict tracking.</summary>
    IMethodHookHandle AddILHook(string ownerId, MethodBase target, ILContext.Manipulator manipulator, HookOptions? options = null);

    /// <summary>Disposes and removes all hooks owned by <paramref name="ownerId"/>.</summary>
    int UnregisterOwner(string ownerId);
}

/// <summary>
/// Managed reflection discovery and dynamic invocation service with audited non-public member access.
/// </summary>
public interface IReflectionService
{
    Type? FindType(string fullTypeName);
    IReadOnlyList<Type> FindTypesInNamespace(string namespacePrefix, Assembly? assembly = null);
    IReadOnlyList<Type> FindTypesImplementing<TContract>(Assembly? assembly = null);
    MethodInfo? FindMethod(Type type, string methodName, Type[]? parameterTypes = null, bool includeNonPublic = true);
    PropertyInfo? FindProperty(Type type, string propertyName, bool includeNonPublic = true);
    FieldInfo? FindField(Type type, string fieldName, bool includeNonPublic = true);
    object? InvokeMethod(object? instance, MethodInfo method, params object?[] args);
    object? GetFieldValue(object? instance, FieldInfo field);
    void SetFieldValue(object? instance, FieldInfo field, object? value);
    object? GetPropertyValue(object? instance, PropertyInfo property);
    void SetPropertyValue(object? instance, PropertyInfo property, object? value);
}
