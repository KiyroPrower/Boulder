namespace Boulder.Sdk.Services;

/// <summary>
/// Cross-plugin service registry enabling plugins to expose typed APIs for other plugins to consume,
/// with automatic cleanup on hot-unload or reload.
/// </summary>
public interface IServiceRegistry
{
    void Register<TService>(string ownerId, TService service) where TService : class;
    bool TryResolve<TService>(out TService? service) where TService : class;
    TService Resolve<TService>() where TService : class;
    int UnregisterOwner(string ownerId);
    IReadOnlyList<(string ServiceType, string OwnerId)> ListRegistrations();
}
