using System.Text.Json.Serialization;

namespace Boulder.Plugin.PlayerSpeed;

public sealed class BossTierConfig
{
    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("Speed")]
    public float Speed { get; set; }

    [JsonPropertyName("Height")]
    public float Height { get; set; }

    [JsonPropertyName("Count")]
    public int Count { get; set; } = 5;

    [JsonPropertyName("CoolTime")]
    public int CoolTime { get; set; } = 25;

    [JsonPropertyName("NPCID")]
    public int[] NpcIds { get; set; } = Array.Empty<int>();
}

public sealed class PlayerSpeedConfig
{
    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("Count")]
    public int Count { get; set; } = 5;

    [JsonPropertyName("Range")]
    public double Range { get; set; } = 2000.0;

    [JsonPropertyName("CoolTime")]
    public int CoolTime { get; set; } = 25;

    [JsonPropertyName("Speed")]
    public float Speed { get; set; } = 20.0f;

    [JsonPropertyName("Height")]
    public float Height { get; set; } = 5.0f;

    [JsonPropertyName("Mess")]
    public bool Mess { get; set; } = true;

    [JsonPropertyName("Dash")]
    public bool Dash { get; set; } = true;

    [JsonPropertyName("DashMultiple")]
    public float DashMultiple { get; set; } = 1.5f;

    [JsonPropertyName("Jump")]
    public bool Jump { get; set; } = true;

    [JsonPropertyName("JumpMultiple")]
    public float JumpMultiple { get; set; } = 5.0f;

    [JsonPropertyName("JumpHasArmorItem")]
    public List<int> JumpHasArmorItem { get; set; } = [5107, 4989];

    [JsonPropertyName("KilledBoss")]
    public bool KilledBoss { get; set; } = true;

    [JsonPropertyName("BossList")]
    public List<BossTierConfig> BossList { get; set; } = CreateDefaultBossList();

    public static List<BossTierConfig> CreateDefaultBossList() =>
    [
        new() { Name = string.Empty, Enabled = false, Count = 1, CoolTime = 60, Speed = 20.0f, Height = 2.5f, NpcIds = [4, 50] },
        new() { Name = string.Empty, Enabled = false, Count = 2, CoolTime = 45, Speed = 25.0f, Height = 5.0f, NpcIds = [13, 266] },
        new() { Name = string.Empty, Enabled = false, Count = 3, CoolTime = 30, Speed = 30.0f, Height = 10.0f, NpcIds = [113] },
        new() { Name = string.Empty, Enabled = false, Count = 4, CoolTime = 15, Speed = 40.0f, Height = 15.0f, NpcIds = [125, 126, 127, 134] }
    ];

    public void EnsureDefaults()
    {
        JumpHasArmorItem ??= [5107, 4989];
        BossList ??= CreateDefaultBossList();
        foreach (BossTierConfig tier in BossList)
        {
            tier.Name ??= string.Empty;
            tier.NpcIds ??= Array.Empty<int>();
        }
    }

    public BossTierConfig? GetMaxUnlockedTier()
    {
        if (BossList is null || BossList.Count == 0)
        {
            return null;
        }

        BossTierConfig? best = null;
        foreach (BossTierConfig tier in BossList)
        {
            if (!tier.Enabled)
            {
                continue;
            }

            if (best is null ||
                tier.Speed > best.Speed ||
                tier.Height > best.Height ||
                tier.Count > best.Count ||
                tier.CoolTime < best.CoolTime)
            {
                best = tier;
            }
        }

        return best;
    }
}
