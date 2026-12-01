using Boulder.Sdk;
using Boulder.Sdk.Models;
using Boulder.Sdk.Services;
using Boulder.Storage.Repositories;

namespace Boulder.Core.Regions;

/// <summary>
/// O(1) 32x32 tile chunk-indexed spatial region engine.
/// Replaces TShock's O(N) linear region scans on every TileEdit with constant-time chunk lookups.
/// </summary>
public sealed class SpatialRegionIndex : IRegionService, IDisposable
{
    public const int ChunkShift = 5; // 32 tiles per chunk
    private static readonly IReadOnlyList<RegionModel> EmptyList = Array.Empty<RegionModel>();

    private readonly RegionRepository _repo;
    private readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);
    private readonly Dictionary<string, RegionModel> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, List<RegionModel>> _chunks = new();

    public SpatialRegionIndex(RegionRepository repo)
    {
        _repo = repo;
    }

    public async ValueTask LoadForWorldAsync(string? worldName = null, CancellationToken ct = default)
    {
        IReadOnlyList<RegionModel> regions = await _repo.GetAllAsync(worldName, ct).ConfigureAwait(false);
        _lock.EnterWriteLock();
        try
        {
            _byName.Clear();
            _chunks.Clear();
            foreach (RegionModel r in regions)
            {
                IndexRegionLocked(r);
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public IReadOnlyList<RegionModel> QueryAt(int tileX, int tileY)
    {
        long key = PackChunkKey(tileX >> ChunkShift, tileY >> ChunkShift);
        _lock.EnterReadLock();
        try
        {
            if (!_chunks.TryGetValue(key, out List<RegionModel>? bucket) || bucket.Count == 0)
            {
                return EmptyList;
            }

            List<RegionModel>? matches = null;
            for (int i = 0; i < bucket.Count; i++)
            {
                RegionModel r = bucket[i];
                if (r.Contains(tileX, tileY))
                {
                    matches ??= new List<RegionModel>(2);
                    matches.Add(r);
                }
            }

            if (matches is null)
            {
                return EmptyList;
            }

            if (matches.Count > 1)
            {
                matches.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            }

            return matches;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    public bool CanBuild(IBoulderPlayer player, int tileX, int tileY, out RegionModel? blockingRegion)
    {
        blockingRegion = null;
        if (player.HasPermission("boulder.region.bypass"))
        {
            return true;
        }

        IReadOnlyList<RegionModel> regions = QueryAt(tileX, tileY);
        if (regions.Count == 0)
        {
            return true;
        }

        // Highest priority overlapping region governs build permission
        RegionModel top = regions[0];
        if (top.CanBuild(player.AccountName, player.GroupName))
        {
            return true;
        }

        blockingRegion = top;
        return false;
    }

    public IReadOnlyList<RegionModel> GetAll()
    {
        _lock.EnterReadLock();
        try
        {
            return _byName.Values.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    public RegionModel? GetByName(string name)
    {
        _lock.EnterReadLock();
        try
        {
            return _byName.TryGetValue(name, out RegionModel? r) ? r : null;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    public async ValueTask<RegionModel> DefineAsync(
        string name,
        string worldName,
        int x1,
        int y1,
        int x2,
        int y2,
        string ownerAccount,
        int priority = 0,
        CancellationToken cancellationToken = default)
    {
        int minX = Math.Min(x1, x2);
        int maxX = Math.Max(x1, x2);
        int minY = Math.Min(y1, y2);
        int maxY = Math.Max(y1, y2);

        var draft = new RegionModel(
            0,
            name.Trim(),
            worldName,
            minX,
            minY,
            maxX,
            maxY,
            priority,
            ownerAccount,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        RegionModel saved = await _repo.UpsertAsync(draft, cancellationToken).ConfigureAwait(false);

        _lock.EnterWriteLock();
        try
        {
            if (_byName.TryGetValue(saved.Name, out RegionModel? previous))
            {
                RemoveRegionLocked(previous);
            }

            IndexRegionLocked(saved);
        }
        finally
        {
            _lock.ExitWriteLock();
        }

        return saved;
    }

    public async ValueTask<bool> DeleteAsync(string name, CancellationToken cancellationToken = default)
    {
        bool deleted = await _repo.DeleteAsync(name, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return false;
        }

        _lock.EnterWriteLock();
        try
        {
            if (_byName.TryGetValue(name, out RegionModel? existing))
            {
                RemoveRegionLocked(existing);
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }

        return true;
    }

    public async ValueTask<bool> SetFlagAsync(string regionName, string key, string value, CancellationToken cancellationToken = default)
    {
        RegionModel? existing = GetByName(regionName);
        if (existing is null)
        {
            return false;
        }

        var flags = new Dictionary<string, string>(existing.Flags, StringComparer.OrdinalIgnoreCase)
        {
            [key.Trim().ToLowerInvariant()] = value.Trim()
        };

        RegionModel updated = await _repo.UpsertAsync(existing with { Flags = flags }, cancellationToken).ConfigureAwait(false);
        ReplaceInMemory(existing, updated);
        return true;
    }

    public async ValueTask<bool> AddMemberAsync(string regionName, string accountName, CancellationToken cancellationToken = default)
    {
        RegionModel? existing = GetByName(regionName);
        if (existing is null)
        {
            return false;
        }

        var users = new HashSet<string>(existing.AllowedUsers, StringComparer.OrdinalIgnoreCase)
        {
            accountName.Trim()
        };

        RegionModel updated = await _repo.UpsertAsync(existing with { AllowedUsers = users }, cancellationToken).ConfigureAwait(false);
        ReplaceInMemory(existing, updated);
        return true;
    }

    private void ReplaceInMemory(RegionModel oldRegion, RegionModel newRegion)
    {
        _lock.EnterWriteLock();
        try
        {
            RemoveRegionLocked(oldRegion);
            IndexRegionLocked(newRegion);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private void IndexRegionLocked(RegionModel region)
    {
        _byName[region.Name] = region;

        int minCx = region.MinX >> ChunkShift;
        int maxCx = region.MaxX >> ChunkShift;
        int minCy = region.MinY >> ChunkShift;
        int maxCy = region.MaxY >> ChunkShift;

        for (int cx = minCx; cx <= maxCx; cx++)
        {
            for (int cy = minCy; cy <= maxCy; cy++)
            {
                long key = PackChunkKey(cx, cy);
                if (!_chunks.TryGetValue(key, out List<RegionModel>? bucket))
                {
                    bucket = new List<RegionModel>(2);
                    _chunks[key] = bucket;
                }

                bucket.Add(region);
            }
        }
    }

    private void RemoveRegionLocked(RegionModel region)
    {
        _byName.Remove(region.Name);

        int minCx = region.MinX >> ChunkShift;
        int maxCx = region.MaxX >> ChunkShift;
        int minCy = region.MinY >> ChunkShift;
        int maxCy = region.MaxY >> ChunkShift;

        for (int cx = minCx; cx <= maxCx; cx++)
        {
            for (int cy = minCy; cy <= maxCy; cy++)
            {
                long key = PackChunkKey(cx, cy);
                if (_chunks.TryGetValue(key, out List<RegionModel>? bucket))
                {
                    bucket.RemoveAll(r => string.Equals(r.Name, region.Name, StringComparison.OrdinalIgnoreCase));
                    if (bucket.Count == 0)
                    {
                        _chunks.Remove(key);
                    }
                }
            }
        }
    }

    private static long PackChunkKey(int cx, int cy) => ((long)cx << 32) | (uint)cy;

    public void Dispose() => _lock.Dispose();
}
