using System.Text.Json.Serialization;
using Terraria.ID;

namespace Boulder.Plugin.VeinMiner;

public sealed class ExchangeRule
{
    [JsonPropertyName("OnlyGiveItem")]
    public bool OnlyGiveItem { get; set; }

    [JsonPropertyName("MinSize")]
    public int MinSize { get; set; }

    [JsonPropertyName("TileID")]
    public int TileId { get; set; }

    [JsonPropertyName("RewardItems")]
    public Dictionary<int, int> RewardItems { get; set; } = new();
}

public sealed class VeinMinerConfig
{
    [JsonPropertyName("Enable")]
    public bool Enable { get; set; } = true;

    [JsonPropertyName("PutIntoInventory")]
    public bool PutIntoInventory { get; set; } = true;

    [JsonPropertyName("TargetTileIDs")]
    public List<int> TargetTileIds { get; set; } = CreateDefaultTargetTiles();

    [JsonPropertyName("IgnoreAboveTileIDs")]
    public List<int> IgnoreAboveTileIds { get; set; } = new();

    [JsonPropertyName("ExchangeRules")]
    public List<ExchangeRule> ExchangeRules { get; set; } = new();

    public static List<int> CreateDefaultTargetTiles() =>
    [
        TileID.Copper,
        TileID.Iron,
        TileID.Silver,
        TileID.Gold,
        TileID.Tin,
        TileID.Lead,
        TileID.Tungsten,
        TileID.Platinum,
        TileID.Meteorite,
        TileID.Demonite,
        TileID.Crimtane,
        TileID.Obsidian,
        TileID.Hellstone,
        TileID.Cobalt,
        TileID.Palladium,
        TileID.Mythril,
        TileID.Adamantite,
        TileID.Titanium,
        TileID.LunarOre,
        TileID.DesertFossil,
        TileID.ExposedGems,
        TileID.Sapphire,
        TileID.Ruby,
        TileID.Emerald,
        TileID.Topaz,
        TileID.Amethyst,
        TileID.Diamond
    ];

    internal CompiledVeinMinerConfig Compile()
    {
        var targets = new HashSet<int>(TargetTileIds ?? []);
        var ignoreAbove = new HashSet<int>(IgnoreAboveTileIds ?? []);
        IReadOnlyList<ExchangeRule> rules = ExchangeRules ?? [];
        return new CompiledVeinMinerConfig(Enable, PutIntoInventory, targets, ignoreAbove, rules);
    }
}

internal sealed record CompiledVeinMinerConfig(
    bool Enable,
    bool PutIntoInventory,
    HashSet<int> TargetTiles,
    HashSet<int> IgnoreAboveTiles,
    IReadOnlyList<ExchangeRule> ExchangeRules);
