using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;

namespace Boulder.Hooking;

/// <summary>
/// Runtime bridge invoked by JIT-emitted Prefix/Postfix detour shims.
/// Handles timing telemetry, argument marshaling, cancellation, and isolated exception reporting.
/// </summary>
public sealed class PrefixPostfixDispatchState
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, PrefixPostfixDispatchState> Registry = new();
    private static int _nextId;

    /// <summary>Entry point invoked by emitted detour shims (open static, so MonoMod sees no target object).</summary>
    public static object? Dispatch(int id, Delegate orig, object? instance, object?[] args) =>
        Registry[id].Invoke(orig, instance, args);

    internal int Id { get; }
    internal void Release() => Registry.TryRemove(Id, out _);

    private readonly MethodInfo _target;
    private readonly string _ownerId;
    private readonly Action<HookInvocationContext>? _prefix;
    private readonly Action<HookInvocationContext>? _postfix;
    private readonly Action<double, Exception?> _recordMetrics;
    private readonly Func<bool> _isEnabled;
    private readonly ILogger _logger;

    internal PrefixPostfixDispatchState(
        MethodInfo target,
        string ownerId,
        Action<HookInvocationContext>? prefix,
        Action<HookInvocationContext>? postfix,
        Func<bool> isEnabled,
        Action<double, Exception?> recordMetrics,
        ILogger logger)
    {
        _target = target;
        _ownerId = ownerId;
        _prefix = prefix;
        _postfix = postfix;
        _isEnabled = isEnabled;
        _recordMetrics = recordMetrics;
        _logger = logger;
        Id = Interlocked.Increment(ref _nextId);
        Registry[Id] = this;
    }

    public object? Invoke(Delegate orig, object? instance, object?[] args)
    {
        if (!_isEnabled())
        {
            return InvokeOrig(orig, instance, args);
        }

        long start = Stopwatch.GetTimestamp();
        Exception? hookFailure = null;
        var ctx = new HookInvocationContext(_ownerId, _target, instance, args);
        object?[] originalArgs = (object?[])args.Clone();

        if (_prefix is not null)
        {
            try
            {
                _prefix(ctx);
            }
            catch (Exception ex)
            {
                hookFailure = ex;
                _logger.LogError(ex, "Isolated exception in Prefix hook owned by '{OwnerId}' on {Method}.",
                    _ownerId, $"{_target.DeclaringType?.FullName}.{_target.Name}");
            }
        }

        object? result;
        if (ctx.IsCancelled)
        {
            result = Accept(ctx.ReturnValue, null, ref hookFailure);
        }
        else
        {
            if (!ArgumentsFit(ctx.Arguments))
            {
                hookFailure = Reject("Prefix assigned an argument of the wrong type; the original arguments were used.");
                Array.Copy(originalArgs, ctx.Arguments, originalArgs.Length);
            }

            result = InvokeOrig(orig, instance, ctx.Arguments);
            ctx.ReturnValue = result;
        }

        if (_postfix is not null)
        {
            try
            {
                _postfix(ctx);
                result = Accept(ctx.ReturnValue, result, ref hookFailure);
            }
            catch (Exception ex)
            {
                hookFailure = ex;
                _logger.LogError(ex, "Isolated exception in Postfix hook owned by '{OwnerId}' on {Method}.",
                    _ownerId, $"{_target.DeclaringType?.FullName}.{_target.Name}");
            }
        }

        double elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        _recordMetrics(elapsedMs, hookFailure);

        if (_target.ReturnType == typeof(void))
        {
            return null;
        }

        if (result is null && _target.ReturnType.IsValueType)
        {
            return Activator.CreateInstance(_target.ReturnType);
        }

        return result;
    }

    /// <summary>A value the shim cannot cast would throw inside the game's own call, so it is refused here.</summary>
    private object? Accept(object? proposed, object? fallback, ref Exception? failure)
    {
        Type type = _target.ReturnType;
        if (type == typeof(void) || proposed is null || type.IsInstanceOfType(proposed))
        {
            return proposed;
        }

        failure = Reject($"Hook returned '{proposed.GetType().Name}' where '{type.Name}' is required; the value was ignored.");
        return fallback;
    }

    private bool ArgumentsFit(object?[] arguments)
    {
        ParameterInfo[] parameters = _target.GetParameters();
        for (int i = 0; i < parameters.Length; i++)
        {
            Type type = parameters[i].ParameterType;
            if (arguments[i] is null ? type.IsValueType && Nullable.GetUnderlyingType(type) is null : !type.IsInstanceOfType(arguments[i]))
            {
                return false;
            }
        }

        return true;
    }

    private Exception Reject(string message)
    {
        var error = new InvalidCastException(message);
        _logger.LogError(error, "Invalid value from a hook owned by '{OwnerId}' on {Method}.",
            _ownerId, $"{_target.DeclaringType?.FullName}.{_target.Name}");
        return error;
    }

    private object? InvokeOrig(Delegate orig, object? instance, object?[] args)
    {
        object?[] fullArgs = args;
        if (!_target.IsStatic)
        {
            fullArgs = new object?[args.Length + 1];
            fullArgs[0] = instance;
            Array.Copy(args, 0, fullArgs, 1, args.Length);
        }

        try
        {
            return orig.DynamicInvoke(fullArgs);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // Callers must see the exception the unhooked method would have thrown.
            ExceptionDispatchInfo.Throw(ex.InnerException);
            throw;
        }
    }
}

/// <summary>
/// Dynamically generates exact-signature detour delegates compatible with <c>MonoMod.RuntimeDetour.Hook</c>
/// for arbitrary static or instance target methods so plugins can attach Prefix/Postfix hooks safely.
/// </summary>
internal static class DynamicHookShimFactory
{
    private static readonly MethodInfo DispatchInvokeMethod =
        typeof(PrefixPostfixDispatchState).GetMethod(nameof(PrefixPostfixDispatchState.Dispatch), BindingFlags.Public | BindingFlags.Static)!;

    public static Delegate CreateShimDelegate(MethodInfo target, PrefixPostfixDispatchState state)
    {
        ParameterInfo[] targetParams = target.GetParameters();
        for (int i = 0; i < targetParams.Length; i++)
        {
            if (targetParams[i].ParameterType.IsByRef)
            {
                throw new NotSupportedException(
                    $"Method '{target.DeclaringType?.FullName}.{target.Name}' has by-ref parameter '{targetParams[i].Name}'. " +
                    "Use IHookManager.AddOnHook with a strongly-typed delegate for ref/out/in parameters.");
            }
        }

        bool isInstance = !target.IsStatic;
        Type? declaringType = target.DeclaringType
            ?? throw new InvalidOperationException($"Method '{target.Name}' has no declaring type.");
        if (isInstance && declaringType.IsValueType)
        {
            throw new NotSupportedException(
                $"Method '{declaringType.FullName}.{target.Name}' is an instance method of a struct. " +
                "Use IHookManager.AddOnHook with a delegate that takes the instance by ref.");
        }

        // Orig delegate signature: (TInstance?, TArg0, TArg1, ...) -> TReturn
        var origParamTypes = new List<Type>(targetParams.Length + (isInstance ? 1 : 0));
        if (isInstance)
        {
            origParamTypes.Add(declaringType);
        }

        foreach (ParameterInfo p in targetParams)
        {
            origParamTypes.Add(p.ParameterType);
        }

        Type origDelegateType = BuildDelegateType(origParamTypes, target.ReturnType);

        // Detour method signature (bound to PrefixPostfixDispatchState as arg0):
        // (PrefixPostfixDispatchState state, TOrig orig, TInstance? self, TArg0, ...) -> TReturn
        var dmParamTypes = new List<Type>(origParamTypes.Count + 1)
        {
            origDelegateType
        };
        dmParamTypes.AddRange(origParamTypes);

        var dm = new DynamicMethod(
            $"BoulderShim_{declaringType.Name}_{target.Name}_{Guid.NewGuid():N}",
            target.ReturnType,
            dmParamTypes.ToArray(),
            typeof(DynamicHookShimFactory).Module,
            skipVisibility: true);

        ILGenerator il = dm.GetILGenerator();

        // Push state id, then orig delegate (arg 0)
        il.Emit(OpCodes.Ldc_I4, state.Id);
        il.Emit(OpCodes.Ldarg_0);

        // Push instance (arg 1 if instance method, else null)
        if (isInstance)
        {
            il.Emit(OpCodes.Ldarg_1);
            if (declaringType.IsValueType)
            {
                il.Emit(OpCodes.Box, declaringType);
            }
        }
        else
        {
            il.Emit(OpCodes.Ldnull);
        }

        // Create object?[targetParams.Length] and populate with target arguments
        il.Emit(OpCodes.Ldc_I4, targetParams.Length);
        il.Emit(OpCodes.Newarr, typeof(object));

        int firstArgIndex = isInstance ? 2 : 1;
        for (int i = 0; i < targetParams.Length; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldarg, firstArgIndex + i);
            Type pt = targetParams[i].ParameterType;
            if (pt.IsValueType)
            {
                il.Emit(OpCodes.Box, pt);
            }

            il.Emit(OpCodes.Stelem_Ref);
        }

        // Call state.Invoke(orig, instance, args)
        il.Emit(OpCodes.Call, DispatchInvokeMethod);

        if (target.ReturnType == typeof(void))
        {
            il.Emit(OpCodes.Pop);
        }
        else if (target.ReturnType.IsValueType)
        {
            il.Emit(OpCodes.Unbox_Any, target.ReturnType);
        }
        else
        {
            il.Emit(OpCodes.Castclass, target.ReturnType);
        }

        il.Emit(OpCodes.Ret);

        // Open static delegate: signature (TOrig, TInstance?, TArg0, ...) -> TReturn, no closed target.
        var detourDelegateParamTypes = new List<Type>(origParamTypes.Count + 1) { origDelegateType };
        detourDelegateParamTypes.AddRange(origParamTypes);
        Type detourDelegateType = BuildDelegateType(detourDelegateParamTypes, target.ReturnType);

        return dm.CreateDelegate(detourDelegateType);
    }

    private static Type BuildDelegateType(IReadOnlyList<Type> paramTypes, Type returnType)
    {
        var all = new Type[paramTypes.Count + 1];
        for (int i = 0; i < paramTypes.Count; i++)
        {
            all[i] = paramTypes[i];
        }

        all[paramTypes.Count] = returnType;
        return Expression.GetDelegateType(all);
    }
}
