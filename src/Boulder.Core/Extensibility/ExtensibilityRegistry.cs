using Boulder.Sdk.Diagnostics;
using Boulder.Sdk.Extensibility;

namespace Boulder.Core.Extensibility;

/// <summary>
/// Owner-scoped provider registry. <see cref="GetProviders{TContract}"/> returns providers by descending
/// priority (highest first); <see cref="GetPrimaryProvider{TContract}"/> is the highest-priority one.
/// Replacement is only possible via an explicit <c>replaceExisting: true</c> and is always recorded.
/// </summary>
public sealed class ExtensibilityRegistry : IExtensibilityRegistry, IOwnerResourceCleaner
{
    private sealed record Entry(string Contract, string OwnerId, object Provider, int Priority, long Seq, bool Replaced, DateTimeOffset At);

    private readonly object _sync = new();
    private readonly Dictionary<Type, List<Entry>> _byContract = new();
    private long _seq;

    public string ResourceName => "extensibility provider(s)";

    public void RegisterProvider<TContract>(string ownerId, TContract provider, int priority = 0, bool replaceExisting = false)
        where TContract : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(provider);
        lock (_sync)
        {
            if (!_byContract.TryGetValue(typeof(TContract), out List<Entry>? list))
            {
                list = new List<Entry>();
                _byContract[typeof(TContract)] = list;
            }

            bool replaced = false;
            if (replaceExisting && list.Count > 0)
            {
                list.Clear();
                replaced = true;
            }

            list.Add(new Entry(typeof(TContract).Name, ownerId, provider, priority, ++_seq, replaced, DateTimeOffset.UtcNow));
        }
    }

    public IReadOnlyList<TContract> GetProviders<TContract>() where TContract : class
    {
        lock (_sync)
        {
            if (!_byContract.TryGetValue(typeof(TContract), out List<Entry>? list))
            {
                return Array.Empty<TContract>();
            }

            return list.OrderByDescending(e => e.Priority).ThenBy(e => e.Seq)
                .Select(e => (TContract)e.Provider).ToArray();
        }
    }

    public TContract? GetPrimaryProvider<TContract>() where TContract : class =>
        GetProviders<TContract>().FirstOrDefault();

    public IReadOnlyList<ProviderRegistrationInfo> GetAllRegistrations()
    {
        lock (_sync)
        {
            return _byContract.Values.SelectMany(l => l)
                .OrderBy(e => e.Contract, StringComparer.Ordinal).ThenByDescending(e => e.Priority)
                .Select(e => new ProviderRegistrationInfo(e.Contract, e.OwnerId, e.Provider.GetType().FullName ?? e.Provider.GetType().Name, e.Priority, e.Replaced, e.At))
                .ToArray();
        }
    }

    public int GetOwnerProviderCount(string ownerId)
    {
        lock (_sync)
        {
            return _byContract.Values.Sum(l => l.Count(e => string.Equals(e.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)));
        }
    }

    public int CleanupOwner(string ownerId)
    {
        lock (_sync)
        {
            int removed = 0;
            foreach (List<Entry> l in _byContract.Values)
            {
                removed += l.RemoveAll(e => string.Equals(e.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase));
            }

            return removed;
        }
    }
}
