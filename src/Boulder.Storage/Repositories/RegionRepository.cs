using System.Text.Json;
using Boulder.Sdk.Models;
using Microsoft.Data.Sqlite;

namespace Boulder.Storage.Repositories;

public sealed class RegionRepository
{
    private readonly BoulderDatabase _db;

    public RegionRepository(BoulderDatabase db) => _db = db;

    public async Task<IReadOnlyList<RegionModel>> GetAllAsync(string? worldName = null, CancellationToken ct = default)
    {
        var list = new List<RegionModel>();
        await using SqliteConnection conn = await _db.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = string.IsNullOrEmpty(worldName)
            ? "SELECT id, name, world_name, min_x, min_y, max_x, max_y, priority, owner_account, allowed_users_json, allowed_groups_json, flags_json FROM regions;"
            : "SELECT id, name, world_name, min_x, min_y, max_x, max_y, priority, owner_account, allowed_users_json, allowed_groups_json, flags_json FROM regions WHERE world_name = $w;";
        if (!string.IsNullOrEmpty(worldName))
        {
            cmd.Parameters.AddWithValue("$w", worldName);
        }

        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var users = new HashSet<string>(
                JsonSerializer.Deserialize<string[]>(r.GetString(9)) ?? Array.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            var groups = new HashSet<string>(
                JsonSerializer.Deserialize<string[]>(r.GetString(10)) ?? Array.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            var flags = JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(11))
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            list.Add(new RegionModel(
                r.GetInt64(0),
                r.GetString(1),
                r.GetString(2),
                r.GetInt32(3),
                r.GetInt32(4),
                r.GetInt32(5),
                r.GetInt32(6),
                r.GetInt32(7),
                r.GetString(8),
                users,
                groups,
                new Dictionary<string, string>(flags, StringComparer.OrdinalIgnoreCase)));
        }

        return list;
    }

    public async Task<RegionModel> UpsertAsync(RegionModel region, CancellationToken ct = default)
    {
        string usersJson = JsonSerializer.Serialize(region.AllowedUsers.ToArray());
        string groupsJson = JsonSerializer.Serialize(region.AllowedGroups.ToArray());
        string flagsJson = JsonSerializer.Serialize(region.Flags);

        long id = await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO regions (name, world_name, min_x, min_y, max_x, max_y, priority, owner_account, allowed_users_json, allowed_groups_json, flags_json)
                VALUES ($name, $world, $minX, $minY, $maxX, $maxY, $prio, $owner, $users, $groups, $flags)
                ON CONFLICT(name) DO UPDATE SET
                    world_name = excluded.world_name,
                    min_x = excluded.min_x,
                    min_y = excluded.min_y,
                    max_x = excluded.max_x,
                    max_y = excluded.max_y,
                    priority = excluded.priority,
                    owner_account = excluded.owner_account,
                    allowed_users_json = excluded.allowed_users_json,
                    allowed_groups_json = excluded.allowed_groups_json,
                    flags_json = excluded.flags_json;
                SELECT id FROM regions WHERE name = $name;
                """;
            cmd.Parameters.AddWithValue("$name", region.Name);
            cmd.Parameters.AddWithValue("$world", region.WorldName);
            cmd.Parameters.AddWithValue("$minX", region.MinX);
            cmd.Parameters.AddWithValue("$minY", region.MinY);
            cmd.Parameters.AddWithValue("$maxX", region.MaxX);
            cmd.Parameters.AddWithValue("$maxY", region.MaxY);
            cmd.Parameters.AddWithValue("$prio", region.Priority);
            cmd.Parameters.AddWithValue("$owner", region.OwnerAccount);
            cmd.Parameters.AddWithValue("$users", usersJson);
            cmd.Parameters.AddWithValue("$groups", groupsJson);
            cmd.Parameters.AddWithValue("$flags", flagsJson);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false));
        }, ct).ConfigureAwait(false);

        return region with { Id = id };
    }

    public async Task<bool> DeleteAsync(string name, CancellationToken ct = default)
    {
        int rows = await _db.ExecuteWriteAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM regions WHERE name = $name;";
            cmd.Parameters.AddWithValue("$name", name);
            return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        return rows > 0;
    }
}
