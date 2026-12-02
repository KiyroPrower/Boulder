using System.Runtime.CompilerServices;
using Boulder.Hooking;
using Microsoft.Extensions.Logging.Abstractions;
using MonoMod.Cil;
using Mono.Cecil.Cil;
using Xunit;

namespace Boulder.Tests;

public sealed class Api2HookingTests : IDisposable
{
    private readonly HookManager _hooks = new(NullLogger<HookManager>.Instance);

    public void Dispose() => _hooks.Dispose();

    // Each test hooks its own target so the tests stay independent.
    private static class Throwing
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Run(int value) => throw new ArgumentOutOfRangeException(nameof(value));
    }

    private static class Typed
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Run(int value) => value + 1;
    }

    private static class Chain
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string Run(string value) => value + "|orig";
    }

    private static class Il
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Run(int value) => value * 2;
    }

    private struct Counter
    {
        public int Value;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public int Next() => ++Value;
    }

    [Fact]
    public void PrefixHook_KeepsTheOriginalExceptionType()
    {
        using var hook = _hooks.AddPrefix("a", typeof(Throwing).GetMethod(nameof(Throwing.Run))!, _ => { });

        Assert.Throws<ArgumentOutOfRangeException>(() => Throwing.Run(1));
    }

    [Fact]
    public void Postfix_WrongReturnType_IsIsolatedAndKeepsTheOriginalResult()
    {
        using var hook = _hooks.AddPostfix("a", typeof(Typed).GetMethod(nameof(Typed.Run))!, c => c.ReturnValue = "text");

        Assert.Equal(6, Typed.Run(5));
        Assert.Equal(1, _hooks.GetHooksForOwner("a").Single().ExceptionCount);
    }

    [Fact]
    public void ThrowingPrefixAndPostfix_AreIsolated_AndAreCounted()
    {
        var target = typeof(Typed).GetMethod(nameof(Typed.Run))!;
        using var prefix = _hooks.AddPrefix("a", target, _ => throw new InvalidOperationException("boom"));
        using var postfix = _hooks.AddPostfix("b", target, _ => throw new InvalidOperationException("boom"));

        Assert.Equal(6, Typed.Run(5));
        Assert.All(_hooks.GetAllHooks(), h => Assert.True(h.ExceptionCount >= 1));
    }

    private IMethodHookHandle Wrap(string owner, string tag, HookOptions options) =>
        _hooks.AddOnHook(owner, typeof(Chain).GetMethod(nameof(Chain.Run))!,
            new Func<Func<string, string>, string, string>((orig, value) => orig(value) + "|" + tag), options);

    [Fact]
    public void HigherPriority_RunsOutermost()
    {
        using var low = Wrap("low", "low", new HookOptions { Priority = -10 });
        using var high = Wrap("high", "high", new HookOptions { Priority = 10 });

        // The outermost hook appends last.
        Assert.Equal("x|orig|low|high", Chain.Run("x"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BeforeAndAfter_AcceptPluginIds(bool firstRunsOutside)
    {
        using var first = Wrap("plugin.first", "first", new HookOptions());
        using var second = Wrap("plugin.second", "second", firstRunsOutside
            ? new HookOptions { After = new[] { "plugin.first" } }
            : new HookOptions { Before = new[] { "plugin.first" } });

        Assert.Equal(firstRunsOutside ? "x|orig|second|first" : "x|orig|first|second", Chain.Run("x"));
    }

    [Fact]
    public void ILHook_RewritesTheBody_AndDisposeRestoresIt()
    {
        var target = typeof(Il).GetMethod(nameof(Il.Run))!;
        Assert.Equal(10, Il.Run(5));

        using (_hooks.AddILHook("a", target, il =>
        {
            var cursor = new ILCursor(il);
            while (cursor.TryGotoNext(MoveType.Before, i => i.OpCode == OpCodes.Ret))
            {
                cursor.EmitDelegate<Func<int, int>>(v => v + 1000);
                cursor.Index++;
            }
        }))
        {
            Assert.Equal(1010, Il.Run(5));
        }

        Assert.Equal(10, Il.Run(5));
        Assert.Empty(_hooks.GetAllHooks());
    }

    [Fact]
    public void FailingILManipulator_ThrowsRecordsAndLeavesTheMethodUntouched()
    {
        var target = typeof(Il).GetMethod(nameof(Il.Run))!;

        Assert.ThrowsAny<Exception>(() => _hooks.AddILHook("a", target, _ => throw new InvalidOperationException("bad patch")));

        Assert.Equal(10, Il.Run(5));
        Assert.Contains(_hooks.GetConflicts(), c => c.ConflictKind == "FailedHookRegistration");
    }

    [Fact]
    public void StructInstanceMethod_IsRejectedUpFront()
    {
        Assert.Throws<NotSupportedException>(() => _hooks.AddPrefix("a", typeof(Counter).GetMethod(nameof(Counter.Next))!, _ => { }));
        Assert.Equal(1, new Counter().Next());
    }

    [Fact]
    public void DisableEnableAndOwnerCleanup_ChangeRealBehaviour()
    {
        using var hook = _hooks.AddPostfix("a", typeof(Typed).GetMethod(nameof(Typed.Run))!, c => c.ReturnValue = 99);
        Assert.Equal(99, Typed.Run(5));

        Assert.True(_hooks.TrySetHookEnabled(hook.HookId, false));
        Assert.Equal(6, Typed.Run(5));
        _hooks.TrySetHookEnabled(hook.HookId, true);
        Assert.Equal(99, Typed.Run(5));

        Assert.Equal(1, _hooks.CleanupOwner("a"));
        Assert.Equal(6, Typed.Run(5));
    }
}
