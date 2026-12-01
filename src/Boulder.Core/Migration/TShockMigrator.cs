using System.Text.Json;
using System.Text.RegularExpressions;
using Boulder.Core.Configuration;
using Boulder.Sdk.Models;
using Boulder.Storage.Models;
using Boulder.Storage.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Migration;

public sealed record TShockMigrationSummary(
    bool MigratedConfig,
    int GroupsImported,
    int AccountsImported,
    int RegionsImported,
    int BansImported);

public sealed record TShockDryRunReport(
    bool HasTShockConfig,
    bool HasSscConfig,
    bool HasSqliteDb,
    int GroupCount,
    int AccountCount,
    int RegionCount,
    int ActiveBanCount,
    int LegacyPluginCount,
    IReadOnlyList<string> Notes);

/// <summary>
/// Non-destructive automatic migrator from a TShock 5/6 directory (tshock/config.json,
/// tshock/sscconfig.json, tshock/motd.txt, tshock/tshock.sqlite) into Boulder's config
/// and async SQLite WAL database while preserving every original file intact.
/// </summary>
public static class TShockMigrator
{
    /// <summary>
    /// Non-destructive read-only analysis of a TShock installation without modifying or deleting any file.
    /// </summary>
    public static async Task<TShockDryRunReport> AnalyzeDryRunAsync(string baseDirectory, CancellationToken ct = default)
    {
        string tshockDir = Path.Combine(baseDirectory, "tshock");
        string cfgPath = Path.Combine(tshockDir, "config.json");
        string sscPath = Path.Combine(tshockDir, "sscconfig.json");
        string dbPath = Path.Combine(tshockDir, "tshock.sqlite");
        string legacyDir = Path.Combine(baseDirectory, "ServerPlugins");

        bool hasCfg = File.Exists(cfgPath);
        bool hasSsc = File.Exists(sscPath);
        bool hasDb = File.Exists(dbPath);
        int legacyPlugins = Directory.Exists(legacyDir)
            ? Directory.EnumerateFiles(legacyDir, "*.dll", SearchOption.TopDirectoryOnly).Count()
            : 0;

        int groups = 0, accounts = 0, regions = 0, bans = 0;
        var notes = new List<string>();

        if (hasDb)
        {
            var csb = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly };
            await using var conn = new SqliteConnection(csb.ToString());
            await conn.OpenAsync(ct).ConfigureAwait(false);

            groups = await CountTableSafeAsync(conn, "GroupList", ct).ConfigureAwait(false);
            accounts = await CountTableSafeAsync(conn, "Users", ct).ConfigureAwait(false);
            regions = await CountTableSafeAsync(conn, "Regions", ct).ConfigureAwait(false);
            bans = await CountTableSafeAsync(conn, "PlayerBans", ct).ConfigureAwait(false);
        }
        else
        {
            notes.Add("No tshock/tshock.sqlite found; only configuration files will be migrated.");
        }

        if (legacyPlugins > 0)
        {
            notes.Add($"Found {legacyPlugins} legacy DLL(s) in ServerPlugins/; optional TShockCompatBridge can host them.");
        }

        notes.Add("Dry-run only: zero files were modified or deleted.");
        return new TShockDryRunReport(hasCfg, hasSsc, hasDb, groups, accounts, regions, bans, legacyPlugins, notes);
    }

    private static async Task<int> CountTableSafeAsync(SqliteConnection conn, string table, CancellationToken ct)
    {
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {table};";
            return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        }
        catch
        {
            return 0;
        }
    }

    public static async Task<TShockMigrationSummary> MigrateIfPresentAsync(
        string baseDirectory,
        BoulderConfig config,
        string boulderConfigPath,
        GroupRepository groupRepo,
        AccountRepository accountRepo,
        RegionRepository regionRepo,
        BanRepository banRepo,
        ILogger logger,
        bool force = false,
        CancellationToken ct = default)
    {
        string tshockDir = Path.Combine(baseDirectory, "tshock");
        string tshockConfigPath = Path.Combine(tshockDir, "config.json");
        string tshockSscPath = Path.Combine(tshockDir, "sscconfig.json");
        string tshockMotdPath = Path.Combine(tshockDir, "motd.txt");
        string tshockDbPath = Path.Combine(tshockDir, "tshock.sqlite");

        if (!Directory.Exists(tshockDir) || (!File.Exists(tshockConfigPath) && !File.Exists(tshockDbPath)))
        {
            return new TShockMigrationSummary(false, 0, 0, 0, 0);
        }

        if (config.Compat.MigratedFromTShock && !force)
        {
            return new TShockMigrationSummary(false, 0, 0, 0, 0);
        }

        bool migratedConfig = false;
        if (File.Exists(tshockConfigPath))
        {
            ApplyTShockConfig(tshockConfigPath, tshockSscPath, tshockMotdPath, baseDirectory, config, logger);
            migratedConfig = true;
        }

        int groupsImported = 0;
        int accountsImported = 0;
        int regionsImported = 0;
        int bansImported = 0;

        if (File.Exists(tshockDbPath))
        {
            (groupsImported, accountsImported, regionsImported, bansImported) =
                await ImportTShockSqliteAsync(tshockDbPath, groupRepo, accountRepo, regionRepo, banRepo, logger, ct).ConfigureAwait(false);
        }

        // Ensure superadmin group exists in Boulder RBAC if referenced by migrated config
        if (string.Equals(config.Security.DefaultGuestGroup, "superadmin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(config.Security.DefaultRegisteredGroup, "superadmin", StringComparison.OrdinalIgnoreCase))
        {
            await groupRepo.UpsertAsync(new GroupRecord("superadmin", "owner", "[SuperAdmin]", "255,255,255", new[] { "*" }), ct).ConfigureAwait(false);
        }

        config.Compat.MigratedFromTShock = true;
        config.Save(boulderConfigPath);

        logger.LogInformation(
            "TShock migration complete: config={Cfg}, groups={G}, accounts={A}, regions={R}, bans={B}. Original files preserved in tshock/.",
            migratedConfig, groupsImported, accountsImported, regionsImported, bansImported);

        return new TShockMigrationSummary(migratedConfig, groupsImported, accountsImported, regionsImported, bansImported);
    }

    private static void ApplyTShockConfig(
        string configPath,
        string sscPath,
        string motdPath,
        string baseDirectory,
        BoulderConfig config,
        ILogger logger)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(configPath));
            JsonElement root = doc.RootElement.TryGetProperty("Settings", out JsonElement s) ? s : doc.RootElement;

            if (TryGetInt(root, "ServerPort", out int port)) config.Server.Port = port;
            if (TryGetInt(root, "MaxSlots", out int maxSlots)) config.Server.MaxPlayers = maxSlots;
            if (TryGetString(root, "ServerPassword", out string? pass)) config.Server.Password = pass ?? string.Empty;
            if (TryGetString(root, "ServerName", out string? name) && !string.IsNullOrWhiteSpace(name)) config.Server.Name = name;
            if (TryGetString(root, "CommandSpecifier", out string? spec) && !string.IsNullOrWhiteSpace(spec)) config.Server.CommandPrefix = spec;

            if (TryGetString(root, "DefaultGuestGroupName", out string? guestGroup) && !string.IsNullOrWhiteSpace(guestGroup))
                config.Security.DefaultGuestGroup = guestGroup;
            if (TryGetString(root, "DefaultRegistrationGroupName", out string? regGroup) && !string.IsNullOrWhiteSpace(regGroup))
                config.Security.DefaultRegisteredGroup = regGroup;
            if (TryGetBool(root, "RequireLogin", out bool reqLogin))
                config.Security.RequireLoginToBuild = reqLogin;
            if (TryGetInt(root, "MinimumPasswordLength", out int minPw))
                config.Security.MinPasswordLength = minPw;

            // Preserve generous thresholds from TShock so VeinMiner/Challenger/SmartQoL never trigger false kicks
            if (TryGetInt(root, "TilePlaceThreshold", out int tileThresh))
                config.Firewall.MaxTileEditsPerSecond = Math.Max(tileThresh, 200);
            if (TryGetInt(root, "ProjectileThreshold", out int projThresh))
                config.Firewall.MaxProjectilesPerSecond = Math.Max(projThresh, 200);
            config.Firewall.MaxPacketsPerSecond = Math.Max(config.Firewall.MaxPacketsPerSecond, 600);
            config.Firewall.AutoKickFlooders = false;

            if (TryGetInt(root, "RestApiPort", out int restPort))
                config.WebAdmin.Port = restPort;

            // Enable legacy TShock 6.x plugin bridge automatically if ServerPlugins/ + bin/TerrariaServer.dll exist
            string legacyDir = Path.Combine(baseDirectory, "ServerPlugins");
            string tsapiDll = Path.Combine(baseDirectory, "bin", "TerrariaServer.dll");
            if (Directory.Exists(legacyDir) && File.Exists(tsapiDll))
            {
                config.Compat.EnableTShockPluginBridge = true;
                config.Compat.LegacyPluginsDirectory = "ServerPlugins";
                config.Compat.TsapiAssemblyPath = "bin/TerrariaServer.dll";
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Partial error reading TShock config.json during migration.");
        }

        if (File.Exists(sscPath))
        {
            try
            {
                using JsonDocument sscDoc = JsonDocument.Parse(File.ReadAllText(sscPath));
                JsonElement root = sscDoc.RootElement.TryGetProperty("Settings", out JsonElement s) ? s : sscDoc.RootElement;
                if (TryGetBool(root, "Enabled", out bool enabled))
                    config.Ssc.Enabled = enabled;
                if (TryGetInt(root, "ServerSideCharacterSave", out int saveMins) && saveMins > 0)
                    config.Ssc.AutoSaveIntervalSeconds = saveMins * 60;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not read TShock sscconfig.json during migration.");
            }
        }

        if (File.Exists(motdPath))
        {
            try
            {
                string firstLine = File.ReadLines(motdPath).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(firstLine))
                {
                    config.Server.Motd = SanitizeMotdBranding(firstLine);
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// Replaces both plain "TShock" and TShock's default per-letter rainbow-colored tag sequence
    /// ([c/HEX:T][c/HEX:S][c/HEX:h][c/HEX:o][c/HEX:c][c/HEX:k]) with Boulder branding.
    /// </summary>
    public static string SanitizeMotdBranding(string motdLine)
    {
        if (string.IsNullOrEmpty(motdLine))
        {
            return motdLine;
        }

        const string boulderRainbow = "[c/7ddff8:B][c/81dbf6:o][c/86d7f4:u][c/8ad3f3:l][c/8ecef1:d][c/93caef:e][c/9ac6ed:r]";
        string replaced = Regex.Replace(
            motdLine,
            @"\[c/[0-9a-fA-F]+:T\]\[c/[0-9a-fA-F]+:S\]\[c/[0-9a-fA-F]+:h\]\[c/[0-9a-fA-F]+:o\]\[c/[0-9a-fA-F]+:c\]\[c/[0-9a-fA-F]+:k\]",
            boulderRainbow,
            RegexOptions.IgnoreCase);

        return replaced.Replace("TShock", "Boulder", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<(int Groups, int Accounts, int Regions, int Bans)> ImportTShockSqliteAsync(
        string tshockDbPath,
        GroupRepository groupRepo,
        AccountRepository accountRepo,
        RegionRepository regionRepo,
        BanRepository banRepo,
        ILogger logger,
        CancellationToken ct)
    {
        int groups = 0, accounts = 0, regions = 0, bans = 0;

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = tshockDbPath,
            Mode = SqliteOpenMode.ReadOnly
        };

        await using var conn = new SqliteConnection(csb.ToString());
        await conn.OpenAsync(ct).ConfigureAwait(false);

        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var tblCmd = conn.CreateCommand())
        {
            tblCmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table';";
            await using SqliteDataReader r = await tblCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                tables.Add(r.GetString(0));
            }
        }

        if (tables.Contains("GroupList"))
        {
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT GroupName, Parent, Commands, ChatColor, Prefix FROM GroupList;";
                await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    string name = r.IsDBNull(0) ? "" : r.GetString(0);
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    string? parent = r.IsDBNull(1) ? null : r.GetString(1);
                    if (string.IsNullOrWhiteSpace(parent)) parent = null;

                    string rawPerms = r.IsDBNull(2) ? "" : r.GetString(2);
                    string color = r.IsDBNull(3) ? "255,255,255" : r.GetString(3);
                    string prefix = r.IsDBNull(4) ? "" : r.GetString(4);

                    var perms = rawPerms
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(p => p.StartsWith('!') ? "-" + p[1..] : p)
                        .ToList();

                    if (name.Equals("superadmin", StringComparison.OrdinalIgnoreCase) && !perms.Contains("*"))
                    {
                        perms.Add("*");
                    }

                    await groupRepo.UpsertAsync(new GroupRecord(name, parent, prefix, color, perms), ct).ConfigureAwait(false);
                    groups++;
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Skipped GroupList import due to schema difference.");
            }
        }

        if (tables.Contains("Users"))
        {
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT Username, Password, Usergroup, UUID FROM Users;";
                await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    string username = r.IsDBNull(0) ? "" : r.GetString(0);
                    if (string.IsNullOrWhiteSpace(username)) continue;
                    if (await accountRepo.GetByUsernameAsync(username, ct).ConfigureAwait(false) is not null) continue;

                    string rawHash = r.IsDBNull(1) ? "" : r.GetString(1);
                    string group = r.IsDBNull(2) ? "member" : r.GetString(2);
                    string uuid = r.IsDBNull(3) ? "" : r.GetString(3);

                    await accountRepo.CreateAsync(username, $"legacy-bcrypt${rawHash}", group, string.Empty, uuid, ct).ConfigureAwait(false);
                    accounts++;
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Skipped Users import due to schema difference.");
            }
        }

        if (tables.Contains("Regions"))
        {
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT RegionName, WorldID, X1, Y1, width, height, Owner, Z FROM Regions;";
                await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    string rName = r.IsDBNull(0) ? "" : r.GetString(0);
                    if (string.IsNullOrWhiteSpace(rName)) continue;

                    string worldId = r.IsDBNull(1) ? "default" : r.GetValue(1)?.ToString() ?? "default";
                    int x1 = r.IsDBNull(2) ? 0 : r.GetInt32(2);
                    int y1 = r.IsDBNull(3) ? 0 : r.GetInt32(3);
                    int w = r.IsDBNull(4) ? 0 : r.GetInt32(4);
                    int h = r.IsDBNull(5) ? 0 : r.GetInt32(5);
                    string owner = r.IsDBNull(6) ? "" : r.GetString(6);
                    int z = r.IsDBNull(7) ? 0 : r.GetInt32(7);

                    var model = new RegionModel(
                        0, rName, worldId, x1, y1, x1 + w, y1 + h, z, owner,
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                    await regionRepo.UpsertAsync(model, ct).ConfigureAwait(false);
                    regions++;
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Skipped Regions import due to schema difference.");
            }
        }

        if (tables.Contains("PlayerBans"))
        {
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT Identifier, Reason, BanningUser, ExpirationDateTime FROM PlayerBans;";
                await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    string ident = r.IsDBNull(0) ? "" : r.GetString(0);
                    if (string.IsNullOrWhiteSpace(ident)) continue;

                    string reason = r.IsDBNull(1) ? "Imported from TShock" : r.GetString(1);
                    string by = r.IsDBNull(2) ? "TShock" : r.GetString(2);
                    TimeSpan? dur = null;
                    if (!r.IsDBNull(3) && long.TryParse(r.GetValue(3)?.ToString(), out long ticks) && ticks > 0)
                    {
                        var exp = new DateTimeOffset(ticks, TimeSpan.Zero);
                        if (exp <= DateTimeOffset.UtcNow) continue;
                        dur = exp - DateTimeOffset.UtcNow;
                    }

                    string name = ident.StartsWith("acc:", StringComparison.OrdinalIgnoreCase) ? ident[4..] : "";
                    string ip = ident.StartsWith("ip:", StringComparison.OrdinalIgnoreCase) ? ident[3..] : "";
                    string uuid = ident.StartsWith("uuid:", StringComparison.OrdinalIgnoreCase) ? ident[5..] : "";
                    if (name.Length == 0 && ip.Length == 0 && uuid.Length == 0) name = ident;

                    await banRepo.AddBanAsync(name, ip, uuid, reason, by, dur, ct).ConfigureAwait(false);
                    bans++;
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Skipped PlayerBans import due to schema difference.");
            }
        }

        return (groups, accounts, regions, bans);
    }

    private static bool TryGetInt(JsonElement el, string prop, out int value)
    {
        if (el.TryGetProperty(prop, out JsonElement p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out value))
            return true;
        value = 0;
        return false;
    }

    private static bool TryGetBool(JsonElement el, string prop, out bool value)
    {
        if (el.TryGetProperty(prop, out JsonElement p) && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False))
        {
            value = p.GetBoolean();
            return true;
        }
        value = false;
        return false;
    }

    private static bool TryGetString(JsonElement el, string prop, out string? value)
    {
        if (el.TryGetProperty(prop, out JsonElement p) && p.ValueKind == JsonValueKind.String)
        {
            value = p.GetString();
            return true;
        }
        value = null;
        return false;
    }
}
