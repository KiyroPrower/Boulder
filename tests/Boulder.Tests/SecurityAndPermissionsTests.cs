using Boulder.Core.Security;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Xunit;

namespace Boulder.Tests;

public sealed class SecurityAndPermissionsTests
{
    [Fact]
    public void PasswordHasher_PBKDF2_VerifiesValidAndRejectsInvalid()
    {
        string hash = PasswordHasher.Hash("SuperSecret!2026");
        Assert.StartsWith("pbkdf2-sha512$", hash);
        Assert.True(PasswordHasher.Verify("SuperSecret!2026", hash));
        Assert.False(PasswordHasher.Verify("WrongPassword", hash));
        Assert.False(PasswordHasher.Verify("", hash));
    }

    [Fact]
    public void PermissionEvaluator_SupportsWildcardsAndExplicitNegations()
    {
        string[] rules = { "boulder.admin.*", "-boulder.admin.stop", "boulder.help" };

        Assert.True(PermissionEvaluator.Evaluate(rules, "boulder.admin.plugins"));
        Assert.True(PermissionEvaluator.Evaluate(rules, "boulder.admin.kick"));
        Assert.False(PermissionEvaluator.Evaluate(rules, "boulder.admin.stop"));
        Assert.True(PermissionEvaluator.Evaluate(rules, "boulder.help"));
        Assert.False(PermissionEvaluator.Evaluate(rules, "boulder.unknown"));
    }

    [Fact]
    public async Task PermissionService_ResolvesSeededInheritanceChain()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"boulder_perm_{Guid.NewGuid():N}.db");
        try
        {
            await using var db = new BoulderDatabase(dbPath);
            await db.InitializeSchemaAsync();

            var perms = new PermissionService(new GroupRepository(db));
            await perms.ReloadAsync();

            Assert.True(perms.HasPermission("guest", "boulder.help"));
            Assert.False(perms.HasPermission("guest", "boulder.build"));

            Assert.True(perms.HasPermission("member", "boulder.help")); // Inherited from guest
            Assert.True(perms.HasPermission("member", "boulder.build"));

            Assert.True(perms.HasPermission("admin", "boulder.admin.plugins"));
            Assert.False(perms.HasPermission("admin", "boulder.admin.stop")); // Explicitly negated

            Assert.True(perms.HasPermission("owner", "boulder.admin.stop")); // Owner overrides with *
            Assert.True(perms.HasPermission("owner", "anything.custom.perm"));
        }
        finally
        {
            TryDeleteDb(dbPath);
        }
    }

    private static void TryDeleteDb(string path)
    {
        foreach (string f in new[] { path, path + "-wal", path + "-shm" })
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }
}
