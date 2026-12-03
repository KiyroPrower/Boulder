using System.Text.Json.Serialization;

namespace Boulder.Plugin.EssentialsPlus;

public sealed class EssentialsPlusConfig
{
    [JsonPropertyName("Disabled Commands in Pvp")]
    public List<string> DisabledCommandsInPvp { get; set; } = ["eback"];

    [JsonPropertyName("MuteCheckIP")]
    public bool MuteCheckIp { get; set; } = true;

    [JsonPropertyName("Back Position History")]
    public int BackPositionHistory { get; set; } = 10;

    public void EnsureDefaults()
    {
        DisabledCommandsInPvp ??= ["eback"];
        if (BackPositionHistory <= 0)
        {
            BackPositionHistory = 10;
        }
    }
}
