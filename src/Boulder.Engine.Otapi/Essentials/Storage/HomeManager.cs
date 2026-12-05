using Boulder.Engine.Otapi.Essentials.Utilities;
using Boulder.Sdk;
using Boulder.Sdk.Services;

namespace Boulder.Engine.Otapi.Essentials.Storage;

public sealed class HomePoint
{
    public string Name { get; set; } = string.Empty;
    public float X { get; set; }
    public float Y { get; set; }
}

internal sealed class HomeManager
{
    private const string KeyPrefix = "homes:";

    private readonly object _sync = new();
    private readonly Dictionary<string, List<HomePoint>> _homesByPlayer = new(StringComparer.OrdinalIgnoreCase);

    internal int TotalHomeCount
    {
        get
        {
            lock (_sync)
            {
                int total = 0;
                foreach (List<HomePoint> list in _homesByPlayer.Values)
                {
                    total += list.Count;
                }

                return total;
            }
        }
    }

    internal async Task LoadAllAsync(IPluginStorage storage, string worldKey, CancellationToken cancellationToken)
    {
        string worldPrefix = BuildWorldPrefix(worldKey);
        var loaded = new Dictionary<string, List<HomePoint>>(StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<string> keys = await storage.ListKeysAsync(cancellationToken).ConfigureAwait(false);
        foreach (string key in keys)
        {
            if (!key.StartsWith(worldPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            List<HomePoint>? homes = await storage.GetAsync<List<HomePoint>>(key, cancellationToken).ConfigureAwait(false);
            if (homes is { Count: > 0 })
            {
                string playerKey = key[worldPrefix.Length..];
                loaded[playerKey] = homes;
            }
        }

        lock (_sync)
        {
            _homesByPlayer.Clear();
            foreach (KeyValuePair<string, List<HomePoint>> pair in loaded)
            {
                _homesByPlayer[pair.Key] = pair.Value;
            }
        }
    }

    internal HomePoint? GetHome(IBoulderPlayer player, string name)
    {
        string playerKey = GetPlayerKey(player);
        lock (_sync)
        {
            if (!_homesByPlayer.TryGetValue(playerKey, out List<HomePoint>? homes))
            {
                return null;
            }

            HomePoint? found = homes.Find(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));
            return found is null ? null : Clone(found);
        }
    }

    internal IReadOnlyList<HomePoint> GetAll(IBoulderPlayer player)
    {
        string playerKey = GetPlayerKey(player);
        lock (_sync)
        {
            if (!_homesByPlayer.TryGetValue(playerKey, out List<HomePoint>? homes) || homes.Count == 0)
            {
                return Array.Empty<HomePoint>();
            }

            return homes.Select(Clone).ToArray();
        }
    }

    internal async Task<bool> SetHomeAsync(
        IPluginStorage storage,
        string worldKey,
        IBoulderPlayer player,
        HomePoint home,
        CancellationToken cancellationToken)
    {
        string playerKey = GetPlayerKey(player);
        bool updated;
        List<HomePoint> snapshot;

        lock (_sync)
        {
            if (!_homesByPlayer.TryGetValue(playerKey, out List<HomePoint>? homes))
            {
                homes = new List<HomePoint>();
                _homesByPlayer[playerKey] = homes;
            }

            int existingIndex = homes.FindIndex(h => string.Equals(h.Name, home.Name, StringComparison.OrdinalIgnoreCase));
            updated = existingIndex >= 0;
            HomePoint entry = Clone(home);
            if (updated)
            {
                homes[existingIndex] = entry;
            }
            else
            {
                homes.Add(entry);
            }

            snapshot = homes.Select(Clone).ToList();
        }

        await storage.SetAsync(BuildStorageKey(worldKey, playerKey), snapshot, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    internal async Task<bool> DeleteHomeAsync(
        IPluginStorage storage,
        string worldKey,
        IBoulderPlayer player,
        string name,
        CancellationToken cancellationToken)
    {
        string playerKey = GetPlayerKey(player);
        List<HomePoint>? snapshot;

        lock (_sync)
        {
            if (!_homesByPlayer.TryGetValue(playerKey, out List<HomePoint>? homes))
            {
                return false;
            }

            int removed = homes.RemoveAll(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
            {
                return false;
            }

            if (homes.Count == 0)
            {
                _homesByPlayer.Remove(playerKey);
                snapshot = null;
            }
            else
            {
                snapshot = homes.Select(Clone).ToList();
            }
        }

        string storageKey = BuildStorageKey(worldKey, playerKey);
        if (snapshot is null)
        {
            await storage.DeleteAsync(storageKey, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await storage.SetAsync(storageKey, snapshot, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    internal void ClearCache()
    {
        lock (_sync)
        {
            _homesByPlayer.Clear();
        }
    }

    private static string BuildWorldPrefix(string worldKey) => $"{KeyPrefix}{worldKey}:";

    private static string BuildStorageKey(string worldKey, string playerKey) => $"{KeyPrefix}{worldKey}:{playerKey}";

    private static string GetPlayerKey(IBoulderPlayer player) =>
        player.AccountId.HasValue
            ? $"acc_{player.AccountId.Value}"
            : EssentialsTextHelper.NormalizeKey(player.AccountName ?? player.Name);

    private static HomePoint Clone(HomePoint point) => new()
    {
        Name = point.Name,
        X = point.X,
        Y = point.Y
    };
}
