using System.Reflection;
using Boulder.Hooking;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Microsoft.Extensions.DependencyInjection;
using Terraria;

namespace Boulder.Example.AdvancedHook;

public sealed class HookConfig
{
    public bool PeacefulMode { get; set; }
    public string NpcNameSuffix { get; set; } = "";
}

/// <summary>
/// For behavior with no event or gameplay rule. Hooks are disposed automatically when the plugin unloads.
/// </summary>
public sealed class AdvancedHookPlugin : BoulderPluginBase
{
    private HookConfig _config = new();
    private long _spawnPasses;

    public override PluginMetadata Metadata { get; } =
        new("boulder.example.hook", "Example AdvancedHook", new Version(1, 0, 0), "Boulder Team");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _config = context.LoadConfig<HookConfig>();
        IHookManager hooks = context.Services.GetRequiredService<IHookManager>();

        // Fail loudly when a game update removes the method, instead of loading half-working.
        MethodInfo spawn = typeof(NPC).GetMethod("SpawnNPC", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)
            ?? throw new MissingMethodException("Terraria.NPC.SpawnNPC()");
        hooks.AddPrefix(Metadata.Id, spawn, invocation =>
        {
            Interlocked.Increment(ref _spawnPasses);
            if (_config.PeacefulMode)
            {
                invocation.Cancel(); // Skips natural NPC spawning for this tick.
            }
        }, new HookOptions { Description = "Peaceful mode" });

        MethodInfo npcName = typeof(Lang).GetMethod("GetNPCNameValue", BindingFlags.Public | BindingFlags.Static, new[] { typeof(int) })
            ?? throw new MissingMethodException("Terraria.Lang.GetNPCNameValue(int)");
        hooks.AddPostfix(Metadata.Id, npcName, invocation =>
        {
            if (_config.NpcNameSuffix.Length > 0 && invocation.ReturnValue is string name)
            {
                invocation.ReturnValue = name + _config.NpcNameSuffix;
            }
        }, new HookOptions { Description = "NPC name suffix" });

        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    [Command("peaceful", Permission = "boulder.example.hook", Description = "Toggles natural NPC spawning.", Usage = "/peaceful")]
    public void Peaceful(CommandContext ctx)
    {
        _config.PeacefulMode = !_config.PeacefulMode;
        ctx.ReplySuccess($"Peaceful mode {(_config.PeacefulMode ? "on" : "off")} ({Interlocked.Read(ref _spawnPasses)} spawn pass(es) seen).");
    }
}
