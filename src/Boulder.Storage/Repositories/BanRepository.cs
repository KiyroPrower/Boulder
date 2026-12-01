using Boulder.Storage.Models;
using Microsoft.Data.Sqlite;

namespace Boulder.Storage.Repositories;

public sealed class BanRepository
{
    private readonly BoulderDatabase _db;

    public BanRepository(BoulderDatabase db) => _db = db;

    public async Task<BanRecord> AddBanAsync(
        string targetName,
        string targetIp,
        string targetUuid,
        string reason,
        string issuedBy,
        TimeSpan? duration = null,
        CancellationToken ct = default)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset? expires = duration.HasValue ? now.Add(duration.Value) : null;

        long id = await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO bans (target_name, target_ip, target_uuid, reason, issued_by, created_at_utc, expires_at_utc, revoked)
                VALUES ($name, $ip, $uuid, $reason, $by, $created, $expires, 0);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$name", targetName);
            cmd.Parameters.AddWithValue("$ip", targetIp);
            cmd.Parameters.AddWithValue("$uuid", targetUuid);
            cmd.Parameters.AddWithValue("$reason", reason);
            cmd.Parameters.AddWithValue("$by", issuedBy);
            cmd.Parameters.AddWithValue("$created", now.ToString("O"));
            cmd.Parameters.AddWithValue("$expires", expires.HasValue ? expires.Value.ToString("O") : DBNull.Value);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false));
        }, ct).ConfigureAwait(false);

        return new BanRecord(id, targetName, targetIp, targetUuid, reason, issuedBy, now, expires, false);
    }

    public async Task<BanRecord?> FindActiveBanAsync(string? name, string? ip, string? uuid, CancellationToken ct = default)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, target_name, target_ip, target_uuid, reason, issued_by, created_at_utc, expires_at_utc, revoked
            FROM bans
            WHERE revoked = 0
              AND (
                  ($name <> '' AND target_name = $name) OR
                  ($ip <> '' AND target_ip = $ip) OR
                  ($uuid <> '' AND target_uuid = $uuid)
              )
            ORDER BY id DESC;
            """;
        cmd.Parameters.AddWithValue("$name", name ?? string.Empty);
        cmd.Parameters.AddWithValue("$ip", ip ?? string.Empty);
        cmd.Parameters.AddWithValue("$uuid", uuid ?? string.Empty);

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            BanRecord record = ReadBan(reader);
            if (record.IsActiveAt(now))
            {
                return record;
            }
        }

        return null;
    }

    public async Task<IReadOnlyList<BanRecord>> GetActiveBansAsync(CancellationToken ct = default)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var list = new List<BanRecord>();
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, target_name, target_ip, target_uuid, reason, issued_by, created_at_utc, expires_at_utc, revoked
            FROM bans
            WHERE revoked = 0
            ORDER BY id DESC;
            """;

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            BanRecord record = ReadBan(reader);
            if (record.IsActiveAt(now))
            {
                list.Add(record);
            }
        }

        return list;
    }

    public async Task<int> RevokeByTargetAsync(string targetNameOrIp, CancellationToken ct = default)
    {
        return await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE bans
                SET revoked = 1
                WHERE revoked = 0
                  AND (target_name = $t OR target_ip = $t OR target_uuid = $t);
                """;
            cmd.Parameters.AddWithValue("$t", targetNameOrIp);
            return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    private static BanRecord ReadBan(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        DateTimeOffset.Parse(r.GetString(6)),
        r.IsDBNull(7) ? null : DateTimeOffset.Parse(r.GetString(7)),
        r.GetInt32(8) != 0);
}
