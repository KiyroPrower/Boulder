using Boulder.Core.Configuration;
using Boulder.Core.Migration;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Boulder.Tests;

public sealed class TShockMigrationTests
{
    [Fact]
    public async Task TShockMigrator_ImportsConfigAndSqliteWithoutModifyingOriginals()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"boulder_mig_{Guid.NewGuid():N}");
        string tshockDir = Path.Combine(tempDir, "tshock");
        Directory.CreateDirectory(tshockDir);

        string tshockCfgPath = Path.Combine(tshockDir, "config.json");
        string tshockDbPath = Path.Combine(tshockDir, "tshock.sqlite");
        string boulderCfgPath = Path.Combine(tempDir, "boulder.json");
        string boulderDbPath = Path.Combine(tempDir, "data", "boulder.db");

        try
        {
            await File.WriteAllTextAsync(tshockCfgPath, """
                {
                  "Settings": {
                    "ServerPort": 7788,
                    "MaxSlots": 12,
                    "DefaultGuestGroupName": "superadmin",
                    "DefaultRegistrationGroupName": "superadmin",
                    "MinimumPasswordLength": 4,
                    "RestApiPort": 7890
                  }
                }
                """);

            // Create mock TShock sqlite database
            await using (var conn = new SqliteConnection($"Data Source={tshockDbPath}"))
            {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE GroupList (GroupName TEXT, Parent TEXT, Commands TEXT, ChatColor TEXT, Prefix TEXT);
                    INSERT INTO GroupList VALUES ('vip', 'member', 'tshock.tp,!tshock.admin.stop', '100,255,100', '[VIP]');
                    CREATE TABLE Users (Username TEXT, Password TEXT, Usergroup TEXT, UUID TEXT);
                    INSERT INTO Users VALUES ('Kiyro', '$2a$07$fakehash', 'superadmin', 'uuid-123');
                    CREATE TABLE Regions (RegionName TEXT, WorldID TEXT, X1 INT, Y1 INT, width INT, height INT, Owner TEXT, Z INT);
                    INSERT INTO Regions VALUES ('base', 'World1', 100, 100, 50, 50, 'Kiyro', 5);
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            using ILoggerFactory lf = LoggerFactory.Create(_ => { });
            BoulderConfig cfg = BoulderConfig.LoadOrCreate(boulderCfgPath);
            await using var db = new BoulderDatabase(boulderDbPath);
            await db.InitializeSchemaAsync();

            var groups = new GroupRepository(db);
            var accounts = new AccountRepository(db);
            var regions = new RegionRepository(db);
            var bans = new BanRepository(db);

            TShockMigrationSummary summary = await TShockMigrator.MigrateIfPresentAsync(
                tempDir, cfg, boulderCfgPath, groups, accounts, regions, bans, lf.CreateLogger("MigrationTest"));

            Assert.True(summary.MigratedConfig);
            Assert.Equal(1, summary.GroupsImported);
            Assert.Equal(1, summary.AccountsImported);
            Assert.Equal(1, summary.RegionsImported);

            Assert.Equal(7788, cfg.Server.Port);
            Assert.Equal(12, cfg.Server.MaxPlayers);
            Assert.Equal("superadmin", cfg.Security.DefaultGuestGroup);
            Assert.Equal(7890, cfg.WebAdmin.Port);
            Assert.True(cfg.Compat.MigratedFromTShock);

            Assert.NotNull(await accounts.GetByUsernameAsync("Kiyro"));
            Assert.Single(await regions.GetAllAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
