using Boulder.Storage.Models;
using Microsoft.Data.Sqlite;

namespace Boulder.Storage.Repositories;

public sealed class AccountRepository
{
    private readonly BoulderDatabase _db;

    public AccountRepository(BoulderDatabase db) => _db = db;

    public async Task<AccountRecord?> GetByUsernameAsync(string username, CancellationToken ct = default)
    {
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, username, password_hash, group_name, last_ip, last_uuid, created_at_utc, last_login_utc
            FROM accounts
            WHERE username = $username
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$username", username);

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadAccount(reader) : null;
    }

    public async Task<AccountRecord?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, username, password_hash, group_name, last_ip, last_uuid, created_at_utc, last_login_utc
            FROM accounts
            WHERE id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadAccount(reader) : null;
    }

    public async Task<AccountRecord> CreateAsync(
        string username,
        string passwordHash,
        string groupName,
        string ip,
        string uuid,
        CancellationToken ct = default)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        long id = await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO accounts (username, password_hash, group_name, last_ip, last_uuid, created_at_utc, last_login_utc)
                VALUES ($u, $h, $g, $ip, $uuid, $created, $login);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$u", username);
            cmd.Parameters.AddWithValue("$h", passwordHash);
            cmd.Parameters.AddWithValue("$g", groupName);
            cmd.Parameters.AddWithValue("$ip", ip);
            cmd.Parameters.AddWithValue("$uuid", uuid);
            cmd.Parameters.AddWithValue("$created", now.ToString("O"));
            cmd.Parameters.AddWithValue("$login", now.ToString("O"));
            object? scalar = await cmd.ExecuteScalarAsync(token).ConfigureAwait(false);
            return Convert.ToInt64(scalar);
        }, ct).ConfigureAwait(false);

        return new AccountRecord(id, username, passwordHash, groupName, ip, uuid, now, now);
    }

    public async Task<bool> SetGroupAsync(string username, string groupName, CancellationToken ct = default)
    {
        int rows = await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE accounts SET group_name = $g WHERE username = $u;";
            cmd.Parameters.AddWithValue("$g", groupName);
            cmd.Parameters.AddWithValue("$u", username);
            return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        return rows > 0;
    }

    public async Task<bool> SetPasswordHashAsync(string username, string passwordHash, CancellationToken ct = default)
    {
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new SqliteCommand("UPDATE accounts SET password_hash = $h WHERE username = $u;", conn);
        cmd.Parameters.Add("$h", SqliteType.Text).Value = passwordHash;
        cmd.Parameters.Add("$u", SqliteType.Text).Value = username;
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
    }

    public async Task TouchLoginAsync(long id, string ip, string uuid, CancellationToken ct = default)
    {
        await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE accounts SET last_ip = $ip, last_uuid = $uuid, last_login_utc = $now WHERE id = $id;";
            cmd.Parameters.AddWithValue("$ip", ip);
            cmd.Parameters.AddWithValue("$uuid", uuid);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM accounts;";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    private static AccountRecord ReadAccount(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        DateTimeOffset.Parse(r.GetString(6)),
        DateTimeOffset.Parse(r.GetString(7)));
}
