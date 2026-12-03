using System.Text.Json.Serialization;

namespace Boulder.Plugin.AutoTeam;

public sealed class AutoTeamConfig
{
    [JsonPropertyName("Enable")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("GroupTeam")]
    public Dictionary<string, string> GroupTeam { get; set; } = CreateDefaultGroupMap();

    public bool TryGetTeamName(string groupName, out string teamName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
        {
            teamName = string.Empty;
            return false;
        }

        if (GroupTeam.TryGetValue(groupName, out string? exact) && !string.IsNullOrWhiteSpace(exact))
        {
            teamName = exact;
            return true;
        }

        foreach (KeyValuePair<string, string> pair in GroupTeam)
        {
            if (string.Equals(pair.Key, groupName, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(pair.Value))
            {
                teamName = pair.Value;
                return true;
            }
        }

        teamName = string.Empty;
        return false;
    }

    private static Dictionary<string, string> CreateDefaultGroupMap() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["guest"] = "pink",
        ["default"] = "blue",
        ["owner"] = "red",
        ["admin"] = "green",
        ["vip"] = "none"
    };
}
