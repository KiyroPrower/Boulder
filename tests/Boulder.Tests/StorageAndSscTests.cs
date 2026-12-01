using Boulder.Core.Security;
using Boulder.Sdk.Models;
using Boulder.Storage;
using Boulder.Storage.Models;
using Boulder.Storage.Repositories;
using Xunit;

namespace Boulder.Tests;

public sealed class StorageAndSscTests
{
    [Fact]
    public async Task AsyncSqliteWal_AccountsBansAndSscRollback_WorkTransactionally()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"boulder_store_{Guid.NewGuid():N}.db");
        try
        {
            await using var db = new BoulderDatabase(dbPath);
            await db.InitializeSchemaAsync();

            var accounts = new AccountRepository(db);
            var bans = new BanRepository(db);
            var ssc = new SscRepository(db, maxHistoryPerAccount: 5);

            // Accounts
            AccountRecord acc = await accounts.CreateAsync("Kiyro", PasswordHasher.Hash("pw123456"), "owner", "10.0.0.1", "uuid-k");
            Assert.True(acc.Id > 0);
            Assert.NotNull(await accounts.GetByUsernameAsync("kiyro")); // Case-insensitive NOCASE

            // Bans (active + revoke)
            BanRecord ban = await bans.AddBanAsync("Griefer", "10.0.0.99", "uuid-g", "Lava griefing", "Kiyro", TimeSpan.FromHours(2));
            Assert.NotNull(await bans.FindActiveBanAsync("griefer", null, null));
            Assert.NotNull(await bans.FindActiveBanAsync(null, "10.0.0.99", null));
            Assert.Equal(1, await bans.RevokeByTargetAsync("Griefer"));
            Assert.Null(await bans.FindActiveBanAsync("Griefer", "10.0.0.99", "uuid-g"));

            // SSC versioned save + rollback
            var snap1 = MakeSnapshot(acc.Id, "TerraWorld", hp: 400, firstItemId: 4956); // Zenith
            var saved1 = await ssc.SaveTransactionalAsync(snap1);
            Assert.Equal(1, saved1.Version);

            var snap2 = MakeSnapshot(acc.Id, "TerraWorld", hp: 100, firstItemId: 0); // Accidental wipe!
            var saved2 = await ssc.SaveTransactionalAsync(snap2);
            Assert.Equal(2, saved2.Version);

            IReadOnlyList<int> history = await ssc.ListHistoryVersionsAsync(acc.Id, "TerraWorld");
            Assert.Equal(new[] { 2, 1 }, history);

            // Roll back to v1 -> restored as v3 with Zenith intact!
            SscCharacterSnapshot? restored = await ssc.RollbackToVersionAsync(acc.Id, "TerraWorld", targetVersion: 1);
            Assert.NotNull(restored);
            Assert.Equal(3, restored!.Version);
            Assert.Equal(400, restored.Health);
            Assert.Equal(4956, restored.Inventory[0].NetId);
        }
        finally
        {
            foreach (string f in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
            {
                try { if (File.Exists(f)) File.Delete(f); } catch { }
            }
        }
    }

    private static SscCharacterSnapshot MakeSnapshot(long accountId, string world, int hp, int firstItemId)
    {
        var inv = new SscItemSlot[58];
        inv[0] = new SscItemSlot(firstItemId, firstItemId > 0 ? 1 : 0, 81);
        return new SscCharacterSnapshot(
            accountId, world, 0, hp, 500, 200, 200, 12,
            inv, Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(),
            Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(),
            Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(),
            Array.Empty<SscItemSlot>(), Array.Empty<SscItemSlot>(),
            DateTimeOffset.UtcNow);
    }
}
