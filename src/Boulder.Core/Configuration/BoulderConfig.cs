using System.Security.Cryptography;
using System.Text.Json;

namespace Boulder.Core.Configuration;

public sealed class BoulderConfig
{
    public ServerSettings Server { get; set; } = new();
    public SecuritySettings Security { get; set; } = new();
    public FirewallSettings Firewall { get; set; } = new();
    public GameplaySettings Gameplay { get; set; } = new();
    public SscSettings Ssc { get; set; } = new();
    public WebAdminSettings WebAdmin { get; set; } = new();
    public CompatSettings Compat { get; set; } = new();

    public sealed class GameplaySettings
    {
        public bool DisableEvilBiomeSpread { get; set; } = false;
        public bool DisableMeteorDrops { get; set; } = false;
        public float SpawnRateMultiplier { get; set; } = 1.0f;
        public float MaxSpawnsMultiplier { get; set; } = 1.0f;
    }

    public sealed class CompatSettings
    {
        public bool EnableTShockPluginBridge { get; set; } = false;
        public string LegacyPluginsDirectory { get; set; } = "ServerPlugins";
        public string TsapiAssemblyPath { get; set; } = "bin/TerrariaServer.dll";
        public bool MigratedFromTShock { get; set; } = false;
    }

    public sealed class ServerSettings
    {
        public string Name { get; set; } = "Boulder Terraria Server";
        public int Port { get; set; } = 7777;
        public int MaxPlayers { get; set; } = 16;
        public string Password { get; set; } = "";
        public string WorldPath { get; set; } = "";
        public string PluginsDirectory { get; set; } = "plugins";
        public string DatabasePath { get; set; } = "data/boulder.db";
        public string CommandPrefix { get; set; } = "/";
        public string Motd { get; set; } = "Welcome to Boulder v0.1.0 — Next-Gen Terraria Server!";
    }

    public sealed class SecuritySettings
    {
        public string DefaultGuestGroup { get; set; } = "guest";
        public string DefaultRegisteredGroup { get; set; } = "member";
        public bool RequireLoginToBuild { get; set; } = false;
        public int MinPasswordLength { get; set; } = 6;
    }

    public sealed class FirewallSettings
    {
        public bool Enabled { get; set; } = true;
        public int MaxPacketsPerSecond { get; set; } = 220;
        public int MaxTileEditsPerSecond { get; set; } = 45;
        public int MaxProjectilesPerSecond { get; set; } = 60;
        public int MaxPayloadBytes { get; set; } = 32768;
        public int ViolationsBeforeKick { get; set; } = 12;
        public bool AutoKickFlooders { get; set; } = true;
    }

    public sealed class SscSettings
    {
        public bool Enabled { get; set; } = false;
        public int AutoSaveIntervalSeconds { get; set; } = 180;
        public int MaxHistoryBackups { get; set; } = 15;
    }

    public sealed class WebAdminSettings
    {
        public bool Enabled { get; set; } = true;
        public string BindHost { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 7878;
        public string ApiToken { get; set; } = "";
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public void Normalize()
    {
        Server.Port = Math.Clamp(Server.Port, 1, 65535);
        Server.MaxPlayers = Math.Clamp(Server.MaxPlayers, 1, 255);
        Security.MinPasswordLength = Math.Clamp(Security.MinPasswordLength, 4, 128);
        Firewall.MaxPacketsPerSecond = Math.Clamp(Firewall.MaxPacketsPerSecond, 30, 5000);
        Firewall.MaxTileEditsPerSecond = Math.Clamp(Firewall.MaxTileEditsPerSecond, 5, 500);
        Firewall.MaxProjectilesPerSecond = Math.Clamp(Firewall.MaxProjectilesPerSecond, 5, 500);
        Firewall.MaxPayloadBytes = Math.Clamp(Firewall.MaxPayloadBytes, 1024, 65535);
        Firewall.ViolationsBeforeKick = Math.Clamp(Firewall.ViolationsBeforeKick, 3, 200);
        Gameplay.SpawnRateMultiplier = Math.Clamp(Gameplay.SpawnRateMultiplier, 0.1f, 20f);
        Gameplay.MaxSpawnsMultiplier = Math.Clamp(Gameplay.MaxSpawnsMultiplier, 0.1f, 10f);
        Ssc.AutoSaveIntervalSeconds = Math.Clamp(Ssc.AutoSaveIntervalSeconds, 30, 3600);
        Ssc.MaxHistoryBackups = Math.Clamp(Ssc.MaxHistoryBackups, 1, 100);
        WebAdmin.Port = Math.Clamp(WebAdmin.Port, 1, 65535);

        if (string.IsNullOrWhiteSpace(WebAdmin.ApiToken))
        {
            WebAdmin.ApiToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        }
    }

    public static BoulderConfig LoadOrCreate(string filePath)
    {
        string fullPath = Path.GetFullPath(filePath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (!File.Exists(fullPath))
        {
            var created = new BoulderConfig();
            created.Normalize();
            created.Save(fullPath);
            return created;
        }

        string json = File.ReadAllText(fullPath);
        var loaded = JsonSerializer.Deserialize<BoulderConfig>(json, JsonOptions) ?? new BoulderConfig();
        bool hadToken = !string.IsNullOrWhiteSpace(loaded.WebAdmin.ApiToken);
        loaded.Normalize();
        if (!hadToken)
        {
            loaded.Save(fullPath);
        }

        return loaded;
    }

    public void Save(string filePath)
    {
        Normalize();
        string fullPath = Path.GetFullPath(filePath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(fullPath, JsonSerializer.Serialize(this, JsonOptions));
    }
}
