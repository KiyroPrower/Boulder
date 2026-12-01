namespace Boulder.Sdk.Models;

public sealed record RegionModel(
    long Id,
    string Name,
    string WorldName,
    int MinX,
    int MinY,
    int MaxX,
    int MaxY,
    int Priority,
    string OwnerAccount,
    IReadOnlySet<string> AllowedUsers,
    IReadOnlySet<string> AllowedGroups,
    IReadOnlyDictionary<string, string> Flags)
{
    public bool Contains(int tileX, int tileY) =>
        tileX >= MinX && tileX <= MaxX && tileY >= MinY && tileY <= MaxY;

    public bool GetBoolFlag(string key, bool defaultValue = false) =>
        Flags.TryGetValue(key, out string? raw) && bool.TryParse(raw, out bool val)
            ? val
            : defaultValue;

    public bool CanBuild(string? accountName, string groupName)
    {
        if (GetBoolFlag("allow-all-build", false))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(accountName))
        {
            if (string.Equals(OwnerAccount, accountName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (AllowedUsers.Contains(accountName))
            {
                return true;
            }
        }

        return !string.IsNullOrEmpty(groupName) && AllowedGroups.Contains(groupName);
    }
}
