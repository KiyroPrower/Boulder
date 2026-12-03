using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;

namespace Boulder.Plugin.CriticalHit;

public enum WeaponType
{
    Melee,
    Ranged,
    Magic,
    Explosive
}

public sealed class CritMessageGroup
{
    [JsonPropertyName("Messages")]
    public Dictionary<string, int[]> Messages { get; set; } = new(StringComparer.Ordinal);
}

public readonly record struct CompiledCritMessage(string Text, int PackedColor);

public sealed class CriticalHitConfig
{
    [JsonPropertyName("Enable")]
    public bool Enable { get; set; } = true;

    [JsonPropertyName("OnlyShowOnCrit")]
    public bool OnlyShowOnCrit { get; set; } = true;

    [JsonPropertyName("CritMessages")]
    public Dictionary<string, CritMessageGroup> CritMessages { get; set; } = CreateDefaultMessages();

    public static Dictionary<string, CritMessageGroup> CreateDefaultMessages() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            [nameof(WeaponType.Melee)] = new CritMessageGroup
            {
                Messages = new Dictionary<string, int[]>(StringComparer.Ordinal)
                {
                    ["Boom!"] = [255, 0, 0],
                    ["Plop!"] = [255, 0, 0],
                    ["Pop!"] = [255, 0, 0]
                }
            },
            [nameof(WeaponType.Explosive)] = new CritMessageGroup
            {
                Messages = new Dictionary<string, int[]>(StringComparer.Ordinal)
                {
                    ["Boom!"] = [255, 0, 0]
                }
            },
            [nameof(WeaponType.Ranged)] = new CritMessageGroup
            {
                Messages = new Dictionary<string, int[]>(StringComparer.Ordinal)
                {
                    ["Biu biu!"] = [50, 255, 10]
                }
            },
            [nameof(WeaponType.Magic)] = new CritMessageGroup
            {
                Messages = new Dictionary<string, int[]>(StringComparer.Ordinal)
                {
                    ["Whoomph!"] = [0, 200, 255],
                    ["Crackle!"] = [0, 200, 255]
                }
            }
        };

    public bool EnsureDefaults()
    {
        if (CritMessages is { Count: > 0 })
        {
            return false;
        }

        CritMessages = CreateDefaultMessages();
        return true;
    }

    public Dictionary<WeaponType, CompiledCritMessage[]> CompileLookup()
    {
        var compiled = new Dictionary<WeaponType, CompiledCritMessage[]>();
        if (CritMessages is null)
        {
            return compiled;
        }

        foreach ((string key, CritMessageGroup? group) in CritMessages)
        {
            if (!Enum.TryParse(key, ignoreCase: true, out WeaponType weaponType) ||
                group?.Messages is not { Count: > 0 })
            {
                continue;
            }

            var entries = new List<CompiledCritMessage>(group.Messages.Count);
            foreach ((string text, int[]? rgb) in group.Messages)
            {
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                entries.Add(new CompiledCritMessage(text, PackRgbColor(rgb)));
            }

            if (entries.Count > 0)
            {
                compiled[weaponType] = entries.ToArray();
            }
        }

        return compiled;
    }

    private static int PackRgbColor(int[]? rgb)
    {
        Color color = rgb is { Length: >= 3 }
            ? new Color(Math.Clamp(rgb[0], 0, 255), Math.Clamp(rgb[1], 0, 255), Math.Clamp(rgb[2], 0, 255))
            : Color.Red;
        return unchecked((int)color.PackedValue);
    }
}
