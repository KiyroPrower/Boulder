using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;

namespace Boulder.Plugin.ItemDecoration;

public sealed class ColorSetting
{
    public int R { get; set; }
    public int G { get; set; }
    public int B { get; set; }

    public ColorSetting()
    {
    }

    public ColorSetting(int r, int g, int b)
    {
        R = r;
        G = g;
        B = b;
    }

    public Color ToXnaColor() => new(
        Math.Clamp(R, 0, 255),
        Math.Clamp(G, 0, 255),
        Math.Clamp(B, 0, 255));

    public int ToPackedColor() => unchecked((int)ToXnaColor().PackedValue);

    public string ToHex()
    {
        int r = Math.Clamp(R, 0, 255);
        int g = Math.Clamp(G, 0, 255);
        int b = Math.Clamp(B, 0, 255);
        return $"{r:X2}{g:X2}{b:X2}";
    }
}

public sealed class ItemAboveHeadSettings
{
    [JsonPropertyName("ItemAboveHead")]
    public bool ItemAboveHead { get; set; } = true;
}

public sealed class ItemChatSettings
{
    [JsonPropertyName("itemColor")]
    public ColorSetting ItemColor { get; set; } = new(255, 255, 255);

    [JsonPropertyName("damageColor")]
    public ColorSetting DamageColor { get; set; } = new(0, 255, 255);

    [JsonPropertyName("showName")]
    public bool ShowName { get; set; }

    [JsonPropertyName("showDamage")]
    public bool ShowDamage { get; set; }
}

public sealed class ItemTextSettings
{
    [JsonPropertyName("damageText")]
    public string DamageText { get; set; } = "Damage";

    [JsonPropertyName("defaultColor")]
    public ColorSetting DefaultColor { get; set; } = new(255, 255, 255);

    [JsonPropertyName("rarityColors")]
    public Dictionary<int, ColorSetting> RarityColors { get; set; } = CreateDefaultRarityColors();

    [JsonPropertyName("showName")]
    public bool ShowName { get; set; }

    [JsonPropertyName("showDamage")]
    public bool ShowDamage { get; set; }

    public static Dictionary<int, ColorSetting> CreateDefaultRarityColors() => new()
    {
        [-1] = new(169, 169, 169),
        [0] = new(255, 255, 255),
        [1] = new(0, 128, 0),
        [2] = new(0, 112, 221),
        [3] = new(128, 0, 128),
        [4] = new(255, 128, 0),
        [5] = new(255, 0, 0),
        [6] = new(255, 215, 0),
        [7] = new(255, 105, 180),
        [8] = new(255, 215, 0),
        [9] = new(0, 255, 255),
        [10] = new(255, 105, 180),
        [11] = new(75, 0, 130)
    };
}

public sealed class ItemDecorationConfig
{
    [JsonPropertyName("ItemAboveHead")]
    public ItemAboveHeadSettings ItemAboveHead { get; set; } = new();

    [JsonPropertyName("itemChat")]
    public ItemChatSettings ItemChat { get; set; } = new();

    [JsonPropertyName("itemText")]
    public ItemTextSettings ItemText { get; set; } = new();

    public void EnsureDefaults()
    {
        ItemAboveHead ??= new ItemAboveHeadSettings();
        ItemChat ??= new ItemChatSettings();
        ItemChat.ItemColor ??= new ColorSetting(255, 255, 255);
        ItemChat.DamageColor ??= new ColorSetting(0, 255, 255);

        ItemText ??= new ItemTextSettings();
        ItemText.DamageText = string.IsNullOrEmpty(ItemText.DamageText) ? "Damage" : ItemText.DamageText;
        ItemText.DefaultColor ??= new ColorSetting(255, 255, 255);
        if (ItemText.RarityColors is null || ItemText.RarityColors.Count == 0)
        {
            ItemText.RarityColors = ItemTextSettings.CreateDefaultRarityColors();
        }
    }
}
