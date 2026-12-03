using System.Text.Json.Serialization;
using Boulder.Sdk.Models;

namespace Boulder.Plugin.Sandstorm;

public sealed class SandstormConfig
{
    private const float MaxVanillaWindSpeed = 0.8f;
    private const float MphToWindScale = 50f;

    [JsonPropertyName("Usage")]
    public string Usage { get; set; } = "Command: /sd or /sandstorm, Permission: sandstorm.admin";

    [JsonPropertyName("CommandEnabled")]
    public bool CommandEnabled { get; set; } = true;

    [JsonPropertyName("BroadcastEnabled")]
    public bool BroadcastEnabled { get; set; } = true;

    [JsonPropertyName("BroadcastColorRGB")]
    public float[] BroadcastColorRGB { get; set; } = [255f, 234f, 115f];

    /// <summary>
    /// Target wind speed when starting a sandstorm. Supports native Terraria units [-0.8, 0.8]
    /// as well as legacy mph values (e.g. 35 -> 0.7) to prevent Terraria 1.4.6.1 UpdateWeather crashes.
    /// </summary>
    [JsonPropertyName("StartWindSpeedTarget")]
    public float StartWindSpeedTarget { get; set; } = 0.7f;

    /// <summary>
    /// Target wind speed when stopping a sandstorm. Supports native Terraria units [-0.8, 0.8]
    /// as well as legacy mph values (e.g. 20 -> 0.4).
    /// </summary>
    [JsonPropertyName("StopWindSpeedTarget")]
    public float StopWindSpeedTarget { get; set; } = 0.4f;

    public RgbaColor GetBroadcastColor()
    {
        if (BroadcastColorRGB is not { Length: >= 3 })
        {
            return new RgbaColor(255, 234, 115);
        }

        return new RgbaColor(
            ClampByte(BroadcastColorRGB[0]),
            ClampByte(BroadcastColorRGB[1]),
            ClampByte(BroadcastColorRGB[2]));
    }

    public static float NormalizeWindSpeed(float configuredValue)
    {
        if (!float.IsFinite(configuredValue))
        {
            return 0f;
        }

        float normalized = Math.Abs(configuredValue) > MaxVanillaWindSpeed
            ? configuredValue / MphToWindScale
            : configuredValue;
        return Math.Clamp(normalized, -MaxVanillaWindSpeed, MaxVanillaWindSpeed);
    }

    private static byte ClampByte(float value)
    {
        if (!float.IsFinite(value))
        {
            return 255;
        }

        return (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
    }
}
