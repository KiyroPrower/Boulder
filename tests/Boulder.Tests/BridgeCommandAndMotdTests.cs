using Boulder.Core.Migration;
using Boulder.Engine.Otapi;
using Boulder.Sdk.Services;
using OTAPI;
using Xunit;

namespace Boulder.Tests;

public sealed class BridgeCommandAndMotdTests
{
    private sealed class DenyAllPermissionService : IPermissionService
    {
        public bool HasPermission(string groupName, string permission) => false;
        public IReadOnlyList<string> GetGroupNames() => Array.Empty<string>();
        public ValueTask ReloadAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
    [Fact]
    public void FormatMotd_ExpandsMapServerPlayersAndSpecifierTokens()
    {
        string template = "Welcome to [c/ffff00:%map%] on [c/7ddff8:B][c/81dbf6:o][c/86d7f4:u][c/8ad3f3:l][c/8ecef1:d][c/93caef:e][c/9ac6ed:r] (%onlineplayers%/%serverslots%): %players% — type %specifier%help (%server%)";
        string formatted = OtapiServerEngine.FormatMotd(
            template,
            worldName: "Jarona",
            serverName: "Boulder Terraria Server",
            onlinePlayers: 2,
            maxPlayers: 8,
            playerNames: new[] { "Fennel", "CHKDSK" },
            commandPrefix: "/");

        Assert.DoesNotContain("%map%", formatted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[c/ffff00:Jarona]", formatted);
        Assert.Contains("(2/8): Fennel, CHKDSK", formatted);
        Assert.Contains("type /help", formatted);
        Assert.Contains("(Boulder Terraria Server)", formatted);

        // Fallback to serverName when worldName is empty
        string fallback = OtapiServerEngine.FormatMotd("Welcome to %map%!", "", "MyBoulder", 0, 8, Array.Empty<string>(), "/");
        Assert.Equal("Welcome to MyBoulder!", fallback);
    }

    [Fact]
    public void SanitizeMotdBranding_ReplacesBothRainbowAndPlainTShockWithBoulder()
    {
        string rainbowTShock = "Welcome to [c/ffff00:%map%] on [c/7ddff8:T][c/81dbf6:S][c/86d7f4:h][c/8ad3f3:o][c/8ecef1:c][c/93caef:k] for [c/55d284:T][c/62d27a:e][c/6fd16f:r][c/7cd165:r][c/89d15a:a][c/95d150:r][c/a4d145:i][c/b1d03b:a].";
        string sanitized = TShockMigrator.SanitizeMotdBranding(rainbowTShock);

        Assert.DoesNotContain("[c/7ddff8:T][c/81dbf6:S]", sanitized);
        Assert.Contains("[c/7ddff8:B][c/81dbf6:o][c/86d7f4:u][c/8ad3f3:l][c/8ecef1:d][c/93caef:e][c/9ac6ed:r]", sanitized);
        Assert.Contains("%map%", sanitized);

        string plain = TShockMigrator.SanitizeMotdBranding("Running TShock server");
        Assert.Equal("Running Boulder server", plain);
    }

    [Fact]
    public void OtapiPlayerAdapter_HonorsLegacyTShockSuperAdminPermissionFallback()
    {
        var perms = new DenyAllPermissionService();

        // Player in 'guest' group in Boulder, but authenticated as SuperAdmin inside TShock bridge
        var bridgedAdmin = new OtapiPlayerAdapter(
            index: 0,
            defaultGroup: "guest",
            ipAddress: "127.0.0.1",
            clientUuid: "uuid-1",
            permissions: perms,
            runOnMainThread: a => a(),
            legacyPermissionFallback: (slot, perm) => slot == 0);

        Assert.True(bridgedAdmin.HasPermission("boulder.admin.plugins"));
        Assert.True(bridgedAdmin.HasPermission("boulder.admin.reload"));

        // Non-admin player without legacy fallback stays denied
        var regularGuest = new OtapiPlayerAdapter(
            index: 1,
            defaultGroup: "guest",
            ipAddress: "127.0.0.1",
            clientUuid: "uuid-2",
            permissions: perms,
            runOnMainThread: a => a(),
            legacyPermissionFallback: (slot, perm) => slot == 0);

        Assert.False(regularGuest.HasPermission("boulder.admin.plugins"));
    }

    [Fact]
    public void EarlyCommandHook_CancelsBeforeLaterTsapiSubscriberSeesCommand()
    {
        bool boulderHandled = false;
        bool tsapiSawUncancelled = false;

        void EarlyBoulderHandler(object? s, Hooks.Main.CommandProcessEventArgs e)
        {
            if (string.Equals(e.Command, "happiness", StringComparison.OrdinalIgnoreCase))
            {
                boulderHandled = true;
                e.Result = HookResult.Cancel;
            }
        }

        void LaterTsapiHandler(object? s, Hooks.Main.CommandProcessEventArgs e)
        {
            if (e.Result != HookResult.Cancel)
            {
                tsapiSawUncancelled = true;
            }
        }

        Hooks.Main.CommandProcess += EarlyBoulderHandler;
        Hooks.Main.CommandProcess += LaterTsapiHandler;
        try
        {
            bool continueVanilla = Hooks.Main.InvokeCommandProcess("happiness");
            Assert.False(continueVanilla);
            Assert.True(boulderHandled);
            Assert.False(tsapiSawUncancelled);
        }
        finally
        {
            Hooks.Main.CommandProcess -= LaterTsapiHandler;
            Hooks.Main.CommandProcess -= EarlyBoulderHandler;
        }
    }
}
