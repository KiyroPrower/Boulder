using System.Text.Json.Serialization;

namespace Boulder.Plugin.Back;

public sealed class BackConfig
{
    [JsonPropertyName("CD")]
    public int CooldownSeconds { get; set; } = 20;
}
