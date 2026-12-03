using System.Text.Json.Serialization;

namespace Boulder.Plugin.HerbBloom;

public sealed class HerbBloomConfig
{
    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("BloomIgnoreConditions")]
    public bool BloomIgnoreConditions { get; set; } = true;

    [JsonPropertyName("PreventUnbloom")]
    public bool PreventUnbloom { get; set; } = true;

    [JsonPropertyName("BloomImmatureHerbs")]
    public bool BloomImmatureHerbs { get; set; }

    [JsonPropertyName("GrowthSpeedMultiplier")]
    public double GrowthSpeedMultiplier { get; set; }

    [JsonPropertyName("BaseGrowthChancePerScan")]
    public double BaseGrowthChancePerScan { get; set; } = 0.2;

    [JsonPropertyName("ScanIntervalSeconds")]
    public double ScanIntervalSeconds { get; set; } = 10.0;

    [JsonPropertyName("PlayerScanRadiusTiles")]
    public int PlayerScanRadiusTiles { get; set; } = 160;

    [JsonPropertyName("WorldSweepColumnsPerCycle")]
    public int WorldSweepColumnsPerCycle { get; set; } = 600;

    [JsonPropertyName("MaxTileSquaresPerTick")]
    public int MaxTileSquaresPerTick { get; set; } = 1500;

    [JsonPropertyName("VerboseLog")]
    public bool VerboseLog { get; set; }

    public void Sanitize()
    {
        GrowthSpeedMultiplier = Math.Clamp(GrowthSpeedMultiplier, 0.0, 1000.0);
        BaseGrowthChancePerScan = Math.Clamp(BaseGrowthChancePerScan, 0.0, 1.0);
        ScanIntervalSeconds = Math.Clamp(ScanIntervalSeconds, 1.0, 3600.0);
        PlayerScanRadiusTiles = Math.Clamp(PlayerScanRadiusTiles, 16, 1024);
        WorldSweepColumnsPerCycle = Math.Clamp(WorldSweepColumnsPerCycle, 10, 100000);
        MaxTileSquaresPerTick = Math.Clamp(MaxTileSquaresPerTick, 1, 20000);
    }

    public double EffectiveGrowthChancePerScan() =>
        Math.Clamp(BaseGrowthChancePerScan * Math.Max(0.0, GrowthSpeedMultiplier), 0.0, 1.0);
}
