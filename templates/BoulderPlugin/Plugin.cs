using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;

namespace BoulderPlugin;

// Everything registered through the context is removed automatically on unload and hot reload.
public sealed class Plugin : BoulderPluginBase
{
    public override PluginMetadata Metadata { get; } =
        new("yourname.boulderplugin", "BoulderPlugin", new Version(1, 0, 0), "You");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        context.Subscribe<PlayerConnectedEvent>(e => e.Player.SendSuccess("Hello from BoulderPlugin!"));
        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    [Command("hello", Description = "Says hello.", Usage = "/hello")]
    public void Hello(CommandContext ctx) => ctx.ReplyInfo($"Hello, {ctx.Sender.Name}!");
}
