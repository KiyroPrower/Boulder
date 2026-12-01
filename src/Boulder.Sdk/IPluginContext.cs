using Boulder.Protocol;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Services;
using Microsoft.Extensions.Logging;

namespace Boulder.Sdk;

/// <summary>
/// Scoped runtime context supplied to each plugin. Automatically tracks ownership so hot-unloading
/// cleanly removes commands, event subscriptions, and packet middlewares without memory leaks.
/// </summary>
public interface IPluginContext
{
    PluginMetadata Metadata { get; }
    IServiceProvider Services { get; }
    IBoulderServer Server { get; }
    IEventBus Events { get; }
    ICommandRegistry Commands { get; }
    PacketPipeline Packets { get; }
    IPermissionService Permissions { get; }
    IRegionService Regions { get; }
    ILogger Logger { get; }
    string DataDirectory { get; }

    /// <summary>
    /// Scans an object instance for methods marked with <see cref="CommandAttribute"/> and registers them under this plugin.
    /// </summary>
    void RegisterCommands(object commandModule);

    /// <summary>
    /// Subscribes to a typed event under this plugin's ownership (auto-unsubscribed on unload).
    /// </summary>
    void Subscribe<TEvent>(Action<TEvent> handler, EventPriority priority = EventPriority.Normal)
        where TEvent : BoulderEvent;

    /// <summary>
    /// Registers a packet middleware owned by this plugin (auto-unregistered on unload).
    /// </summary>
    void UsePacketMiddleware(IPacketMiddleware middleware);
}
