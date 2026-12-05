using System.Text.Json.Serialization;

namespace BanNpc;

public sealed class BanNpcConfig
{
    [JsonPropertyName("BanNpcs")]
    public HashSet<int> BanNpcs { get; set; } = new();
}
