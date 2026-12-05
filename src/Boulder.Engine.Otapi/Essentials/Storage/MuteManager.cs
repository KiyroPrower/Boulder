using Boulder.Sdk;
using Boulder.Sdk.Services;

namespace Boulder.Engine.Otapi.Essentials.Storage;

public sealed class MuteRecord
{
    public string Name { get; set; } = string.Empty;
    public string Uuid { get; set; } = string.Empty;
    public long? AccountId { get; set; }
    public string Ip { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpirationUtc { get; set; }
}

internal sealed class MuteManager
{
    private const string StorageKey = "mutes";

    private readonly object _sync = new();
    private readonly List<MuteRecord> _mutes = new();

    internal int ActiveCount
    {
        get
        {
            DateTime now = DateTime.UtcNow;
            lock (_sync)
            {
                return _mutes.Count(m => m.ExpirationUtc > now);
            }
        }
    }

    internal async Task LoadAllAsync(IPluginStorage storage, CancellationToken cancellationToken)
    {
        List<MuteRecord>? loaded = await storage.GetAsync<List<MuteRecord>>(StorageKey, cancellationToken).ConfigureAwait(false);
        DateTime now = DateTime.UtcNow;
        bool pruned = false;
        List<MuteRecord> active = new();

        if (loaded is not null)
        {
            foreach (MuteRecord record in loaded)
            {
                DateTime exp = EnsureUtc(record.ExpirationUtc);
                if (exp > now)
                {
                    record.CreatedUtc = EnsureUtc(record.CreatedUtc);
                    record.ExpirationUtc = exp;
                    active.Add(record);
                }
                else
                {
                    pruned = true;
                }
            }
        }

        lock (_sync)
        {
            _mutes.Clear();
            _mutes.AddRange(active);
        }

        if (pruned)
        {
            await storage.SetAsync(StorageKey, active.Select(Clone).ToList(), cancellationToken).ConfigureAwait(false);
        }
    }

    internal Task AddMuteAsync(
        IPluginStorage storage,
        IBoulderPlayer player,
        DateTime expirationUtc,
        CancellationToken cancellationToken) =>
        UpsertMuteAsync(storage, CreateRecord(player.Name, player.ClientUuid, player.AccountId, player.IpAddress, expirationUtc), cancellationToken);

    internal Task AddOfflineMuteAsync(
        IPluginStorage storage,
        string playerName,
        DateTime expirationUtc,
        CancellationToken cancellationToken) =>
        UpsertMuteAsync(storage, CreateRecord(playerName.Trim(), null, null, null, expirationUtc), cancellationToken);

    internal Task<bool> DeleteMuteAsync(
        IPluginStorage storage,
        IBoulderPlayer player,
        bool matchIp,
        CancellationToken cancellationToken) =>
        DeleteMatchingAsync(storage, record => MatchesPlayer(record, player, matchIp), cancellationToken);

    internal Task<bool> DeleteMuteByNameAsync(
        IPluginStorage storage,
        string playerName,
        CancellationToken cancellationToken)
    {
        string target = playerName.Trim();
        return DeleteMatchingAsync(
            storage,
            record => string.Equals(record.Name, target, StringComparison.OrdinalIgnoreCase),
            cancellationToken);
    }

    internal bool TryGetActiveMute(IBoulderPlayer player, bool checkIp, out MuteRecord? activeMute)
    {
        DateTime now = DateTime.UtcNow;
        lock (_sync)
        {
            MuteRecord? best = null;
            foreach (MuteRecord record in _mutes)
            {
                if (record.ExpirationUtc <= now || !MatchesPlayer(record, player, checkIp))
                {
                    continue;
                }

                if (best is null || record.ExpirationUtc > best.ExpirationUtc)
                {
                    best = record;
                }
            }

            activeMute = best is null ? null : Clone(best);
            return activeMute is not null;
        }
    }

    internal IReadOnlyList<MuteRecord> GetActiveMutes()
    {
        DateTime now = DateTime.UtcNow;
        var results = new List<MuteRecord>();
        lock (_sync)
        {
            foreach (MuteRecord mute in _mutes)
            {
                if (mute.ExpirationUtc > now)
                {
                    results.Add(Clone(mute));
                }
            }
        }

        results.Sort((a, b) => a.ExpirationUtc.CompareTo(b.ExpirationUtc));
        return results;
    }

    internal void ClearCache()
    {
        lock (_sync)
        {
            _mutes.Clear();
        }
    }

    private static MuteRecord CreateRecord(
        string name,
        string? uuid,
        long? accountId,
        string? ip,
        DateTime expirationUtc) => new()
    {
        Name = name,
        Uuid = uuid ?? string.Empty,
        AccountId = accountId,
        Ip = ip ?? string.Empty,
        CreatedUtc = DateTime.UtcNow,
        ExpirationUtc = EnsureUtc(expirationUtc)
    };

    private async Task<bool> DeleteMatchingAsync(
        IPluginStorage storage,
        Predicate<MuteRecord> matcher,
        CancellationToken cancellationToken)
    {
        List<MuteRecord>? snapshot;
        lock (_sync)
        {
            PruneExpiredLocked(DateTime.UtcNow);
            int removed = _mutes.RemoveAll(matcher);
            if (removed == 0)
            {
                return false;
            }

            snapshot = _mutes.Select(Clone).ToList();
        }

        await PersistSnapshotAsync(storage, snapshot, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task UpsertMuteAsync(IPluginStorage storage, MuteRecord entry, CancellationToken cancellationToken)
    {
        List<MuteRecord> snapshot;
        lock (_sync)
        {
            PruneExpiredLocked(DateTime.UtcNow);
            _mutes.RemoveAll(existing =>
                (!string.IsNullOrEmpty(entry.Uuid) && string.Equals(existing.Uuid, entry.Uuid, StringComparison.OrdinalIgnoreCase)) ||
                string.Equals(existing.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
            _mutes.Add(entry);
            snapshot = _mutes.Select(Clone).ToList();
        }

        await PersistSnapshotAsync(storage, snapshot, cancellationToken).ConfigureAwait(false);
    }

    private static Task PersistSnapshotAsync(
        IPluginStorage storage,
        List<MuteRecord> snapshot,
        CancellationToken cancellationToken) =>
        snapshot.Count == 0
            ? storage.DeleteAsync(StorageKey, cancellationToken)
            : storage.SetAsync(StorageKey, snapshot, cancellationToken);

    private void PruneExpiredLocked(DateTime nowUtc) =>
        _mutes.RemoveAll(m => m.ExpirationUtc <= nowUtc);

    private static bool MatchesPlayer(MuteRecord record, IBoulderPlayer player, bool checkIp)
    {
        if (!string.IsNullOrEmpty(record.Uuid) &&
            !string.IsNullOrEmpty(player.ClientUuid) &&
            string.Equals(record.Uuid, player.ClientUuid, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (checkIp &&
            !string.IsNullOrEmpty(record.Ip) &&
            !string.IsNullOrEmpty(player.IpAddress) &&
            string.Equals(record.Ip, player.IpAddress, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(record.Name, player.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static MuteRecord Clone(MuteRecord source) => new()
    {
        Name = source.Name,
        Uuid = source.Uuid,
        AccountId = source.AccountId,
        Ip = source.Ip,
        CreatedUtc = source.CreatedUtc,
        ExpirationUtc = source.ExpirationUtc
    };
}
