using System.Text.Json.Serialization;

namespace DailyMerchant;

public sealed class DailyMerchantConfig
{
    [JsonPropertyName("EnableDailyTravellingMerchant")]
    public bool TravellingMerchantEnabled { get; set; } = true;

    [JsonPropertyName("EnableDailySkeletonMerchant")]
    public bool SkeletonMerchantEnabled { get; set; } = true;
}
