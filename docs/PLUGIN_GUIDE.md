# Boulder Plugin Development Guide

> API 2.0 (events, gameplay rules, engine access, hooks, packets): see [API 2.0 Guide](api2/API_2_0_GUIDE.md), the examples in `plugins/examples`, and the starter in `templates/BoulderPlugin`.

Boulder gives Terraria plugin developers Paper-grade freedom: isolated DI, zero-restart hot-reload, typed events, inbound & outbound zero-allocation packet middleware, typed configs, and auto-cleaned schedulers.

## 1. Project Setup

Reference `Boulder.Sdk` and `Boulder.Protocol` with `<Private>false</Private>`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net9.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\src\Boulder.Sdk\Boulder.Sdk.csproj" Private="false" ExcludeAssets="runtime" />
    <ProjectReference Include="..\..\src\Boulder.Protocol\Boulder.Protocol.csproj" Private="false" ExcludeAssets="runtime" />
  </ItemGroup>
</Project>
```

## 2. Minimal Plugin (Config + Command + Event + Scheduler + Packets)

```csharp
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;

public sealed class MyConfig { public string Welcome { get; set; } = "Hello from Boulder!"; }

public sealed class MyPlugin : BoulderPluginBase
{
    public override PluginMetadata Metadata { get; } = new("dev.myplugin", "MyPlugin", new(1, 0, 0), "You");
    private MyConfig _cfg = new();

    public override ValueTask OnEnableAsync(IPluginContext ctx, CancellationToken ct = default)
    {
        _cfg = ctx.LoadConfig<MyConfig>();               // plugins/data/dev.myplugin/config.json
        ctx.RegisterCommands(this);                      // scans [Command] methods
        ctx.Subscribe<PlayerJoinedEvent>(e => e.Player.SendSuccess(_cfg.Welcome));
        ctx.RunEvery(TimeSpan.FromMinutes(5), () => ctx.Server.Broadcast("Tip: /boulder"));
        return ValueTask.CompletedTask;
    }

    [Command("hello", Permission = "myplugin.hello", Description = "Greets caller.")]
    public void Hello(CommandContext ctx) => ctx.ReplySuccess(_cfg.Welcome);
}
```

## 3. Unrestricted Packet Control

Implement `IPacketMiddleware` (`OwnerId = Metadata.Id`) and register via `ctx.UsePacketMiddleware(...)`:
- Inspect/cancel **inbound** (`PacketDirection.Inbound`) and **outbound** (`PacketDirection.Outbound`) packets with zero heap allocation (`SpanPacketReader`).
- Send custom Terraria packets per-player (`player.SendRawPacket(bytes)`, `player.SendNpcBuff(...)`, `player.SendWorldInfoOverride(...)`) or globally (`server.BroadcastRawPacket(bytes)`).

## 4. Zero-Restart Hot-Reload

Drop your compiled `.dll` into `plugins/`. Rebuild directly over it (Windows never locks it) and run:
```text
/bplugins reload dev.myplugin
```
Commands, events, packet middlewares, and `RunEvery`/`RunAfter` timers are automatically cleaned up before the updated assembly loads.
