using System.Reflection;
using Boulder.Sdk.Versioning;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Net.Sockets;

namespace Boulder.Engine.Api;

/// <summary>
/// Runtime Terraria version detector and capability adapter for Terraria 1.4.6.1 (OTAPI 3.3.15, release 329).
/// </summary>
public sealed class EngineVersionAdapter : IEngineVersionAdapter, IEngineCapabilityRegistry
{
    private readonly HashSet<string> _capabilities;

    public EngineVersionAdapter(
        string boulderVersion,
        string tileStorageProvider,
        bool hasMonoModHooking = true)
    {
        int release = DetectTerrariaRelease();
        const string terrariaVersion = "1.4.6.1";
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
            EngineCapability.Terraria1461,
            EngineCapability.DirectEngineAccess,
            EngineCapability.CollectiblePluginAlc,
            EngineCapability.GnsTransport,
            EngineCapability.Packet163ServerInfo,
            EngineCapability.Packet165CustomServerAck,
            EngineCapability.RemoteClientIsActiveProperty
        };

        if (string.Equals(tileStorageProvider, "compact", StringComparison.OrdinalIgnoreCase))
        {
            _capabilities.Add(EngineCapability.CompactTileStorage);
        }

        if (hasMonoModHooking)
        {
            _capabilities.Add(EngineCapability.MonoModRuntimeDetour);
            _capabilities.Add(EngineCapability.MonoModILHook);
        }
    }

    public EngineVersionInfo VersionInfo { get; }
    public EngineVersionInfo Version => VersionInfo;
    public IReadOnlyCollection<string> SupportedCapabilities => _capabilities;
    public bool IsGnsSupported => true;
    public bool IsGnsEnabled => Netplay.UseGNS;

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
        return client.IsActive;
    }

    public ISocket? GetRemoteClientSocket(RemoteClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.Socket;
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
            new Vector2(x + width / 2, y + height / 2),
            type,
            stack,
            prefix,
            noBroadcast: noBroadcast);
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
        NetMessage.SendPlayerHurt(
            playerIndex,
            reason,
            damage,
            direction,
            critical,
            pvp,
            cooldownCounter,
            false,
            remoteClient,
            ignoreClient);
    }

    private static int DetectTerrariaRelease()
    {
        // Never read Terraria.Main statics here: that would run Main..cctor() before Boulder installs
        // CompactTileStorage. The release number is read from field metadata only.
        try
        {
            FieldInfo? curRelease = typeof(Main).GetField("curRelease", BindingFlags.Public | BindingFlags.Static);
            if (curRelease is not null && curRelease.GetRawConstantValue() is int val)
            {
                return val;
            }
        }
        catch { }

        return 329;
    }

    private static bool TryParseVersion(string text, out System.Version? version) =>
        System.Version.TryParse(text.Contains('.') ? text : text + ".0", out version);
}
