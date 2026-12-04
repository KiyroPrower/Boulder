using Microsoft.Data.Sqlite;

namespace Boulder.Storage;

/// <summary>
/// Non-blocking async SQLite database configured with WAL journaling for concurrent reads
/// and serialized write transactions without ever stalling the 60 TPS Terraria game loop.
/// </summary>
public sealed class BoulderDatabase : IAsyncDisposable
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public BoulderDatabase(string databasePath)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        };

        _connectionString = builder.ToString();
    }

    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var pragma = conn.CreateCommand();
        pragma.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            PRAGMA foreign_keys = ON;
            PRAGMA busy_timeout = 5000;
            """;
        await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return conn;
    }

    public async Task ExecuteWriteAsync(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task> work,
        CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection conn = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await work(conn, tx, cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<T> ExecuteWriteAsync<T>(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using SqliteConnection conn = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                T result = await work(conn, tx, cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
            catch
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task InitializeSchemaAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteWriteAsync(async (conn, tx, ct) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS groups (
                    name TEXT PRIMARY KEY COLLATE NOCASE,
                    parent_name TEXT NULL,
                    prefix TEXT NOT NULL DEFAULT '',
                    chat_color TEXT NOT NULL DEFAULT '255,255,255',
                    permissions_json TEXT NOT NULL DEFAULT '[]'
                );

                CREATE TABLE IF NOT EXISTS accounts (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    username TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    password_hash TEXT NOT NULL,
                    group_name TEXT NOT NULL DEFAULT 'member',
                    last_ip TEXT NOT NULL DEFAULT '',
                    last_uuid TEXT NOT NULL DEFAULT '',
                    created_at_utc TEXT NOT NULL,
                    last_login_utc TEXT NOT NULL
                );

                CREATE INDEX IF NOT EXISTS idx_accounts_username ON accounts(username);

                CREATE TABLE IF NOT EXISTS bans (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    target_name TEXT NOT NULL DEFAULT '' COLLATE NOCASE,
                    target_ip TEXT NOT NULL DEFAULT '',
                    target_uuid TEXT NOT NULL DEFAULT '',
                    reason TEXT NOT NULL,
                    issued_by TEXT NOT NULL,
                    created_at_utc TEXT NOT NULL,
                    expires_at_utc TEXT NULL,
                    revoked INTEGER NOT NULL DEFAULT 0
                );

                CREATE INDEX IF NOT EXISTS idx_bans_active ON bans(revoked, target_name, target_ip, target_uuid);

                CREATE TABLE IF NOT EXISTS regions (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    world_name TEXT NOT NULL COLLATE NOCASE,
                    min_x INTEGER NOT NULL,
                    min_y INTEGER NOT NULL,
                    max_x INTEGER NOT NULL,
                    max_y INTEGER NOT NULL,
                    priority INTEGER NOT NULL DEFAULT 0,
                    owner_account TEXT NOT NULL DEFAULT '',
                    allowed_users_json TEXT NOT NULL DEFAULT '[]',
                    allowed_groups_json TEXT NOT NULL DEFAULT '[]',
                    flags_json TEXT NOT NULL DEFAULT '{}'
                );

                CREATE INDEX IF NOT EXISTS idx_regions_world ON regions(world_name);

                CREATE TABLE IF NOT EXISTS ssc_characters (
                    account_id INTEGER NOT NULL,
                    world_name TEXT NOT NULL COLLATE NOCASE,
                    version INTEGER NOT NULL,
                    payload_json TEXT NOT NULL,
                    saved_at_utc TEXT NOT NULL,
                    PRIMARY KEY (account_id, world_name)
                );

                CREATE TABLE IF NOT EXISTS ssc_history (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    account_id INTEGER NOT NULL,
                    world_name TEXT NOT NULL COLLATE NOCASE,
                    version INTEGER NOT NULL,
                    payload_json TEXT NOT NULL,
                    saved_at_utc TEXT NOT NULL
                );

                CREATE INDEX IF NOT EXISTS idx_ssc_history_lookup
                    ON ssc_history(account_id, world_name, version DESC);

                CREATE TABLE IF NOT EXISTS plugin_kv (
                    plugin_id TEXT NOT NULL COLLATE NOCASE,
                    key TEXT NOT NULL,
                    value_json TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL,
                    PRIMARY KEY (plugin_id, key)
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            // Seed default RBAC groups if none exist yet
            await SeedGroupIfMissingAsync(conn, tx, "guest", null, "[Guest]", "200,200,200",
                "[\"boulder.help\",\"boulder.status\",\"boulder.who\",\"boulder.account.register\",\"boulder.account.login\",\"boulder.chat\"]", ct);
            await SeedGroupIfMissingAsync(conn, tx, "member", "guest", "[Member]", "135,215,255",
                "[\"boulder.build\",\"boulder.pvp\",\"boulder.region.info\",\"boulder.tps\",\"boulder.tp.spawn\",\"boulder.tp.tpa\"]", ct);
            await SeedGroupIfMissingAsync(conn, tx, "moderator", "member", "[Mod]", "110,240,150",
                "[\"boulder.mod.*\",\"boulder.region.manage\",\"boulder.kick\",\"boulder.ban\"]", ct);
            await SeedGroupIfMissingAsync(conn, tx, "admin", "moderator", "[Admin]", "255,190,90",
                "[\"boulder.admin.*\",\"boulder.region.bypass\",\"-boulder.admin.stop\"]", ct);
            await SeedGroupIfMissingAsync(conn, tx, "owner", "admin", "[Owner]", "255,105,180",
                "[\"*\"]", ct);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task SeedGroupIfMissingAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string name,
        string? parent,
        string prefix,
        string color,
        string permissionsJson,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO groups (name, parent_name, prefix, chat_color, permissions_json)
            VALUES ($name, $parent, $prefix, $color, $perms);
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$parent", (object?)parent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$prefix", prefix);
        cmd.Parameters.AddWithValue("$color", color);
        cmd.Parameters.AddWithValue("$perms", permissionsJson);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        _writeGate.Dispose();
        SqliteConnection.ClearAllPools();
        return ValueTask.CompletedTask;
    }
}
