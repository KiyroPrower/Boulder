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
    public EngineSettings Engine { get; set; } = new();
    public HelpSettings Help { get; set; } = new();
    public EssentialsSettings Essentials { get; set; } = new();
    public QoLSettings QoL { get; set; } = new();

    public sealed class EngineSettings
    {
        public TileStorageSettings TileStorage { get; set; } = new();
    }

    public sealed class TileStorageSettings
    {
        /// <summary>
        /// Tile storage backend: "compact" (14 B/tile contiguous struct array) or "default" (OTAPI Tile[,]).
        /// </summary>
        public string Provider { get; set; } = "compact";
        public bool ValidateOnStartup { get; set; } = true;
    }

    public sealed class GameplaySettings
    {
        public bool DisableEvilBiomeSpread { get; set; } = false;
        public bool DisableMeteorDrops { get; set; } = false;
        public float SpawnRateMultiplier { get; set; } = 1.0f;
        public float MaxSpawnsMultiplier { get; set; } = 1.0f;
    }

    public sealed class CompatSettings
    {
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
        public string Motd { get; set; } = "Welcome to Boulder v0.6.0-alpha.1 — Next-Gen Terraria Server!";
        public double SlowHandlerWarningMs { get; set; } = 10.0;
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
        Server.SlowHandlerWarningMs = Math.Clamp(Server.SlowHandlerWarningMs, 0.5, 5000.0);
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
        Engine ??= new EngineSettings();
        Engine.TileStorage ??= new TileStorageSettings();
        QoL ??= new QoLSettings();
        QoL.Normalize();
        Help ??= new HelpSettings();
        Help.Sanitize();
        Essentials ??= new EssentialsSettings();
        Essentials.EnsureDefaults();
        if (string.IsNullOrWhiteSpace(Engine.TileStorage.Provider))
        {
            Engine.TileStorage.Provider = "compact";
        }
        else
        {
            Engine.TileStorage.Provider = Engine.TileStorage.Provider.Trim().ToLowerInvariant();
        }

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
        BoulderConfig? loaded;
        try
        {
            loaded = JsonSerializer.Deserialize<BoulderConfig>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            string lineInfo = ex.LineNumber.HasValue
                ? $" (line {ex.LineNumber.Value + 1}, byte {ex.BytePositionInLine ?? 0})"
                : string.Empty;
            throw new InvalidDataException(
                $"Invalid JSON in configuration file '{fullPath}'{lineInfo}: {ex.Message}", ex);
        }

        if (loaded is null)
        {
            throw new InvalidDataException($"Configuration file '{fullPath}' deserialized to null. Verify JSON structure.");
        }

        bool hadToken = !string.IsNullOrWhiteSpace(loaded.WebAdmin.ApiToken);
        bool hasAllSections = HasAllTopLevelSections(json);
        loaded.Normalize();
        if (!hadToken || !hasAllSections)
        {
            loaded.Save(fullPath);
        }

        return loaded;
    }

    private static bool HasAllTopLevelSections(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        return doc.RootElement.TryGetProperty(nameof(Gameplay), out _) &&
               doc.RootElement.TryGetProperty(nameof(Help), out _) &&
               doc.RootElement.TryGetProperty(nameof(Essentials), out _) &&
               doc.RootElement.TryGetProperty(nameof(QoL), out JsonElement qolEl) &&
               qolEl.ValueKind == JsonValueKind.Object &&
               qolEl.TryGetProperty(nameof(QoLSettings.Combat), out _);
    }

    public static bool TryLoad(string filePath, out BoulderConfig? config, out string? error)
    {
        try
        {
            config = LoadOrCreate(filePath);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            config = null;
            error = ex.Message;
            return false;
        }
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
