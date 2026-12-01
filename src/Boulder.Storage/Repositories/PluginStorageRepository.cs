using System.Text.Json;
using Boulder.Sdk.Services;
using Microsoft.Data.Sqlite;

namespace Boulder.Storage.Repositories;

/// <summary>
/// Per-plugin isolated async key-value JSON storage in SQLite WAL.
/// </summary>
public sealed class PluginStorageRepository
{
    private readonly BoulderDatabase _db;

    public PluginStorageRepository(BoulderDatabase db) => _db = db;

    public IPluginStorage CreateScoped(string pluginId) => new ScopedPluginStorage(_db, pluginId);

    private sealed class ScopedPluginStorage : IPluginStorage
    {
        private readonly BoulderDatabase _db;

        public ScopedPluginStorage(BoulderDatabase db, string pluginId)
        {
            _db = db;
            PluginId = pluginId;
        }

        public string PluginId { get; }

        public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
        {
            await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT value_json FROM plugin_kv WHERE plugin_id = $pid AND key = $k LIMIT 1;";
            cmd.Parameters.AddWithValue("$pid", PluginId);
            cmd.Parameters.AddWithValue("$k", key);

            object? raw = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return raw is string json ? JsonSerializer.Deserialize<T>(json) : default;
        }

        public async Task SetAsync<T>(string key, T value, CancellationToken ct = default)
        {
            string json = JsonSerializer.Serialize(value);
            await _db.ExecuteWriteAsync(async (conn, tx, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO plugin_kv (plugin_id, key, value_json, updated_at_utc)
                    VALUES ($pid, $k, $v, $now)
                    ON CONFLICT(plugin_id, key) DO UPDATE SET
                        value_json = excluded.value_json,
                        updated_at_utc = excluded.updated_at_utc;
                    """;
                cmd.Parameters.AddWithValue("$pid", PluginId);
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$v", json);
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
        }

        public async Task<bool> DeleteAsync(string key, CancellationToken ct = default)
        {
            int rows = await _db.ExecuteWriteAsync(async (conn, tx, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM plugin_kv WHERE plugin_id = $pid AND key = $k;";
                cmd.Parameters.AddWithValue("$pid", PluginId);
                cmd.Parameters.AddWithValue("$k", key);
                return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
            return rows > 0;
        }

        public async Task<IReadOnlyList<string>> ListKeysAsync(CancellationToken ct = default)
        {
            var keys = new List<string>();
            await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT key FROM plugin_kv WHERE plugin_id = $pid ORDER BY key;";
            cmd.Parameters.AddWithValue("$pid", PluginId);

            await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                keys.Add(r.GetString(0));
            }

            return keys;
        }
    }
}
