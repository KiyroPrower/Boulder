using System.Reflection;
using Boulder.Hooking;
using Boulder.Sdk.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Boulder.Tests;

public class HookManagerTests
{
    public static class Target
    {
        public static int Add(int a, int b) => a + b;
        public static string Greet(string n) => "hi " + n;
    }

    private static MethodInfo M(string name) => typeof(Target).GetMethod(name)!;

    [Fact]
    public void Prefix_ModifiesArguments_Postfix_ModifiesReturn_AndCleanupRestores()
    {
        using var hm = new HookManager(NullLogger<HookManager>.Instance);
        Assert.Equal(5, Target.Add(2, 3));

        hm.AddPrefix("t.plugin", M(nameof(Target.Add)), c => c.Arguments[0] = 10);
        Assert.Equal(13, Target.Add(2, 3));

        hm.AddPostfix("t.plugin", M(nameof(Target.Add)), c => c.ReturnValue = (int)c.ReturnValue! * 2);
        Assert.Equal(26, Target.Add(2, 3));
        Assert.Equal(2, hm.GetHooksForOwner("t.plugin").Count);
        Assert.Contains(hm.GetConflicts(), x => x.ConflictKind == "DuplicateOwnerHook");

        Assert.Equal(2, hm.CleanupOwner("t.plugin"));
        Assert.Equal(5, Target.Add(2, 3));
    }

    [Fact]
    public void Prefix_Cancel_SkipsOriginal_AndPluginExceptionIsIsolated()
    {
        using var hm = new HookManager(NullLogger<HookManager>.Instance);
        hm.AddPrefix("a", M(nameof(Target.Greet)), c => c.Cancel("blocked"));
        Assert.Equal("blocked", Target.Greet("x"));
        hm.UnregisterOwner("a");
        Assert.Equal("hi x", Target.Greet("x"));

        hm.AddPrefix("b", M(nameof(Target.Greet)), _ => throw new InvalidOperationException("boom"));
        Assert.Equal("hi x", Target.Greet("x"));
        Assert.Equal(1, hm.GetAllHooks()[0].ExceptionCount);
        hm.UnregisterOwner("b");
    }

    [Fact]
    public void Disable_Enable_TogglesBehavior()
    {
        using var hm = new HookManager(NullLogger<HookManager>.Instance);
        var h = hm.AddPrefix("c", M(nameof(Target.Add)), c => c.Arguments[1] = 100);
        Assert.Equal(102, Target.Add(2, 3));
        Assert.True(hm.TrySetHookEnabled(h.HookId, false));
        Assert.Equal(5, Target.Add(2, 3));
        Assert.True(hm.TrySetHookEnabled(h.HookId, true));
        Assert.Equal(102, Target.Add(2, 3));
        hm.UnregisterOwner("c");
        Assert.Equal(HookKind.Prefix, h.Kind);
    }
}
