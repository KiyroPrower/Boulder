namespace Boulder.Sdk.Versioning;

/// <summary>
/// Well-known capability identifiers detected at runtime across Terraria 1.4.5.8 and 1.4.6.1.
/// </summary>
public static class EngineCapability
{
    public const string Terraria1458 = "terraria.1.4.5.8";
    public const string Terraria1461 = "terraria.1.4.6.1";
    public const string CompactTileStorage = "engine.compact-tile-storage";
    public const string DirectEngineAccess = "engine.direct-access";
    public const string GnsTransport = "net.gns-transport";
    public const string Packet163ServerInfo = "net.packet.163-server-info";
    public const string Packet165CustomServerAck = "net.packet.165-custom-server-ack";
    public const string RemoteClientIsActiveProperty = "engine.remoteclient.isactive-property";
    public const string RemoteClientIsActiveField = "engine.remoteclient.isactive-field";
    public const string MonoModRuntimeDetour = "hooking.monomod-detour";
    public const string MonoModILHook = "hooking.monomod-il";
    public const string CollectiblePluginAlc = "runtime.collectible-alc";
    public const string LegacyTShockBridge = "compat.tshock-bridge";
}

/// <summary>
/// Runtime version metadata describing the active Boulder host, Terraria engine, OTAPI build, and .NET runtime.
/// </summary>
public sealed record EngineVersionInfo(
    string BoulderVersion,
    string BoulderApiVersion,
    string TerrariaVersion,
    int TerrariaReleaseNumber,
    string OtapiVersion,
    string DotNetVersion,
    string TileStorageProvider);

/// <summary>
/// Compatibility requirements declared by a plugin via <see cref="PluginCompatibilityAttribute"/> or <c>plugin.json</c>.
/// </summary>
public sealed record PluginCompatibilityDeclaration(
    string? MinApiVersion = null,
    IReadOnlyList<string>? SupportedTerrariaVersions = null,
    IReadOnlyList<string>? RequiredCapabilities = null);

/// <summary>Result of validating a plugin's compatibility requirements against the active runtime.</summary>
public sealed record CapabilityValidationResult(
    bool IsCompatible,
    IReadOnlyList<string> MissingCapabilities,
    IReadOnlyList<string> Warnings,
    string? FailureReason = null);

/// <summary>
/// Optional attribute placed on an <see cref="IBoulderPlugin"/> class to declare Terraria version
/// and runtime capability requirements enforced prior to plugin enablement.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class PluginCompatibilityAttribute : Attribute
{
    public string? MinApiVersion { get; init; }
    public string[] SupportedTerrariaVersions { get; init; } = Array.Empty<string>();
    public string[] RequiredCapabilities { get; init; } = Array.Empty<string>();

    public PluginCompatibilityDeclaration ToDeclaration() =>
        new(MinApiVersion, SupportedTerrariaVersions, RequiredCapabilities);
}

/// <summary>
/// Exposes runtime Terraria version detection, capability queries, and plugin compatibility validation.
/// </summary>
public interface IEngineCapabilityRegistry
{
    /// <summary>Gets runtime version information for Boulder, Terraria, OTAPI, and .NET.</summary>
    EngineVersionInfo Version { get; }

    /// <summary>Gets all capabilities detected as available in the active runtime.</summary>
    IReadOnlyCollection<string> SupportedCapabilities { get; }

    /// <summary>Returns true if the specified capability identifier is available in this runtime.</summary>
    bool HasCapability(string capability);

    /// <summary>Validates a plugin's compatibility declaration against the active engine.</summary>
    CapabilityValidationResult Validate(PluginCompatibilityDeclaration declaration);
}
