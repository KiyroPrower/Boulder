namespace Boulder.Sdk.Services;

public interface IPermissionService
{
    bool HasPermission(string groupName, string permission);
    IReadOnlyList<string> GetGroupNames();
    ValueTask ReloadAsync(CancellationToken cancellationToken = default);
}
