using Boulder.Sdk.Services;

namespace Boulder.Plugin.PermaBuff;

internal sealed class PermaBuffStore
{
    private const string KeyPrefix = "player:";

    private readonly object _gate = new();
    private readonly Dictionary<string, HashSet<int>> _cache = new(StringComparer.OrdinalIgnoreCase);

    internal int PlayerCount
    {
        get
        {
            lock (_gate)
            {
                return _cache.Count;
            }
        }
    }

    internal async Task LoadAllAsync(IPluginStorage storage, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> keys = await storage.ListKeysAsync(cancellationToken).ConfigureAwait(false);
        var loaded = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);

        foreach (string key in keys)
        {
            if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            List<int>? buffs = await storage.GetAsync<List<int>>(key, cancellationToken).ConfigureAwait(false);
            if (buffs is { Count: > 0 })
            {
                string playerKey = key[KeyPrefix.Length..];
                loaded[playerKey] = new HashSet<int>(buffs);
            }
        }

        lock (_gate)
        {
            _cache.Clear();
            foreach (KeyValuePair<string, HashSet<int>> pair in loaded)
            {
                _cache[pair.Key] = pair.Value;
            }
        }
    }

    internal int[] GetBuffSnapshot(string playerName)
    {
        string key = NormalizeKey(playerName);
        lock (_gate)
        {
            return _cache.TryGetValue(key, out HashSet<int>? set) && set.Count > 0
                ? set.ToArray()
                : Array.Empty<int>();
        }
    }

    internal async Task<bool> ToggleBuffAsync(
        IPluginStorage storage,
        string playerName,
        int buffId,
        CancellationToken cancellationToken)
    {
        string key = NormalizeKey(playerName);
        bool added;
        List<int> updatedList;

        lock (_gate)
        {
            if (!_cache.TryGetValue(key, out HashSet<int>? set))
            {
                set = new HashSet<int>();
                _cache[key] = set;
            }

            if (set.Contains(buffId))
            {
                set.Remove(buffId);
                added = false;
                if (set.Count == 0)
                {
                    _cache.Remove(key);
                }
            }
            else
            {
                set.Add(buffId);
                added = true;
            }

            updatedList = set.Count > 0 ? set.OrderBy(static id => id).ToList() : new List<int>();
        }

        string storageKey = KeyPrefix + key;
        if (updatedList.Count == 0)
        {
            await storage.DeleteAsync(storageKey, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await storage.SetAsync(storageKey, updatedList, cancellationToken).ConfigureAwait(false);
        }

        return added;
    }

    internal async Task<int[]> ClearPlayerAsync(
        IPluginStorage storage,
        string playerName,
        CancellationToken cancellationToken)
    {
        string key = NormalizeKey(playerName);
        int[] removed;

        lock (_gate)
        {
            if (_cache.Remove(key, out HashSet<int>? set) && set.Count > 0)
            {
                removed = set.ToArray();
            }
            else
            {
                removed = Array.Empty<int>();
            }
        }

        await storage.DeleteAsync(KeyPrefix + key, cancellationToken).ConfigureAwait(false);
        return removed;
    }

    internal async Task<Dictionary<string, int[]>> ClearAllAsync(
        IPluginStorage storage,
        CancellationToken cancellationToken)
    {
        Dictionary<string, int[]> previous;
        lock (_gate)
        {
            previous = _cache.ToDictionary(
                static kv => kv.Key,
                static kv => kv.Value.ToArray(),
                StringComparer.OrdinalIgnoreCase);
            _cache.Clear();
        }

        IReadOnlyList<string> keys = await storage.ListKeysAsync(cancellationToken).ConfigureAwait(false);
        foreach (string key in keys)
        {
            if (key.StartsWith(KeyPrefix, StringComparison.Ordinal))
            {
                await storage.DeleteAsync(key, cancellationToken).ConfigureAwait(false);
            }
        }

        return previous;
    }

    internal void ClearCache()
    {
        lock (_gate)
        {
            _cache.Clear();
        }
    }

    internal static string NormalizeKey(string playerName) => playerName.Trim().ToLowerInvariant();
}
