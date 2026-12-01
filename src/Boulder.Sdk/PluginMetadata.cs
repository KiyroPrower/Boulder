namespace Boulder.Sdk;

public sealed record PluginMetadata(
    string Id,
    string Name,
    Version Version,
    string Author,
    string Description = "",
    IReadOnlyList<string>? Dependencies = null);

public sealed record LegacyPluginInfo(
    string Name,
    string Version,
    string Author,
    string Description,
    bool Enabled);
