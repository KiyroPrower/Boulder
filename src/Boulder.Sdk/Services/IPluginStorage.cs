namespace Boulder.Sdk.Services;

/// <summary>
/// Per-plugin isolated async key-value JSON storage backed by Boulder's persistence provider.
/// Strictly namespaced by plugin ID so plugins cannot corrupt each other's data.
/// </summary>
public interface IPluginStorage
{
    string PluginId { get; }
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);
    Task SetAsync<T>(string key, T value, CancellationToken ct = default);
    Task<bool> DeleteAsync(string key, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListKeysAsync(CancellationToken ct = default);
}
