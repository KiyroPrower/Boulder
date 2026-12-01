using Boulder.Core.Regions;
using Boulder.Sdk;
using Boulder.Sdk.Models;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Xunit;

namespace Boulder.Tests;

public sealed class SpatialRegionIndexTests
{
    private sealed class FakePlayer : IBoulderPlayer
    {
        public int Index => 0;
        public string Name { get; init; } = "Tester";
        public bool IsConsole => false;
        public bool IsConnected => true;
        public bool IsAuthenticated => AccountId.HasValue;
        public long? AccountId { get; init; } = 1;
        public string? AccountName { get; init; } = "Tester";
        public string GroupName { get; private set; } = "member";
        public string IpAddress => "127.0.0.1";
        public string ClientUuid => "uuid-1";
        public int TileX => 0;
        public int TileY => 0;
        public int Health => 100;
        public int MaxHealth => 100;
        public int Mana => 20;
        public int MaxMana => 20;
        public bool IsDead => false;
        public bool BypassRegions { get; init; }

        public bool HasPermission(string permission) => BypassRegions && permission == "boulder.region.bypass";
        public void SendMessage(string message, RgbaColor? color = null) { }
        public void SetAuthentication(long accountId, string accountName, string groupName) => GroupName = groupName;
        public void SetGroup(string groupName) => GroupName = groupName;
        public void Kick(string reason) { }
        public void Heal(int amount) { }
        public void Teleport(int tileX, int tileY) { }
        public void SendRawPacket(byte[] framedPacket) { }
        public void SendNpcBuff(int npcIndex, int buffId, int durationTicks) { }
        public void SendWorldInfoOverride(bool? remixWorld = null, bool? tenthAnniversaryWorld = null) { }
        public void SyncWorldInfo() { }
        public SscCharacterSnapshot CaptureSscSnapshot() => throw new NotImplementedException();
        public void ApplySscSnapshot(SscCharacterSnapshot snapshot) { }
    }

    [Fact]
    public async Task SpatialRegionIndex_QueriesOverlappingPrioritiesAndPermissionsInO1()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"boulder_reg_{Guid.NewGuid():N}.db");
        try
        {
            await using var db = new BoulderDatabase(dbPath);
            await db.InitializeSchemaAsync();
            using var index = new SpatialRegionIndex(new RegionRepository(db));

            // Spawn covers [100..200, 100..200] priority 10, owned by "Admin"
            await index.DefineAsync("spawn", "MainWorld", 100, 100, 200, 200, "Admin", priority: 10);
            // Inside spawn, a public arena [120..150, 120..150] has higher priority 50 owned by "Builder"
            await index.DefineAsync("arena", "MainWorld", 120, 120, 150, 150, "Builder", priority: 50);

            var hits = index.QueryAt(130, 130);
            Assert.Equal(2, hits.Count);
            Assert.Equal("arena", hits[0].Name); // Higher priority first
            Assert.Equal("spawn", hits[1].Name);

            var outsider = new FakePlayer { AccountName = "RandomUser" };
            var builder = new FakePlayer { AccountName = "Builder" };
            var adminBypass = new FakePlayer { AccountName = "RandomAdmin", BypassRegions = true };

            Assert.False(index.CanBuild(outsider, 130, 130, out RegionModel? blocked));
            Assert.Equal("arena", blocked?.Name);

            Assert.True(index.CanBuild(builder, 130, 130, out _));
            Assert.False(index.CanBuild(builder, 110, 110, out RegionModel? spawnBlocked));
            Assert.Equal("spawn", spawnBlocked?.Name);

            Assert.True(index.CanBuild(adminBypass, 110, 110, out _));
            Assert.True(index.CanBuild(outsider, 500, 500, out _)); // Outside any region

            // Allow outsider in arena
            Assert.True(await index.AddMemberAsync("arena", "RandomUser"));
            Assert.True(index.CanBuild(outsider, 130, 130, out _));

            // Delete arena -> spawn takes over at (130, 130)
            Assert.True(await index.DeleteAsync("arena"));
            Assert.Single(index.QueryAt(130, 130));
            Assert.False(index.CanBuild(outsider, 130, 130, out _));
        }
        finally
        {
            foreach (string f in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
            {
                try { if (File.Exists(f)) File.Delete(f); } catch { }
            }
        }
    }
}
