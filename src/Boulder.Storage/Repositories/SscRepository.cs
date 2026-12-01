using System.Text.Json;
using Boulder.Sdk.Models;
using Microsoft.Data.Sqlite;

namespace Boulder.Storage.Repositories;

public sealed class SscRepository
{
    private readonly BoulderDatabase _db;
    private readonly int _maxHistoryPerAccount;

    public SscRepository(BoulderDatabase db, int maxHistoryPerAccount = 15)
    {
        _db = db;
        _maxHistoryPerAccount = Math.Clamp(maxHistoryPerAccount, 1, 100);
    }

    public async Task<SscCharacterSnapshot?> LoadLatestAsync(long accountId, string worldName, CancellationToken ct = default)
    {
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT payload_json
            FROM ssc_characters
            WHERE account_id = $aid AND world_name = $world
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$aid", accountId);
        cmd.Parameters.AddWithValue("$world", worldName);

        object? raw = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return raw is string json ? JsonSerializer.Deserialize<SscCharacterSnapshot>(json) : null;
    }

    /// <summary>
    /// Atomically persists the latest SSC snapshot, increments its version, archives the snapshot
    /// into ssc_history, and prunes old snapshots beyond the retention window.
    /// </summary>
    public async Task<SscCharacterSnapshot> SaveTransactionalAsync(SscCharacterSnapshot snapshot, CancellationToken ct = default)
    {
        return await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            int nextVersion = 1;
            await using (var verCmd = conn.CreateCommand())
            {
                verCmd.Transaction = tx;
                verCmd.CommandText = "SELECT version FROM ssc_characters WHERE account_id = $aid AND world_name = $world;";
                verCmd.Parameters.AddWithValue("$aid", snapshot.AccountId);
                verCmd.Parameters.AddWithValue("$world", snapshot.WorldName);
                object? existing = await verCmd.ExecuteScalarAsync(token).ConfigureAwait(false);
                if (existing is not null && existing != DBNull.Value)
                {
                    nextVersion = Convert.ToInt32(existing) + 1;
                }
            }

            SscCharacterSnapshot versioned = snapshot with
            {
                Version = nextVersion,
                SavedAtUtc = DateTimeOffset.UtcNow
            };
            string payloadJson = JsonSerializer.Serialize(versioned);
            string savedIso = versioned.SavedAtUtc.ToString("O");

            await using (var upsert = conn.CreateCommand())
            {
                upsert.Transaction = tx;
                upsert.CommandText = """
                    INSERT INTO ssc_characters (account_id, world_name, version, payload_json, saved_at_utc)
                    VALUES ($aid, $world, $ver, $json, $saved)
                    ON CONFLICT(account_id, world_name) DO UPDATE SET
                        version = excluded.version,
                        payload_json = excluded.payload_json,
                        saved_at_utc = excluded.saved_at_utc;
                    """;
                upsert.Parameters.AddWithValue("$aid", versioned.AccountId);
                upsert.Parameters.AddWithValue("$world", versioned.WorldName);
                upsert.Parameters.AddWithValue("$ver", versioned.Version);
                upsert.Parameters.AddWithValue("$json", payloadJson);
                upsert.Parameters.AddWithValue("$saved", savedIso);
                await upsert.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }

            await using (var archive = conn.CreateCommand())
            {
                archive.Transaction = tx;
                archive.CommandText = """
                    INSERT INTO ssc_history (account_id, world_name, version, payload_json, saved_at_utc)
                    VALUES ($aid, $world, $ver, $json, $saved);
                    """;
                archive.Parameters.AddWithValue("$aid", versioned.AccountId);
                archive.Parameters.AddWithValue("$world", versioned.WorldName);
                archive.Parameters.AddWithValue("$ver", versioned.Version);
                archive.Parameters.AddWithValue("$json", payloadJson);
                archive.Parameters.AddWithValue("$saved", savedIso);
                await archive.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }

            await using (var prune = conn.CreateCommand())
            {
                prune.Transaction = tx;
                prune.CommandText = """
                    DELETE FROM ssc_history
                    WHERE account_id = $aid AND world_name = $world
                      AND id NOT IN (
                          SELECT id FROM ssc_history
                          WHERE account_id = $aid AND world_name = $world
                          ORDER BY version DESC
                          LIMIT $keep
                      );
                    """;
                prune.Parameters.AddWithValue("$aid", versioned.AccountId);
                prune.Parameters.AddWithValue("$world", versioned.WorldName);
                prune.Parameters.AddWithValue("$keep", _maxHistoryPerAccount);
                await prune.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }

            return versioned;
        }, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<int>> ListHistoryVersionsAsync(long accountId, string worldName, CancellationToken ct = default)
    {
        var versions = new List<int>();
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT version
            FROM ssc_history
            WHERE account_id = $aid AND world_name = $world
            ORDER BY version DESC;
            """;
        cmd.Parameters.AddWithValue("$aid", accountId);
        cmd.Parameters.AddWithValue("$world", worldName);

        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            versions.Add(r.GetInt32(0));
        }

        return versions;
    }

    /// <summary>
    /// Atomically rolls back an account's active character to a specific archived snapshot version.
    /// </summary>
    public async Task<SscCharacterSnapshot?> RollbackToVersionAsync(long accountId, string worldName, int targetVersion, CancellationToken ct = default)
    {
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT payload_json
            FROM ssc_history
            WHERE account_id = $aid AND world_name = $world AND version = $ver
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$aid", accountId);
        cmd.Parameters.AddWithValue("$world", worldName);
        cmd.Parameters.AddWithValue("$ver", targetVersion);

        object? raw = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        if (raw is not string json)
        {
            return null;
        }

        SscCharacterSnapshot? historical = JsonSerializer.Deserialize<SscCharacterSnapshot>(json);
        if (historical is null)
        {
            return null;
        }

        return await SaveTransactionalAsync(historical, ct).ConfigureAwait(false);
    }
}
