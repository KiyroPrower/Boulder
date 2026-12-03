using System.Text.Json.Serialization;
using Terraria.ID;

namespace Boulder.Plugin.BottleRefund;

public sealed class BottleRefundConfig
{
    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("RefundChance")]
    public double RefundChance { get; set; } = 1.0;

    [JsonPropertyName("RefundCountPerDrink")]
    public int RefundCountPerDrink { get; set; } = 1;

    [JsonPropertyName("RefundItemId")]
    public int RefundItemId { get; set; } = ItemID.Bottle;

    [JsonPropertyName("SettlementDelaySeconds")]
    public double SettlementDelaySeconds { get; set; } = 8.0;

    [JsonPropertyName("Blacklist")]
    public List<int> Blacklist { get; set; } = [];

    [JsonPropertyName("LedgerLimit")]
    public int LedgerLimit { get; set; } = 300;

    [JsonPropertyName("VerboseLog")]
    public bool VerboseLog { get; set; }

    public bool Sanitize()
    {
        bool changed = false;

        double clampedChance = double.IsFinite(RefundChance) ? Math.Clamp(RefundChance, 0.0, 1.0) : 1.0;
        if (clampedChance != RefundChance)
        {
            RefundChance = clampedChance;
            changed = true;
        }

        int clampedCount = Math.Clamp(RefundCountPerDrink, 0, 999);
        if (clampedCount != RefundCountPerDrink)
        {
            RefundCountPerDrink = clampedCount;
            changed = true;
        }

        int clampedItemId = Math.Clamp(RefundItemId, 1, 10000);
        if (clampedItemId != RefundItemId)
        {
            RefundItemId = clampedItemId;
            changed = true;
        }

        double clampedDelay = double.IsFinite(SettlementDelaySeconds)
            ? Math.Clamp(SettlementDelaySeconds, 1.0, 300.0)
            : 8.0;
        if (clampedDelay != SettlementDelaySeconds)
        {
            SettlementDelaySeconds = clampedDelay;
            changed = true;
        }

        int clampedLimit = Math.Clamp(LedgerLimit, 10, 100000);
        if (clampedLimit != LedgerLimit)
        {
            LedgerLimit = clampedLimit;
            changed = true;
        }

        if (Blacklist is null)
        {
            Blacklist = [];
            changed = true;
        }
        else if (Blacklist.RemoveAll(id => id <= 0) > 0)
        {
            changed = true;
        }

        return changed;
    }
}
