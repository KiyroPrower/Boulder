using Boulder.Core.Migration;
using Boulder.Engine.Api;
using Boulder.Engine.Otapi;
using Boulder.Sdk.Versioning;
using Xunit;

namespace Boulder.Tests;

public sealed class MotdTests
{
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
    public void EngineVersionAdapter_ReportsTerraria1461Capabilities()
    {
        var adapter = new EngineVersionAdapter("0.6.0-alpha.1", "compact");

        Assert.Equal("1.4.6.1", adapter.VersionInfo.TerrariaVersion);
        Assert.True(adapter.VersionInfo.TerrariaReleaseNumber >= 329);
        Assert.True(adapter.IsGnsSupported);
        Assert.True(adapter.HasCapability(EngineCapability.Terraria1461));
        Assert.True(adapter.HasCapability(EngineCapability.GnsTransport));
        Assert.True(adapter.HasCapability(EngineCapability.RemoteClientIsActiveProperty));
        Assert.True(adapter.HasCapability(EngineCapability.CompactTileStorage));
    }
}
