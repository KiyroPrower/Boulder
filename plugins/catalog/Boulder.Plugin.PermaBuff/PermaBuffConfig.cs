using System.Text.Json.Serialization;

namespace Boulder.Plugin.PermaBuff;

public sealed class PermaBuffConfig
{
    public const double DefaultRefreshIntervalSeconds = 5.0;

    [JsonPropertyName("RestrictedBuffs")]
    public HashSet<int> RestrictedBuffs { get; set; } = new();

    [JsonPropertyName("RefreshIntervalSeconds")]
    public double RefreshIntervalSeconds { get; set; } = DefaultRefreshIntervalSeconds;

    public bool Normalize()
    {
        bool changed = false;
        if (RestrictedBuffs is null)
        {
            RestrictedBuffs = new HashSet<int>();
            changed = true;
        }

        if (double.IsNaN(RefreshIntervalSeconds) || double.IsInfinity(RefreshIntervalSeconds) || RefreshIntervalSeconds <= 0)
        {
            RefreshIntervalSeconds = DefaultRefreshIntervalSeconds;
            changed = true;
        }

        return changed;
    }
}
