using Boulder.Protocol;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Extensibility;
using Boulder.Sdk.Gameplay;
using Boulder.Sdk.Networking;
using Boulder.Sdk.Services;
using Boulder.Sdk.Threading;
using Boulder.Sdk.Versioning;
using Microsoft.Extensions.Logging;

namespace Boulder.Sdk;

/// <summary>
/// Scoped runtime context supplied to each plugin. Automatically tracks ownership so hot-unloading
/// cleanly removes commands, event subscriptions, packet middlewares, hooks, rules, and timers without memory leaks.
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
    IServiceRegistry SharedServices { get; }
    IPluginStorage Storage { get; }
    ILogger Logger { get; }
    string DataDirectory { get; }

    /// <summary>Exposes a typed API service from this plugin for other plugins to consume (auto-removed on unload).</summary>
    void ExposeService<TService>(TService service) where TService : class;

    /// <summary>Resolves a service exposed by another plugin, or null if not registered.</summary>
    TService? GetPluginService<TService>() where TService : class;

    /// <summary>Scans an object instance for methods marked with <see cref="CommandAttribute"/> and registers them under this plugin.</summary>
    void RegisterCommands(object commandModule);

    /// <summary>Subscribes to a typed event under this plugin's ownership (auto-unsubscribed on unload).</summary>
    void Subscribe<TEvent>(Action<TEvent> handler, EventPriority priority = EventPriority.Normal)
        where TEvent : BoulderEvent;

    /// <summary>Registers a packet middleware owned by this plugin (auto-unregistered on unload).</summary>
    void UsePacketMiddleware(IPacketMiddleware middleware);

    /// <summary>Loads or creates a typed JSON config in plugins/data/&lt;pluginId&gt;/&lt;fileName&gt;.</summary>
    T LoadConfig<T>(string fileName = "config.json") where T : class, new();

    /// <summary>Saves a typed JSON config to plugins/data/&lt;pluginId&gt;/&lt;fileName&gt;.</summary>
    void SaveConfig<T>(T config, string fileName = "config.json") where T : class;

    /// <summary>Schedules a repeating main-thread task owned by this plugin (auto-cancelled on unload/reload).</summary>
    IDisposable RunEvery(TimeSpan interval, Action action);

    /// <summary>Schedules a one-shot delayed main-thread task owned by this plugin (auto-cancelled on unload/reload).</summary>
    IDisposable RunAfter(TimeSpan delay, Action action);

    // --- API 2.0 additive convenience accessors ---
    IGameThreadDispatcher? Dispatcher => Server.Dispatcher;
    IStateSnapshotProvider? Snapshots => Server.Snapshots;
    IEngineCapabilityRegistry? Capabilities => Server.Capabilities;
    IGameplayRulesEngine? GameplayRules => Server.GameplayRules;
    IExtensibilityRegistry? Extensibility => Server.Extensibility;
    IPacketService? PacketService => Server.PacketService;
    CancellationToken UnloadToken => Dispatcher?.GetOwnerCancellationToken(Metadata.Id) ?? CancellationToken.None;
}
