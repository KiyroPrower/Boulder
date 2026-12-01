using System.Text.Json;
using Boulder.Storage.Models;
using Microsoft.Data.Sqlite;

namespace Boulder.Storage.Repositories;

public sealed class GroupRepository
{
    private readonly BoulderDatabase _db;

    public GroupRepository(BoulderDatabase db) => _db = db;

    public async Task<IReadOnlyList<GroupRecord>> GetAllAsync(CancellationToken ct = default)
    {
        var results = new List<GroupRecord>();
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name, parent_name, prefix, chat_color, permissions_json FROM groups ORDER BY name;";

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            string? parent = reader.IsDBNull(1) ? null : reader.GetString(1);
            string[] perms = JsonSerializer.Deserialize<string[]>(reader.GetString(4)) ?? Array.Empty<string>();
            results.Add(new GroupRecord(
                reader.GetString(0),
                parent,
                reader.GetString(2),
                reader.GetString(3),
                perms));
        }

        return results;
    }

    public async Task UpsertAsync(GroupRecord group, CancellationToken ct = default)
    {
        string permsJson = JsonSerializer.Serialize(group.Permissions);
        await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO groups (name, parent_name, prefix, chat_color, permissions_json)
                VALUES ($name, $parent, $prefix, $color, $perms)
                ON CONFLICT(name) DO UPDATE SET
                    parent_name = excluded.parent_name,
                    prefix = excluded.prefix,
                    chat_color = excluded.chat_color,
                    permissions_json = excluded.permissions_json;
                """;
            cmd.Parameters.AddWithValue("$name", group.Name);
            cmd.Parameters.AddWithValue("$parent", (object?)group.ParentName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$prefix", group.Prefix);
            cmd.Parameters.AddWithValue("$color", group.ChatColor);
            cmd.Parameters.AddWithValue("$perms", permsJson);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(string name, CancellationToken ct = default)
    {
        int rows = await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM groups WHERE name = $name;";
            cmd.Parameters.AddWithValue("$name", name);
            return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        return rows > 0;
    }
}
