# API 2.0 — Runtime detour and IL hook validation

Everything here ran on the real Terraria engine (suite `hooks`, results in `results/hooks-native-1.4.5.8.json` and `results/hooks-native-1.4.6.1.json`), plus unit tests on managed methods. Reproduce:

```powershell
powershell -File scripts/run-api2-lab.ps1 -Suite hooks -Target 1.4.6.1
powershell -File scripts/run-api2-lab.ps1 -Suite hooks -Target 1.4.5.8
dotnet test tests/Boulder.Tests -c Release --filter "Api2HookingTests|Api2UnloadTests"
```

**Result: 32 of 32 engine checks passed on both targets**, and the unit tests pass.

## What was proven

| Area | Proof |
| :--- | :--- |
| Runtime detour on a real method | `Lang.GetNPCNameValue` and `NPC.CountNPCS` were wrapped with `AddOnHook`; the result changed, the original was called exactly once, and after `Dispose` the original result came back |
| Replacing without calling the original | A detour that never calls `orig` replaced the result |
| IL hook on a real method | `NPC.CountNPCS` was rewritten at every `ret`; disposing restored the exact original value |
| Chaining | A detour wraps an IL-patched body (`+501000` = IL `+500000` and detour `+1000`); two plugins on one method both apply |
| Priority | Higher `HookOptions.Priority` is the outermost hook; same on the real engine and in unit tests |
| `Before`/`After` | Accept **plugin (owner) ids**; verified in both directions |
| Several plugins | HookLab, `Boulder.Example.AdvancedHook` and the lab hooked the same methods at once; `/bapi hooks conflicts` reported `MultiPluginDetourChain`, `MultipleILHooks` |
| Prefix and postfix | Argument inspection, cancellation with a replacement return, return-value change, instance methods (`Instance` is the real `NPC`) |
| Exceptions | A throwing prefix or postfix is isolated and counted; a throwing detour reaches the caller (by design); a failing IL manipulator is refused, recorded as `FailedHookRegistration`, and leaves the method untouched |
| Unload | The plugin's hooks are removed and vanilla behaviour is restored exactly; after unloading both hook plugins `GetAllHooks()` is empty |
| Hot reload | Five consecutive reloads: no stacked or missing hooks, same results every round |
| Memory | Unloaded plugins are collected (`ALC collected: True`) with every hook kind, and with no hooks |
| Missing methods | `RemoteClient.Activate` exists only on 1.4.6.1; the lookup returns null on 1.4.5.8 and `AddPrefix(null)` throws `ArgumentNullException` up front |
| By-ref parameters | Managed prefix/postfix is refused with guidance to use `AddOnHook` |

## Bugs this validation found and fixed

1. A managed prefix/postfix wrapped any exception thrown by the original method in `TargetInvocationException`, so a hooked method changed the exception type its callers saw.
2. A hook returning a value of the wrong type crashed the **caller** with `InvalidCastException`; now it is logged, counted and ignored.
3. A hook assigning an argument of the wrong type crashed the call; now the original arguments are used.
4. `HookOptions.Before/After` documented "hook ids or owner ids", but the detour id was a generated hook id, so owner ids were silently ignored. The id is now the owner.
5. Hooking an instance method of a struct failed with an unclear `ArgumentException`; it is now a `NotSupportedException` that points to `AddOnHook`.
6. **Hot reload and unload reported `ALC collected: False` for every plugin.** Two causes: the report was measured while the unload code still held the plugin, and `System.Text.Json` kept the plugin's config types (via `LoadConfig`) in static caches, which held the whole `AssemblyLoadContext`. Plugins that use `LoadConfig` really did leak on every reload.

## Limits that remain

- Managed prefix/postfix are slow compared with detours (see `API2_PERFORMANCE.md`): they box arguments and call `DynamicInvoke`. Use `AddOnHook` or an IL hook on per-tick, per-entity methods.
- By-ref/out parameters and instance methods of structs need `AddOnHook`.
- A detour or IL patch is not sandboxed: a throwing detour propagates to the game.
- `/bapi` sees only hooks registered through `IHookManager`. Direct MonoMod use is invisible and not cleaned up on unload.
- IL patches depend on the method body: a game update can change the body or remove the method. `AddILHook` fails loudly if the manipulator throws, but a manipulator that silently matches nothing is the plugin author's problem.
- `System.Text.Json` cache reset uses an internal runtime hook. If a future .NET removes it, unloading still works but collection can be delayed (a warning is logged).
