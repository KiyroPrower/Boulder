using System.Text.Json.Serialization;

namespace Boulder.Sdk;

public enum PluginLifecycleState
{
    Discovered,
    Validated,
    DependenciesResolved,
    Loaded,
    Initialized,
    Enabled,
    Disabled,
    Unloaded,
    Failed
}

/// <summary>
/// Declarative plugin.json manifest (schema v1.0).
/// </summary>
public sealed class PluginManifest
{
    public const string CurrentApiVersion = "1.0";
    public const string Api2Version = "2.0";

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("author")]
    public string Author { get; set; } = "Unknown";

    [JsonPropertyName("entryAssembly")]
    public string EntryAssembly { get; set; } = string.Empty;

    [JsonPropertyName("entryType")]
    public string EntryType { get; set; } = string.Empty;

    [JsonPropertyName("apiVersion")]
    public string ApiVersion { get; set; } = CurrentApiVersion;

    [JsonPropertyName("dependencies")]
    public List<string> Dependencies { get; set; } = new();

    [JsonPropertyName("optionalDependencies")]
    public List<string> OptionalDependencies { get; set; } = new();

    [JsonPropertyName("conflicts")]
    public List<string> Conflicts { get; set; } = new();

    [JsonPropertyName("permissions")]
    public List<string> Permissions { get; set; } = new();

    [JsonPropertyName("loadOrder")]
    public int LoadOrder { get; set; } = 100;

    [JsonPropertyName("supportedTerrariaVersions")]
    public List<string> SupportedTerrariaVersions { get; set; } = new();

    [JsonPropertyName("requiredCapabilities")]
    public List<string> RequiredCapabilities { get; set; } = new();
}

public sealed record PluginDiagnostic(
    string Id,
    string Name,
    string Version,
    PluginLifecycleState State,
    string AssemblyPath,
    IReadOnlyList<string> Dependencies,
    int ReloadCount,
    string? ErrorMessage);
