using System.Text.Json.Serialization;

namespace Boulder.Plugin.BridgeBuilder;

public sealed class BridgeBuilderConfig
{
    [JsonPropertyName("TilesID")]
    public int[] AllowedTileIds { get; set; } = [19, 380, 427, 435, 436, 437, 438, 439];

    [JsonPropertyName("WallsID")]
    public int[] AllowedWallIds { get; set; } = [];

    [JsonPropertyName("MaxTile")]
    public int MaxPlaceLength { get; set; } = 256;
}
