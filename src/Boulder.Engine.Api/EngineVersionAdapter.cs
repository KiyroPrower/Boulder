using System.Reflection;
using Boulder.Sdk.Versioning;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Net.Sockets;

namespace Boulder.Engine.Api;

/// <summary>
/// Runtime Terraria version detector and dual-target capability adapter supporting both
/// Terraria 1.4.5.8 (OTAPI 3.3.14, release 326) and Terraria 1.4.6.1 (OTAPI 3.3.15, release 329).
/// </summary>
public sealed class EngineVersionAdapter : IEngineVersionAdapter, IEngineCapabilityRegistry
{
    private static readonly FieldInfo? UseGnsField =
        typeof(Netplay).GetField("UseGNS", BindingFlags.Public | BindingFlags.Static);

    private static readonly PropertyInfo? RemoteClientIsActiveProp =
        typeof(RemoteClient).GetProperty("IsActive", BindingFlags.Public | BindingFlags.Instance);
    private static readonly FieldInfo? RemoteClientIsActiveField =
        typeof(RemoteClient).GetField("IsActive", BindingFlags.Public | BindingFlags.Instance);

    private static readonly PropertyInfo? RemoteClientSocketProp =
        typeof(RemoteClient).GetProperty("Socket", BindingFlags.Public | BindingFlags.Instance);
    private static readonly FieldInfo? RemoteClientSocketField =
        typeof(RemoteClient).GetField("Socket", BindingFlags.Public | BindingFlags.Instance);

    private static readonly MethodInfo? SendPlayerHurtMethod =
        typeof(NetMessage).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "SendPlayerHurt");

    private readonly HashSet<string> _capabilities;

    public EngineVersionAdapter(
        string boulderVersion,
        string tileStorageProvider,
        bool hasLegacyBridge,
        bool hasMonoModHooking = true)
    {
        int release = DetectTerrariaRelease();
        string terrariaVersion = DetectTerrariaVersion(release);
        string otapiVersion = typeof(Terraria.Program).Assembly.GetName().Version?.ToString() ?? "unknown";

        VersionInfo = new EngineVersionInfo(
            boulderVersion,
            "2.0",
            terrariaVersion,
            release,
            otapiVersion,
            Environment.Version.ToString(),
            tileStorageProvider);

        _capabilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            EngineCapability.DirectEngineAccess,
            EngineCapability.CollectiblePluginAlc
        };

        if (release >= 329 || terrariaVersion.StartsWith("1.4.6", StringComparison.Ordinal))
        {
            _capabilities.Add(EngineCapability.Terraria1461);
        }
        else
        {
            _capabilities.Add(EngineCapability.Terraria1458);
        }

        if (string.Equals(tileStorageProvider, "compact", StringComparison.OrdinalIgnoreCase))
        {
            _capabilities.Add(EngineCapability.CompactTileStorage);
        }

        if (UseGnsField is not null)
        {
            _capabilities.Add(EngineCapability.GnsTransport);
        }

        if (typeof(MessageID).GetField("ServerInfo", BindingFlags.Public | BindingFlags.Static) is not null)
        {
            _capabilities.Add(EngineCapability.Packet163ServerInfo);
        }

        if (typeof(MessageID).GetField("CustomServerAck", BindingFlags.Public | BindingFlags.Static) is not null)
        {
            _capabilities.Add(EngineCapability.Packet165CustomServerAck);
        }

        if (RemoteClientIsActiveProp is not null)
        {
            _capabilities.Add(EngineCapability.RemoteClientIsActiveProperty);
        }
        else if (RemoteClientIsActiveField is not null)
        {
            _capabilities.Add(EngineCapability.RemoteClientIsActiveField);
        }

        if (hasMonoModHooking)
        {
            _capabilities.Add(EngineCapability.MonoModRuntimeDetour);
            _capabilities.Add(EngineCapability.MonoModILHook);
        }

        if (hasLegacyBridge)
        {
            _capabilities.Add(EngineCapability.LegacyTShockBridge);
        }
    }

    public EngineVersionInfo VersionInfo { get; }
    public EngineVersionInfo Version => VersionInfo;
    public IReadOnlyCollection<string> SupportedCapabilities => _capabilities;
    public bool IsGnsSupported => UseGnsField is not null;
    public bool IsGnsEnabled => UseGnsField is not null && UseGnsField.GetValue(null) is true;

    public bool HasCapability(string capability) =>
        !string.IsNullOrWhiteSpace(capability) && _capabilities.Contains(capability);

    public CapabilityValidationResult Validate(PluginCompatibilityDeclaration declaration)
    {
        var missing = new List<string>();
        var warnings = new List<string>();

        if (!string.IsNullOrWhiteSpace(declaration.MinApiVersion))
        {
            if (TryParseVersion(declaration.MinApiVersion, out Version? requiredApi) &&
                TryParseVersion(VersionInfo.BoulderApiVersion, out Version? hostApi) &&
                requiredApi > hostApi)
            {
                return new CapabilityValidationResult(
                    false,
                    missing,
                    warnings,
                    $"Plugin requires Boulder API >= {declaration.MinApiVersion}, host runs {VersionInfo.BoulderApiVersion}.");
            }
        }

        if (declaration.SupportedTerrariaVersions is { Count: > 0 })
        {
            bool matched = declaration.SupportedTerrariaVersions.Any(v =>
                string.Equals(v, "*", StringComparison.Ordinal) ||
                VersionInfo.TerrariaVersion.StartsWith(v, StringComparison.OrdinalIgnoreCase));

            if (!matched)
            {
                return new CapabilityValidationResult(
                    false,
                    missing,
                    warnings,
                    $"Plugin supports Terraria [{string.Join(", ", declaration.SupportedTerrariaVersions)}], host runs {VersionInfo.TerrariaVersion} (release {VersionInfo.TerrariaReleaseNumber}).");
            }
        }

        if (declaration.RequiredCapabilities is { Count: > 0 })
        {
            foreach (string cap in declaration.RequiredCapabilities)
            {
                if (!HasCapability(cap))
                {
                    missing.Add(cap);
                }
            }
        }

        if (missing.Count > 0)
        {
            return new CapabilityValidationResult(
                false,
                missing,
                warnings,
                $"Missing required runtime capabilities: {string.Join(", ", missing)}.");
        }

        return new CapabilityValidationResult(true, missing, warnings);
    }

    public bool IsRemoteClientActive(RemoteClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (RemoteClientIsActiveProp is not null)
        {
            return RemoteClientIsActiveProp.GetValue(client) is true;
        }

        if (RemoteClientIsActiveField is not null)
        {
            return RemoteClientIsActiveField.GetValue(client) is true;
        }

        return false;
    }

    public ISocket? GetRemoteClientSocket(RemoteClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (RemoteClientSocketProp is not null)
        {
            return RemoteClientSocketProp.GetValue(client) as ISocket;
        }

        if (RemoteClientSocketField is not null)
        {
            return RemoteClientSocketField.GetValue(client) as ISocket;
        }

        return null;
    }

    public int SpawnProjectile(
        IEntitySource? source,
        float x,
        float y,
        float vx,
        float vy,
        int type,
        int damage,
        float knockBack,
        int owner = 255,
        float ai0 = 0f,
        float ai1 = 0f,
        float ai2 = 0f)
    {
        return Projectile.NewProjectile(
            source ?? new EntitySource_WorldEvent(),
            x,
            y,
            vx,
            vy,
            type,
            damage,
            knockBack,
            owner,
            ai0,
            ai1,
            ai2);
    }

    public int SpawnItem(
        IEntitySource? source,
        int x,
        int y,
        int width,
        int height,
        int type,
        int stack = 1,
        bool noBroadcast = false,
        int prefix = 0)
    {
        return Item.NewItem(
            source ?? new EntitySource_WorldEvent(),
            x,
            y,
            width,
            height,
            type,
            stack,
            noBroadcast,
            prefix);
    }

    public void SendPlayerHurt(
        int playerIndex,
        PlayerDeathReason reason,
        int damage,
        int direction,
        bool critical,
        bool pvp,
        int cooldownCounter,
        int remoteClient = -1,
        int ignoreClient = -1)
    {
        if (SendPlayerHurtMethod is null)
        {
            return;
        }

        ParameterInfo[] ps = SendPlayerHurtMethod.GetParameters();
        if (ps.Length == 10)
        {
            // Terraria 1.4.6.1 (OTAPI 3.3.15) adds extra bool parameter before remoteClient/ignoreClient
            SendPlayerHurtMethod.Invoke(null, new object?[]
            {
                playerIndex, reason, damage, direction, critical, pvp, cooldownCounter, false, remoteClient, ignoreClient
            });
        }
        else if (ps.Length == 9)
        {
            // Terraria 1.4.5.8 (OTAPI 3.3.14)
            SendPlayerHurtMethod.Invoke(null, new object?[]
            {
                playerIndex, reason, damage, direction, critical, pvp, cooldownCounter, remoteClient, ignoreClient
            });
        }
    }

    private static int DetectTerrariaRelease()
    {
        try
        {
            FieldInfo? curRelease = typeof(Main).GetField("curRelease", BindingFlags.Public | BindingFlags.Static);
            if (curRelease is not null && curRelease.GetRawConstantValue() is int val)
            {
                return val;
            }
        }
        catch { }

        return typeof(MessageID).GetField("ServerInfo", BindingFlags.Public | BindingFlags.Static) is not null ? 329 : 326;
    }

    private static string DetectTerrariaVersion(int release)
    {
        try
        {
            FieldInfo? verField = typeof(Main).GetField("versionNumber", BindingFlags.Public | BindingFlags.Static);
            if (verField?.GetValue(null) is string v && !string.IsNullOrWhiteSpace(v))
            {
                return v.TrimStart('v', 'V');
            }
        }
        catch { }

        return release >= 329 ? "1.4.6.1" : "1.4.5.8";
    }

    private static bool TryParseVersion(string text, out System.Version? version) =>
        System.Version.TryParse(text.Contains('.') ? text : text + ".0", out version);
}
