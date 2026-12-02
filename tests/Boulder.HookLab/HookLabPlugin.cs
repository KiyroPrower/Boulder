using System.Reflection;
using Boulder.Hooking;
using Boulder.Sdk;
using Microsoft.Extensions.DependencyInjection;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;

namespace Boulder.HookLab;

/// <summary>
/// Patches real Terraria methods with every hook kind, using delegates that capture this plugin, so unloading
/// it proves both that behaviour is restored and that nothing keeps its AssemblyLoadContext alive.
/// </summary>
public sealed class HookLabPlugin : BoulderPluginBase
{
    public const int DetourBonus = 1000;
    public const int IlBonus = 500000;

    private string _suffix = "|lab";
    private int _detourBonus = DetourBonus;
    private int _ilCalls;

    private delegate int OrigCountNpcs(int type);

    public override PluginMetadata Metadata { get; } =
        new("boulder.hooklab", "Boulder Hook Lab", new Version(1, 0, 0), "Boulder Team");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        // "mode.txt" isolates one hook kind at a time when a leak has to be located. Default: everything.
        string modeFile = Path.Combine(context.DataDirectory, "mode.txt");
        string mode = File.Exists(modeFile) ? File.ReadAllText(modeFile).Trim() : "all";
        bool wants(string kind) => mode == "all" || mode == kind;
        IHookManager hooks = context.Services.GetRequiredService<IHookManager>();
        MethodInfo name = typeof(Lang).GetMethod("GetNPCNameValue", new[] { typeof(int) })
            ?? throw new MissingMethodException("Terraria.Lang.GetNPCNameValue(int)");
        MethodInfo count = typeof(NPC).GetMethod("CountNPCS", new[] { typeof(int) })
            ?? throw new MissingMethodException("Terraria.NPC.CountNPCS(int)");

        if (wants("postfix"))
            hooks.AddPostfix(Metadata.Id, name, c => c.ReturnValue = (string)c.ReturnValue! + _suffix);

        // IL patch: add a constant to every return value of the original body.
        if (wants("il"))
            hooks.AddILHook(Metadata.Id, count, il =>
        {
            var cursor = new ILCursor(il);
            while (cursor.TryGotoNext(MoveType.Before, i => i.OpCode == OpCodes.Ret))
            {
                cursor.EmitDelegate<Func<int, int>>(value =>
                {
                    _ilCalls++;
                    return value + IlBonus;
                });
                cursor.Index++;
            }
        });

        // Detour: wraps the IL-patched body.
        if (wants("detour"))
            hooks.AddOnHook(Metadata.Id, count, new Func<OrigCountNpcs, int, int>((orig, type) => orig(type) + _detourBonus));
        return ValueTask.CompletedTask;
    }
}
