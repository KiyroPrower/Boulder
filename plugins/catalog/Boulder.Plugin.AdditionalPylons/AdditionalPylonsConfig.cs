using System.Text.Json.Serialization;

namespace Boulder.Plugin.AdditionalPylons;

public sealed class AdditionalPylonsConfig
{
    [JsonPropertyName("MaxJunglePylons")]
    public int MaxJunglePylons { get; set; } = 2;

    [JsonPropertyName("MaxForestPylons")]
    public int MaxForestPylons { get; set; } = 2;

    [JsonPropertyName("MaxHallowPylons")]
    public int MaxHallowPylons { get; set; } = 2;

    [JsonPropertyName("MaxCavernPylons")]
    public int MaxCavernPylons { get; set; } = 2;

    [JsonPropertyName("MaxOceanPylons")]
    public int MaxOceanPylons { get; set; } = 2;

    [JsonPropertyName("MaxDesertPylons")]
    public int MaxDesertPylons { get; set; } = 2;

    [JsonPropertyName("MaxSnowPylons")]
    public int MaxSnowPylons { get; set; } = 2;

    [JsonPropertyName("MaxMushroomPylons")]
    public int MaxMushroomPylons { get; set; } = 2;

    [JsonPropertyName("MaxUniversalPylons")]
    public int MaxUniversalPylons { get; set; } = 2;

    [JsonPropertyName("MaxUnderworldPylons")]
    public int MaxUnderworldPylons { get; set; } = 2;

    [JsonPropertyName("MaxShimmerPylons")]
    public int MaxShimmerPylons { get; set; } = 2;

    [JsonPropertyName("NoTownEnvironment")]
    public bool NoTownEnvironment { get; set; }

    [JsonPropertyName("TeleportFromAnywhere")]
    public bool TeleportFromAnywhere { get; set; }
}
