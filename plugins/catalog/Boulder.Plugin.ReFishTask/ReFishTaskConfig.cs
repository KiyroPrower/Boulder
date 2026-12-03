using System.Text.Json.Serialization;

namespace Boulder.Plugin.ReFishTask;

public sealed class ReFishTaskConfig
{
    /// <summary>
    /// When true, rolls a new progression-valid Angler quest fish after each completion.
    /// When false, keeps the current day's quest fish so players can turn in the same fish repeatedly.
    /// </summary>
    [JsonPropertyName("SwitchQuestFish")]
    public bool SwitchQuestFish { get; set; } = true;
}
