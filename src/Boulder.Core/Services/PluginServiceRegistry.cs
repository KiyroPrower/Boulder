using System.Collections.Concurrent;
using Boulder.Sdk.Services;

namespace Boulder.Core.Services;

/// <summary>
/// Thread-safe cross-plugin service registry with automatic owner-scoped cleanup on plugin unload/reload.
/// </summary>
public sealed class PluginServiceRegistry : IServiceRegistry
{
    private readonly ConcurrentDictionary<Type, (string OwnerId, object Instance)> _services = new();

    public void Register<TService>(string ownerId, TService service) where TService : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(service);
        _services[typeof(TService)] = (ownerId, service);
    }

    public bool TryResolve<TService>(out TService? service) where TService : class
    {
        if (_services.TryGetValue(typeof(TService), out var entry) && entry.Instance is TService typed)
        {
            service = typed;
            return true;
        }

        service = null;
        return false;
    }

    public TService Resolve<TService>() where TService : class
    {
        if (TryResolve<TService>(out TService? svc) && svc is not null)
        {
            return svc;
        }

        throw new InvalidOperationException($"No plugin service registered for type '{typeof(TService).FullName}'.");
    }

    public int UnregisterOwner(string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return 0;
        }

        int removed = 0;
        foreach (var kvp in _services.ToArray())
        {
            if (string.Equals(kvp.Value.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase) &&
                _services.TryRemove(kvp.Key, out _))
            {
                removed++;
            }
        }

        return removed;
    }

    public IReadOnlyList<(string ServiceType, string OwnerId)> ListRegistrations() =>
        _services
            .Select(kvp => (kvp.Key.Name, kvp.Value.OwnerId))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
