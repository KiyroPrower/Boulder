using System.Text.Json.Serialization;

namespace Boulder.Plugin.GhostView;

public sealed class GhostViewConfig
{
    public const int DefaultRespawnSeconds = 5;
    public const int DefaultRespawnBossSeconds = 20;
    public const float DefaultBossCheckDistanceTiles = 250f;

    [JsonPropertyName("RespawnSeconds")]
    public int RespawnSeconds { get; set; } = DefaultRespawnSeconds;

    [JsonPropertyName("RespawnBossSeconds")]
    public int RespawnBossSeconds { get; set; } = DefaultRespawnBossSeconds;

    [JsonPropertyName("BossCheckDistanceTiles")]
    public float BossCheckDistanceTiles { get; set; } = DefaultBossCheckDistanceTiles;

    public bool Sanitize()
    {
        bool changed = false;

        if (RespawnSeconds <= 0)
        {
            RespawnSeconds = DefaultRespawnSeconds;
            changed = true;
        }

        if (RespawnBossSeconds <= 0)
        {
            RespawnBossSeconds = DefaultRespawnBossSeconds;
            changed = true;
        }

        if (!float.IsFinite(BossCheckDistanceTiles) || BossCheckDistanceTiles <= 0f)
        {
            BossCheckDistanceTiles = DefaultBossCheckDistanceTiles;
            changed = true;
        }

        return changed;
    }
}
