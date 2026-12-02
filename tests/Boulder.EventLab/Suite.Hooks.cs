using System.Reflection;
using Boulder.Hooking;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.EventLab;

/// <summary>Runtime detours and IL hooks on real engine methods, alone and across plugins.</summary>
public sealed partial class LabPlugin
{
    private const string HookLabId = "boulder.hooklab";
    private const string ExampleHookId = "boulder.example.hook";
    private const string LabSuffix = "|lab";
    private const string ExampleSuffix = "[hooked]";
    private const int HookLabTotal = 501000;

    private delegate int CountOrig(int type);
    private delegate string NameOrig(int id);

    private static MethodInfo NameMethod => typeof(Lang).GetMethod("GetNPCNameValue", new[] { typeof(int) })!;
    private static MethodInfo CountMethod => typeof(NPC).GetMethod("CountNPCS", new[] { typeof(int) })!;

    private static int RealZombies() => Enumerable.Range(0, Main.maxNPCs).Count(i => Main.npc[i].active && Main.npc[i].type == NPCID.Zombie);

    private static ILContext.Manipulator AddOnReturn(int amount) => il =>
    {
        var cursor = new ILCursor(il);
        while (cursor.TryGotoNext(MoveType.Before, i => i.OpCode == OpCodes.Ret))
        {
            cursor.Emit(OpCodes.Ldc_I4, amount);
            cursor.Emit(OpCodes.Add);
            cursor.Index++;
        }
    };

    private async Task<(string Name, int Extra)> Observe() =>
        await Game(() => (Lang.GetNPCNameValue(NPCID.Zombie), NPC.CountNPCS(NPCID.Zombie) - RealZombies()));

    private int HookCount(string owner) => _hooks.GetHooksForOwner(owner).Count;

    private async Task RunHookSuiteAsync()
    {
        await Game(() => NPC.NewNPC(new EntitySource_WorldEvent(), Main.spawnTileX * 16, (Main.spawnTileY - 30) * 16, NPCID.Zombie));

        // ---- two independent plugins, three hook kinds, loaded from disk ----
        string vanilla = "";
        await Case("RuntimeDetour+ILHook", "plugins change real methods", async () =>
        {
            (string name, int extra) = await Observe();
            return Verdict(name.Contains(LabSuffix) && name.Contains(ExampleSuffix) && extra == HookLabTotal, $"name='{name}' countExtra={extra}");
        });
        await Case("Chaining", "two plugins on one method both apply", async () =>
        {
            (string name, _) = await Observe();
            vanilla = name.Replace(LabSuffix, "").Replace(ExampleSuffix, "");
            return Verdict(name.Length == vanilla.Length + LabSuffix.Length + ExampleSuffix.Length, $"vanilla='{vanilla}' hooked='{name}'");
        });
        await Case("Conflicts", "multi-plugin chain is reported", () =>
        {
            var conflict = _hooks.GetConflicts().FirstOrDefault(c => c.ConflictKind == "MultiPluginDetourChain" && c.TargetMethodSignature.Contains("GetNPCNameValue"));
            return Task.FromResult(Verdict(conflict is not null && conflict.InvolvedOwners.Contains(HookLabId) && conflict.InvolvedOwners.Contains(ExampleHookId), conflict?.Message ?? "no conflict"));
        });
        await Case("Diagnostics", "/bapi hooks inspect lists both owners", async () =>
        {
            string output = await Command("bapi hooks inspect GetNPCNameValue");
            return Verdict(output.Contains(HookLabId) && output.Contains(ExampleHookId), output.Split('\n')[0]);
        });

        // ---- unload, reload, hot reload ----
        await Case("Unload", "removes its hooks and restores behaviour", async () =>
        {
            string output = await Command($"bplugins unload {HookLabId}");
            (string name, int extra) = await Observe();
            return Verdict(name == vanilla + ExampleSuffix && extra == 0 && HookCount(HookLabId) == 0, $"name='{name}' extra={extra} hooksLeft={HookCount(HookLabId)} :: {output}");
        });
        string unloadAgain = "";
        await Case("Load", "loads again after unload", async () =>
        {
            unloadAgain = await Command("bplugins load Boulder.HookLab/Boulder.HookLab.dll");
            (_, int extra) = await Observe();
            return Verdict(extra == HookLabTotal && HookCount(HookLabId) == 3, $"extra={extra} hooks={HookCount(HookLabId)} :: {unloadAgain}");
        });
        await Case("Leak", "unloaded plugin AssemblyLoadContext is collected", async () =>
        {
            string output = await Command($"bplugins unload {HookLabId}");
            await Command("bplugins load Boulder.HookLab/Boulder.HookLab.dll");
            return Verdict(output.Contains("ALC collected: True"), output);
        });
        for (int round = 1; round <= 5; round++)
        {
            await Case("HotReload", $"round {round}: no stacked or lost hooks", async () =>
            {
                string output = await Command($"bplugins reload {HookLabId}");
                (string name, int extra) = await Observe();
                int occurrences = name.Split(LabSuffix).Length - 1;
                return Verdict(extra == HookLabTotal && occurrences == 1 && HookCount(HookLabId) == 3, $"extra={extra} suffixes={occurrences} :: {output}");
            });
        }

        await Case("HotReload", "old contexts are collected", async () =>
        {
            string output = await Command($"bplugins reload {HookLabId}");
            return Verdict(output.Contains("collected cleanly"), output);
        });

        await Case("Unload", "both plugins gone restores vanilla exactly", async () =>
        {
            await Command($"bplugins unload {HookLabId}");
            await Command($"bplugins unload {ExampleHookId}");
            (string name, int extra) = await Observe();
            return Verdict(name == vanilla && extra == 0 && _hooks.GetAllHooks().Count == 0, $"name='{name}' extra={extra} hooks={_hooks.GetAllHooks().Count}");
        });

        await RunLeakIsolationCases();
        await RunOwnHookCases(vanilla);
    }

    /// <summary>Loads the hook plugin with one hook kind at a time and checks that each unload is collected.</summary>
    private async Task RunLeakIsolationCases()
    {
        string directory = Path.Combine(Path.GetDirectoryName(_context.DataDirectory)!, HookLabId);
        Directory.CreateDirectory(directory);
        string modeFile = Path.Combine(directory, "mode.txt");
        foreach (string mode in new[] { "none", "postfix", "il", "detour" })
        {
            await Case("Leak", $"collected with hooks: {mode}", async () =>
            {
                File.WriteAllText(modeFile, mode);
                await Command("bplugins load Boulder.HookLab/Boulder.HookLab.dll");
                await Observe(); // Execute the patched methods at least once.
                string output = await Command($"bplugins unload {HookLabId}");
                return Verdict(output.Contains("ALC collected: True"), output);
            });
        }

        File.Delete(modeFile);
    }

    private async Task RunOwnHookCases(string vanilla)
    {
        const string owner = "lab.a";
        const string other = "lab.b";

        await Case("RuntimeDetour", "calls the original and changes its result, then restores", async () =>
        {
            int originalCalls = 0;
            IMethodHookHandle hook = _hooks.AddOnHook(owner, NameMethod, new Func<NameOrig, int, string>((orig, id) =>
            {
                originalCalls++;
                return orig(id) + "!";
            }));
            string hooked = await Game(() => Lang.GetNPCNameValue(NPCID.Zombie));
            hook.Dispose();
            string restored = await Game(() => Lang.GetNPCNameValue(NPCID.Zombie));
            return Verdict(hooked == vanilla + "!" && originalCalls == 1 && restored == vanilla, $"hooked='{hooked}' restored='{restored}'");
        });
        await Case("RuntimeDetour", "can replace the original without calling it", async () =>
        {
            using IMethodHookHandle hook = _hooks.AddOnHook(owner, NameMethod, new Func<NameOrig, int, string>((_, _) => "replaced"));
            string value = await Game(() => Lang.GetNPCNameValue(NPCID.Zombie));
            return Verdict(value == "replaced", value);
        });
        await Case("ILHook", "changes the method body, then restores", async () =>
        {
            IMethodHookHandle hook = _hooks.AddILHook(owner, CountMethod, AddOnReturn(7));
            int patched = (await Observe()).Extra;
            hook.Dispose();
            int restored = (await Observe()).Extra;
            return Verdict(patched == 7 && restored == 0, $"patched={patched} restored={restored}");
        });
        await Case("ILHook", "two IL hooks stack, are reported, and unload independently", async () =>
        {
            IMethodHookHandle first = _hooks.AddILHook(owner, CountMethod, AddOnReturn(1));
            using IMethodHookHandle second = _hooks.AddILHook(other, CountMethod, AddOnReturn(10));
            int both = (await Observe()).Extra;
            bool reported = _hooks.GetConflicts().Any(c => c.ConflictKind == "MultipleILHooks");
            first.Dispose();
            int remaining = (await Observe()).Extra;
            return Verdict(both == 11 && reported && remaining == 10, $"both={both} reported={reported} remaining={remaining}");
        });
        await Case("ILHook", "disable and re-enable", async () =>
        {
            using IMethodHookHandle hook = _hooks.AddILHook(owner, CountMethod, AddOnReturn(3));
            _hooks.TrySetHookEnabled(hook.HookId, false);
            int off = (await Observe()).Extra;
            _hooks.TrySetHookEnabled(hook.HookId, true);
            int on = (await Observe()).Extra;
            return Verdict(off == 0 && on == 3, $"off={off} on={on}");
        });

        await Case("Chaining", "priority decides nesting on the real engine", async () =>
        {
            using IMethodHookHandle low = _hooks.AddOnHook(owner, NameMethod,
                new Func<NameOrig, int, string>((orig, id) => orig(id) + "<low>"), new HookOptions { Priority = -5 });
            using IMethodHookHandle high = _hooks.AddOnHook(other, NameMethod,
                new Func<NameOrig, int, string>((orig, id) => orig(id) + "<high>"), new HookOptions { Priority = 5 });
            string value = await Game(() => Lang.GetNPCNameValue(NPCID.Zombie));
            return Verdict(value == vanilla + "<low><high>", value);
        });
        await Case("Chaining", "Before/After accept plugin ids", async () =>
        {
            using IMethodHookHandle first = _hooks.AddOnHook(owner, NameMethod, new Func<NameOrig, int, string>((orig, id) => orig(id) + "<a>"));
            using IMethodHookHandle second = _hooks.AddOnHook(other, NameMethod,
                new Func<NameOrig, int, string>((orig, id) => orig(id) + "<b>"), new HookOptions { After = new[] { owner } });
            string value = await Game(() => Lang.GetNPCNameValue(NPCID.Zombie));
            return Verdict(value == vanilla + "<b><a>", value);
        });

        await Case("Exceptions", "a throwing prefix is isolated on a real method", async () =>
        {
            using IMethodHookHandle hook = _hooks.AddPrefix(owner, CountMethod, _ => throw new InvalidOperationException("lab"));
            int extra = (await Observe()).Extra;
            return Verdict(extra == 0 && hook.GetInfo().ExceptionCount > 0, $"extra={extra} errors={hook.GetInfo().ExceptionCount}");
        });
        await Case("Exceptions", "a throwing detour reaches the caller (not isolated, by design)", async () =>
        {
            using IMethodHookHandle hook = _hooks.AddOnHook(owner, CountMethod,
                new Func<CountOrig, int, int>((_, _) => throw new InvalidOperationException("lab-detour")));
            string caught = await Game(() =>
            {
                try
                {
                    NPC.CountNPCS(NPCID.Zombie);
                    return "nothing";
                }
                catch (Exception ex)
                {
                    return ex.GetType().Name + ":" + ex.Message;
                }
            });
            return Verdict(caught == "InvalidOperationException:lab-detour", caught);
        });
        await Case("Exceptions", "a failing IL manipulator is refused and recorded", async () =>
        {
            bool threw = false;
            try
            {
                _hooks.AddILHook(owner, CountMethod, _ => throw new InvalidOperationException("lab-il"));
            }
            catch (Exception)
            {
                threw = true;
            }

            int extra = (await Observe()).Extra;
            bool recorded = _hooks.GetConflicts().Any(c => c.ConflictKind == "FailedHookRegistration");
            return Verdict(threw && recorded && extra == 0, $"threw={threw} recorded={recorded} extra={extra}");
        });

        await Case("Instance method", "prefix sees the instance and arguments", async () =>
        {
            MethodInfo find = typeof(NPC).GetMethod("FindBuffIndex")!;
            object? instance = null;
            object? argument = null;
            using IMethodHookHandle hook = _hooks.AddPrefix(owner, find, c =>
            {
                instance = c.Instance;
                argument = c.Arguments[0];
                c.Cancel(42);
            });
            (int result, NPC npc) = await Game(() => (Main.npc[0].FindBuffIndex(5), Main.npc[0]));
            return Verdict(result == 42 && ReferenceEquals(instance, npc) && argument is 5, $"result={result}");
        });

        await Case("Missing method", "differs between targets and is detected up front", () =>
        {
            MethodInfo? activate = typeof(RemoteClient).GetMethod("Activate");
            bool expected = Release >= 329 ? activate is not null : activate is null;
            bool refused = false;
            try
            {
                _hooks.AddPrefix(owner, null!, _ => { });
            }
            catch (ArgumentNullException)
            {
                refused = true;
            }

            return Task.FromResult(Verdict(expected && refused, $"release={Release} RemoteClient.Activate={(activate is null ? "absent" : "present")} nullRefused={refused}"));
        });
        await Case("By-ref parameters", "prefix is refused with guidance", () =>
        {
            MethodInfo byRef = new[] { typeof(NPC), typeof(Player), typeof(Projectile), typeof(WorldGen) }
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .First(m => !m.ContainsGenericParameters && m.GetParameters().Any(p => p.ParameterType.IsByRef));
            try
            {
                _hooks.AddPrefix(owner, byRef, _ => { });
                return Task.FromResult(Verdict(false, $"{byRef.Name} was accepted"));
            }
            catch (NotSupportedException ex)
            {
                return Task.FromResult(Verdict(true, $"{byRef.DeclaringType!.Name}.{byRef.Name}: {ex.Message.Split('.')[0]}"));
            }
        });

        await Case("Cleanup", "owner cleanup removes everything that is left", async () =>
        {
            _hooks.AddILHook(owner, CountMethod, AddOnReturn(5));
            _hooks.AddPostfix(owner, NameMethod, c => c.ReturnValue = "x");
            int removed = _hooks.CleanupOwner(owner);
            (string name, int extra) = await Observe();
            return Verdict(removed == 2 && name == vanilla && extra == 0 && _hooks.GetAllHooks().Count == 0, $"removed={removed}");
        });
    }
}
