using Boulder.Sdk;
using Boulder.Sdk.Threading;
using Terraria;

namespace Boulder.Engine.Otapi;

/// <summary>
/// Immutable engine snapshots. The cached world and player snapshots are rebuilt on the main thread every
/// <see cref="RefreshTicks"/> ticks, and only after somebody has asked for them.
/// </summary>
public sealed class OtapiSnapshotProvider : IStateSnapshotProvider
{
    private const int RefreshTicks = 6;

    private readonly Func<IReadOnlyList<IBoulderPlayer>> _players;
    private readonly Func<IGameThreadDispatcher?> _dispatcher;
    private volatile WorldStateSnapshot _world = new(string.Empty, 0, 0, false, false, 0, false, false, false, 0, 0, 0, default);
    private volatile IReadOnlyList<PlayerStateSnapshot> _playerCache = Array.Empty<PlayerStateSnapshot>();
    private volatile bool _requested;
    private volatile bool _hasData;

    public OtapiSnapshotProvider(Func<IReadOnlyList<IBoulderPlayer>> players, Func<IGameThreadDispatcher?> dispatcher)
    {
        _players = players;
        _dispatcher = dispatcher;
    }

    /// <summary>Until the first refresh after the first call, returns an empty snapshot (CapturedAtUtc == default).</summary>
    public WorldStateSnapshot GetWorldSnapshot()
    {
        _requested = true;
        return _world;
    }

    public IReadOnlyList<PlayerStateSnapshot> GetPlayerSnapshots()
    {
        _requested = true;
        return _playerCache;
    }

    internal void OnTick(long tick)
    {
        if (_requested && (!_hasData || tick % RefreshTicks == 0))
        {
            _world = CaptureWorld();
            _playerCache = CapturePlayers();
            _hasData = true;
        }
    }

    public Task<ServerStateSnapshot> CaptureFullSnapshotAsync(CancellationToken cancellationToken = default)
    {
        IGameThreadDispatcher dispatcher = _dispatcher()
            ?? throw new InvalidOperationException("No game thread dispatcher is available.");
        return dispatcher.InvokeOnMainThreadAsync(CaptureFull, cancellationToken);
    }

    private ServerStateSnapshot CaptureFull()
    {
        var npcs = new List<NpcStateSnapshot>();
        for (int i = 0; i < Main.maxNPCs; i++)
        {
            if (Main.npc[i] is { active: true } n)
            {
                npcs.Add(new NpcStateSnapshot(i, n.type, n.FullName, n.boss, n.townNPC, n.friendly, n.life, n.lifeMax,
                    n.damage, n.defense, n.position.X, n.position.Y, n.velocity.X, n.velocity.Y, n.target));
            }
        }

        var projectiles = new List<ProjectileStateSnapshot>();
        for (int i = 0; i < Main.maxProjectiles; i++)
        {
            if (Main.projectile[i] is { active: true } p)
            {
                projectiles.Add(new ProjectileStateSnapshot(i, p.type, p.owner, p.hostile, p.damage,
                    p.position.X, p.position.Y, p.velocity.X, p.velocity.Y));
            }
        }

        var items = new List<WorldItemSnapshot>();
        for (int i = 0; i < Main.maxItems; i++)
        {
            if (Main.item[i] is { IsAir: false } item)
            {
                items.Add(new WorldItemSnapshot(i, item.type, item.inner.Name, item.stack, (byte)item.prefix,
                    item.position.X, item.position.Y));
            }
        }

        return new ServerStateSnapshot(CaptureWorld(), CapturePlayers(), npcs, projectiles, items, DateTimeOffset.UtcNow);
    }

    private static WorldStateSnapshot CaptureWorld() => new(Main.worldName ?? string.Empty, Main.maxTilesX,
        Main.maxTilesY, Main.hardMode, Main.dayTime, Main.time, Main.raining, Main.bloodMoon, Main.eclipse,
        Main.invasionType, Main.spawnTileX, Main.spawnTileY, DateTimeOffset.UtcNow);

    private PlayerStateSnapshot[] CapturePlayers() =>
        _players().Select(p => new PlayerStateSnapshot(p.Index, p.Name, p.IsConnected, p.IsAuthenticated, p.GroupName,
            p.PositionX, p.PositionY, p.VelocityX, p.VelocityY, p.Health, p.MaxHealth, p.Mana, p.MaxMana, p.IsDead,
            p.IsPvpEnabled, p.Team)).ToArray();
}
