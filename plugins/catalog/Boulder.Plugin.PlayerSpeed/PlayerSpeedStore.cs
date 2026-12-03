using System.Collections.Concurrent;
using Boulder.Sdk;
using Boulder.Sdk.Services;
using Microsoft.Extensions.Logging;

namespace Boulder.Plugin.PlayerSpeed;

public sealed class PlayerSpeedRecord
{
    public string Name { get; set; } = string.Empty;
    public int Count { get; set; }
    public bool Enabled { get; set; }
    public DateTime CoolTimeUtc { get; set; } = DateTime.UtcNow;
    public DateTime RangeTimeUtc { get; set; }
}

internal sealed class PlayerSpeedStore
{
    private const string KeyPrefix = "player:";

    private readonly ConcurrentDictionary<string, PlayerSpeedRecord> _records = new(StringComparer.OrdinalIgnoreCase);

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

            PlayerSpeedRecord? record = await storage.GetAsync<PlayerSpeedRecord>(key, cancellationToken).ConfigureAwait(false);
            if (record is not null)
            {
                string playerKey = key[KeyPrefix.Length..];
                _records[playerKey] = record;
            }
        }
    }

    internal PlayerSpeedRecord GetOrCreate(string playerName)
    {
        string key = NormalizeKey(playerName);
        return _records.GetOrAdd(key, _ => new PlayerSpeedRecord
        {
            Name = playerName,
            Enabled = false,
            Count = 0,
            CoolTimeUtc = DateTime.UtcNow
        });
    }

    internal async Task EnsureJoinedAsync(IPluginContext context, string playerName, CancellationToken cancellationToken)
    {
        string key = NormalizeKey(playerName);
        PlayerSpeedRecord record = _records.AddOrUpdate(
            key,
            _ => new PlayerSpeedRecord
            {
                Name = playerName,
                Enabled = false,
                Count = 0,
                CoolTimeUtc = DateTime.UtcNow
            },
            (_, existing) =>
            {
                existing.Name = playerName;
                existing.Count = 0;
                return existing;
            });

        await context.Storage.SetAsync(KeyPrefix + key, Clone(record), cancellationToken).ConfigureAwait(false);
    }

    internal void EnsureJoinedBackground(IPluginContext context, string playerName)
    {
        RunStorageTask(
            context,
            ct => EnsureJoinedAsync(context, playerName, ct),
            $"initialize record for {playerName}");
    }

    internal void SaveBackground(IPluginContext context, PlayerSpeedRecord record)
    {
        string storageKey = KeyPrefix + NormalizeKey(record.Name);
        PlayerSpeedRecord snapshot = Clone(record);
        RunStorageTask(
            context,
            ct => context.Storage.SetAsync(storageKey, snapshot, ct),
            $"persist speed record for {snapshot.Name}");
    }

    private static void RunStorageTask(
        IPluginContext context,
        Func<CancellationToken, Task> operation,
        string actionDescription)
    {
        CancellationToken unloadToken = context.UnloadToken;
        _ = Task.Run(async () =>
        {
            try
            {
                await operation(unloadToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (unloadToken.IsCancellationRequested)
            {
                context.Logger.LogDebug("[PlayerSpeed] Cancelled storage operation ({Action}) during unload.", actionDescription);
            }
            catch (Exception ex)
            {
                context.Logger.LogWarning(ex, "[PlayerSpeed] Failed to {Action}.", actionDescription);
            }
        }, CancellationToken.None);
    }

    internal async Task<bool> DeleteAsync(IPluginStorage storage, string playerName, CancellationToken cancellationToken)
    {
        string key = NormalizeKey(playerName);
        bool removedCache = _records.TryRemove(key, out _);
        bool removedStorage = await storage.DeleteAsync(KeyPrefix + key, cancellationToken).ConfigureAwait(false);
        return removedCache || removedStorage;
    }

    internal async Task ClearAllAsync(IPluginStorage storage, CancellationToken cancellationToken)
    {
        _records.Clear();
        IReadOnlyList<string> keys = await storage.ListKeysAsync(cancellationToken).ConfigureAwait(false);
        foreach (string key in keys)
        {
            if (key.StartsWith(KeyPrefix, StringComparison.Ordinal))
            {
                await storage.DeleteAsync(key, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal void ClearCache() => _records.Clear();

    private static PlayerSpeedRecord Clone(PlayerSpeedRecord source) => new()
    {
        Name = source.Name,
        Count = source.Count,
        Enabled = source.Enabled,
        CoolTimeUtc = source.CoolTimeUtc,
        RangeTimeUtc = source.RangeTimeUtc
    };

    private static string NormalizeKey(string playerName) => playerName.Trim().ToLowerInvariant();
}
