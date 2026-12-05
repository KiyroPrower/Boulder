using System.Collections.Concurrent;
using Boulder.Engine.Otapi.Essentials.Utilities;
using Boulder.Sdk;
using Boulder.Sdk.Services;

namespace Boulder.Engine.Otapi.Essentials.Storage;

/// <summary>
/// Shared service exposed by EssentialsPlus so other plugins can query a player's <c>/tpallow</c> preference.
/// </summary>
public interface IEssentialsTpAllowService
{
    bool IsTpAllowed(string playerName);
    bool IsTpAllowed(IBoulderPlayer player);
}

public sealed class TpAllowRecord
{
    public string Name { get; set; } = string.Empty;
    public bool IsAllowed { get; set; } = true;
}

internal sealed class TpAllowManager : IEssentialsTpAllowService
{
    private const string KeyPrefix = "tpallow:";

    private readonly ConcurrentDictionary<string, TpAllowRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    internal int Count => _records.Count;

    internal async Task LoadAllAsync(IPluginStorage storage, CancellationToken cancellationToken)
    {
        _records.Clear();
        IReadOnlyList<string> keys = await storage.ListKeysAsync(cancellationToken).ConfigureAwait(false);
        foreach (string key in keys)
        {
            if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            TpAllowRecord? record = await storage.GetAsync<TpAllowRecord>(key, cancellationToken).ConfigureAwait(false);
            if (record is not null)
            {
                string playerKey = key[KeyPrefix.Length..];
                _records[playerKey] = record;
            }
        }
    }

    public bool IsTpAllowed(string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName))
        {
            return true;
        }

        string key = EssentialsTextHelper.NormalizeKey(playerName);
        return !_records.TryGetValue(key, out TpAllowRecord? record) || record.IsAllowed;
    }

    public bool IsTpAllowed(IBoulderPlayer player) => IsTpAllowed(player.Name);

    internal async Task<bool> ToggleAsync(IPluginStorage storage, IBoulderPlayer player, CancellationToken cancellationToken)
    {
        bool nextState = !IsTpAllowed(player);
        await SetAsync(storage, player, nextState, cancellationToken).ConfigureAwait(false);
        return nextState;
    }

    internal async Task SetAsync(
        IPluginStorage storage,
        IBoulderPlayer player,
        bool isAllowed,
        CancellationToken cancellationToken)
    {
        string key = EssentialsTextHelper.NormalizeKey(player.Name);
        var record = new TpAllowRecord { Name = player.Name, IsAllowed = isAllowed };
        _records[key] = record;
        await storage.SetAsync(KeyPrefix + key, record, cancellationToken).ConfigureAwait(false);
    }

    internal void ClearCache() => _records.Clear();
}
