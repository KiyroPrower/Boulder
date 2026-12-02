# Boulder API 2.0 — 5-Minute Plugin Quickstart

Build, load, and hot-reload a real Boulder Terraria server plugin without needing to learn Boulder internals.

## 1. Prerequisites

- **.NET 10 SDK** (`dotnet --version` >= `10.0`)
- A local checkout of Boulder (NuGet packages are deferred while API 2.0 is alpha — see [API2_PACKAGING_EVALUATION.md](API2_PACKAGING_EVALUATION.md)).

## 2. Create Your Plugin From the Template

Copy `templates/BoulderPlugin/` into `plugins/MyFirstPlugin/` and rename the `.csproj` to `MyFirstPlugin.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <!-- Host supplies Boulder.Sdk and Boulder.Protocol at runtime; never copy them beside your plugin DLL. -->
    <ProjectReference Include="..\..\src\Boulder.Sdk\Boulder.Sdk.csproj" Private="false" ExcludeAssets="runtime" />
    <ProjectReference Include="..\..\src\Boulder.Protocol\Boulder.Protocol.csproj" Private="false" ExcludeAssets="runtime" />
    <None Update="plugin.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
```

> **Optional advanced layers:** Only add `Boulder.Engine.Api` (direct `Terraria.*` objects) or `Boulder.Hooking` (MonoMod detours/IL) if high-level events and gameplay rules cannot express what you need. Reference them with `Private="false" ExcludeAssets="runtime"`.

## 3. Declare `plugin.json`

```json
{
  "id": "myname.myplugin",
  "name": "My First Plugin",
  "version": "1.0.0",
  "description": "Greets players, scales boss damage, and adds /ping.",
  "author": "Your Name",
  "entryAssembly": "MyFirstPlugin.dll",
  "apiVersion": "2.0",
  "dependencies": []
}
```

## 4. Write the Plugin (`MyFirstPlugin.cs`)

```csharp
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Gameplay;
using Boulder.Sdk.Models;

namespace MyFirstPlugin;

public sealed class MyConfig
{
    public double PveMultiplier { get; set; } = 1.15;
    public string WelcomeBanner { get; set; } = "Welcome to the server!";
}

public sealed class MyFirstPlugin : BoulderPluginBase, ICombatRuleProvider
{
    private MyConfig _config = new();

    public override PluginMetadata Metadata { get; } =
        new("myname.myplugin", "My First Plugin", new Version(1, 0, 0), "Your Name");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        // 1. Auto-created JSON config in plugins/data/myname.myplugin/config.json
        _config = context.LoadConfig<MyConfig>();

        // 2. Subscribe to typed events (auto-unsubscribed on unload/reload)
        context.Subscribe<PlayerConnectedEvent>(evt =>
            evt.Player.SendMessage(_config.WelcomeBanner, RgbaColor.Info));

        // 3. Register gameplay rules (auto-cleaned on unload/reload)
        context.GameplayRules?.RegisterCombatRule(Metadata.Id, this);

        // 4. Register [Command] methods (auto-unregistered on unload/reload)
        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    public void EvaluateDamage(CombatDamageContext context)
    {
        if (context.CombatKind == "pve")
            context.DamageMultiplier *= _config.PveMultiplier;
    }

    [Command("ping", Description = "Checks plugin responsiveness.", Usage = "/ping")]
    public void Ping(CommandContext ctx) => ctx.ReplySuccess("Pong from Boulder API 2.0!");
}
```

## 5. Build, Deploy, and Hot-Reload

```powershell
# Default target: Terraria 1.4.6.1 (use -p:BoulderTerrariaTarget=1.4.5.8 for 1.4.5.8)
dotnet build plugins/MyFirstPlugin/MyFirstPlugin.csproj -c Release
```

Copy **only** `MyFirstPlugin.dll` and `plugin.json` into `<server>/plugins/MyFirstPlugin/`.

While the server is running:
- `/bplugins list` — verify your plugin is enabled
- `/bplugins reload myname.myplugin` — hot-reload a rebuilt DLL without restarting the server
- `/bapi status` — inspect active events, hooks, and packet handlers
- `/bapi performance` — inspect callback latency and slow handlers

## 6. Five Golden Rules

1. **Mutate Terraria only on the game thread:** from background tasks, use `context.Dispatcher!.RunOnMainThread(...)` or `InvokeOnMainThreadAsync(...)`. For background reads, use `context.Snapshots`.
2. **Do not keep static references to plugin types or uncancelled timers:** Boulder unloads plugins in a collectible `AssemblyLoadContext`; use `context.RunEvery`/`RunAfter` and `context.UnloadToken`.
3. **Know vanilla client boundaries:** PvE NPC damage, PvP damage, tile edits, chests, and NPC AI are server-enforced; local crafting, player movement physics, and damage a player takes from NPCs are client-owned (see [API2_EVENT_COMPATIBILITY.md](API2_EVENT_COMPATIBILITY.md)).
4. **Prefer events and gameplay rules before detours:** if you need `IHookManager`, prefer `AddOnHook` over managed `AddPrefix`/`AddPostfix` on per-tick methods.
5. **Study working references:** browse the 6 focused plugins in `plugins/examples/` and the real-world `plugins/Boulder.Challenger.WerewolfDash/` plugin.

## Next Reading

- Full API reference: [API_2_0_GUIDE.md](API_2_0_GUIDE.md)
- Complete 89-event compatibility matrix: [API2_EVENT_COMPATIBILITY.md](API2_EVENT_COMPATIBILITY.md)
- Packet API: [API2_PACKET_API.md](API2_PACKET_API.md)
- Migrating from SDK 1.0: [API2_MIGRATION_SDK1_TO_SDK2.md](API2_MIGRATION_SDK1_TO_SDK2.md)
