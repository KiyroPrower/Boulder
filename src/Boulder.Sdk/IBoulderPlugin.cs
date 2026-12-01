using Microsoft.Extensions.DependencyInjection;

namespace Boulder.Sdk;

/// <summary>
/// Primary entry point for a hot-reloadable Boulder plugin.
/// </summary>
public interface IBoulderPlugin
{
    PluginMetadata Metadata { get; }

    /// <summary>
    /// Register plugin-scoped services into the isolated plugin DI container.
    /// </summary>
    void ConfigureServices(IServiceCollection services) { }

    /// <summary>
    /// Called when the plugin is enabled or hot-reloaded.
    /// </summary>
    ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default);

    /// <summary>
    /// Called prior to unloading or hot-reloading. All event subscriptions, commands, and packet
    /// middlewares registered via <see cref="IPluginContext"/> are automatically cleaned up as well.
    /// </summary>
    ValueTask OnDisableAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

public abstract class BoulderPluginBase : IBoulderPlugin
{
    public abstract PluginMetadata Metadata { get; }

    public virtual void ConfigureServices(IServiceCollection services) { }

    public abstract ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default);

    public virtual ValueTask OnDisableAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}
