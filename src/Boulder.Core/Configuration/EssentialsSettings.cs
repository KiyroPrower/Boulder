using System.Text.Json.Serialization;

namespace Boulder.Core.Configuration;

/// <summary>
/// Extra built-in Essentials settings stored in boulder.json under "Essentials".
/// </summary>
public sealed class EssentialsSettings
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
