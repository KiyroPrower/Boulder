using Boulder.Sdk.Models;

namespace Boulder.Sdk.Services;

public interface IRegionService
{
    /// <summary>
    /// O(1) spatial chunk lookup returning all regions at (tileX, tileY) ordered by descending priority.
    /// </summary>
    IReadOnlyList<RegionModel> QueryAt(int tileX, int tileY);

    bool CanBuild(IBoulderPlayer player, int tileX, int tileY, out RegionModel? blockingRegion);
    IReadOnlyList<RegionModel> GetAll();
    RegionModel? GetByName(string name);
    ValueTask<RegionModel> DefineAsync(string name, string worldName, int x1, int y1, int x2, int y2, string ownerAccount, int priority = 0, CancellationToken cancellationToken = default);
    ValueTask<bool> DeleteAsync(string name, CancellationToken cancellationToken = default);
    ValueTask<bool> SetFlagAsync(string regionName, string key, string value, CancellationToken cancellationToken = default);
    ValueTask<bool> AddMemberAsync(string regionName, string accountName, CancellationToken cancellationToken = default);
}
