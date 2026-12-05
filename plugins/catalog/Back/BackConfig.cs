using System.Text.Json.Serialization;

namespace Back;

public sealed class BackConfig
{
    [JsonPropertyName("CD")]
    public int CooldownSeconds { get; set; } = 20;
}
