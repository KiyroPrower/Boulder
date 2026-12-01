using System.Runtime.InteropServices;
using Boulder.Core.Configuration;
using Boulder.Core.Migration;
using Boulder.Core.Plugins;
using Boulder.Sdk;
using Boulder.Storage;

namespace Boulder.Server;

/// <summary>
/// Built-in administrative CLI (doctor, config validate, plugins list/info, migrate --dry-run).
/// Returns an exit code if handled as a CLI subcommand, or null to boot the dedicated server.
/// </summary>
public static class BoulderCli
{
    public static async Task<int?> TryHandleAsync(string[] args, string baseDir, string configPath)
    {
        if (args.Length == 0)
        {
            return null;
        }

        string cmd = args[0].ToLowerInvariant();
        return cmd switch
        {
            "doctor" => await RunDoctorAsync(baseDir, configPath).ConfigureAwait(false),
            "config" => RunConfig(args, configPath),
            "plugins" => RunPlugins(args, baseDir, configPath),
            "migrate" => await RunMigrateAsync(args, baseDir).ConfigureAwait(false),
            "version" or "--version" => PrintVersion(),
            "help" or "--help" => PrintHelp(),
            _ => null
        };
    }

    private static int PrintVersion()
    {
        Console.WriteLine($"Boulder v0.6.0-alpha.1 (API {PluginManifest.CurrentApiVersion} | .NET {Environment.Version} | {RuntimeInformation.OSDescription})");
        return 0;
    }

    private static int PrintHelp()
    {
        Console.WriteLine("""
            Boulder v0.6.0-alpha.1 — Next-Generation Terraria Server Platform (.NET 10 LTS)
            Usage:
              Boulder.exe [start] [terraria flags...]    Starts the dedicated Terraria server
              Boulder.exe --headless                     Runs control plane + Web Admin without a world
              Boulder.exe doctor                         Runs automated server, DB, config & plugin diagnostics
              Boulder.exe config validate                Validates boulder.json syntax and value ranges
              Boulder.exe plugins list                   Lists discovered plugins, manifests & dependency order
              Boulder.exe migrate --dry-run [dir]        Simulates TShock migration without modifying any files
              Boulder.exe version                        Shows Boulder and runtime version info
            """);
        return 0;
    }

    private static int RunConfig(string[] args, string configPath)
    {
        string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "validate";
        if (sub != "validate")
        {
            Console.Error.WriteLine("Usage: boulder config validate");
            return 1;
        }

        try
        {
            BoulderConfig cfg = BoulderConfig.LoadOrCreate(configPath);
            Console.WriteLine($"[OK] Config valid: {configPath}");
            Console.WriteLine($"     Port={cfg.Server.Port} | MaxPlayers={cfg.Server.MaxPlayers} | WebAdmin={(cfg.WebAdmin.Enabled ? cfg.WebAdmin.Port : "OFF")} | LegacyBridge={cfg.Compat.EnableTShockPluginBridge}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[FAIL] Invalid boulder.json: {ex.Message}");
            return 1;
        }
    }

    private static int RunPlugins(string[] args, string baseDir, string configPath)
    {
        BoulderConfig cfg = BoulderConfig.LoadOrCreate(configPath);
        string pluginsDir = Path.IsPathRooted(cfg.Server.PluginsDirectory)
            ? cfg.Server.PluginsDirectory
            : Path.Combine(baseDir, cfg.Server.PluginsDirectory);
        Directory.CreateDirectory(pluginsDir);

        List<DiscoveredPlugin> discovered = PluginManager.DiscoverPlugins(pluginsDir);
        DependencyResolutionResult resolved = PluginDependencyResolver.Resolve(discovered);

        Console.WriteLine($"=== Discovered Native Plugins ({discovered.Count}) in '{pluginsDir}' ===");
        foreach (DiscoveredPlugin p in resolved.OrderedPlugins)
        {
            string deps = p.Manifest.Dependencies.Count > 0 ? string.Join(", ", p.Manifest.Dependencies) : "none";
            Console.WriteLine($"  [OK]   {p.Manifest.Id} v{p.Manifest.Version} (order={p.Manifest.LoadOrder}, deps={deps})");
        }

        foreach (PluginDiagnostic f in resolved.Failures)
        {
            Console.WriteLine($"  [FAIL] {f.Id} — {f.ErrorMessage}");
        }

        return resolved.Failures.Count == 0 ? 0 : 1;
    }

    private static async Task<int> RunMigrateAsync(string[] args, string baseDir)
    {
        bool dryRun = args.Any(a => a.Equals("--dry-run", StringComparison.OrdinalIgnoreCase));
        string targetDir = args.Skip(1).FirstOrDefault(a => !a.StartsWith('-')) ?? baseDir;

        TShockDryRunReport report = await TShockMigrator.AnalyzeDryRunAsync(targetDir).ConfigureAwait(false);
        Console.WriteLine($"=== Boulder TShock Migration Diagnostic ({targetDir}) ===");
        Console.WriteLine($"  tshock/config.json:    {(report.HasTShockConfig ? "Found" : "Missing")}");
        Console.WriteLine($"  tshock/sscconfig.json: {(report.HasSscConfig ? "Found" : "Missing")}");
        Console.WriteLine($"  tshock/tshock.sqlite:  {(report.HasSqliteDb ? "Found" : "Missing")}");
        Console.WriteLine($"  Records: Groups={report.GroupCount}, Accounts={report.AccountCount}, Regions={report.RegionCount}, Bans={report.ActiveBanCount}");
        Console.WriteLine($"  Legacy ServerPlugins:  {report.LegacyPluginCount} DLL(s)");
        foreach (string note in report.Notes)
        {
            Console.WriteLine($"  Note: {note}");
        }

        if (!dryRun)
        {
            Console.WriteLine("Run server with '--migrate-tshock' to apply migration non-destructively.");
        }

        return 0;
    }

    private static async Task<int> RunDoctorAsync(string baseDir, string configPath)
    {
        int issues = 0;
        Console.WriteLine("=== Boulder Doctor Diagnostics ===");
        Console.WriteLine($"  [OK] Runtime: .NET {Environment.Version} ({RuntimeInformation.ProcessArchitecture})");

        BoulderConfig cfg;
        try
        {
            cfg = BoulderConfig.LoadOrCreate(configPath);
            Console.WriteLine($"  [OK] Config:  {configPath} (Port={cfg.Server.Port}, WebAdmin={cfg.WebAdmin.Port}, TileStorage={cfg.Engine.TileStorage.Provider})");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] Config: {ex.Message}");
            return 1;
        }

        try
        {
            string dbPath = Path.IsPathRooted(cfg.Server.DatabasePath)
                ? cfg.Server.DatabasePath
                : Path.Combine(baseDir, cfg.Server.DatabasePath);
            await using var db = new BoulderDatabase(dbPath);
            await db.InitializeSchemaAsync().ConfigureAwait(false);
            Console.WriteLine($"  [OK] SQLite WAL DB: {dbPath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] SQLite WAL DB: {ex.Message}");
            issues++;
        }

        string pluginsDir = Path.IsPathRooted(cfg.Server.PluginsDirectory)
            ? cfg.Server.PluginsDirectory
            : Path.Combine(baseDir, cfg.Server.PluginsDirectory);
        Directory.CreateDirectory(pluginsDir);
        DependencyResolutionResult res = PluginDependencyResolver.Resolve(PluginManager.DiscoverPlugins(pluginsDir));
        Console.WriteLine($"  [{(res.Failures.Count == 0 ? "OK" : "WARN")}] Native Plugins: {res.OrderedPlugins.Count} valid, {res.Failures.Count} failed");
        foreach (PluginDiagnostic f in res.Failures)
        {
            Console.WriteLine($"       - {f.Id}: {f.ErrorMessage}");
            issues++;
        }

        if (cfg.Compat.EnableTShockPluginBridge)
        {
            string tsapi = Path.Combine(baseDir, cfg.Compat.TsapiAssemblyPath);
            bool ok = File.Exists(tsapi);
            Console.WriteLine($"  [{(ok ? "OK" : "FAIL")}] TShock Compat Bridge: {tsapi}");
            if (!ok) issues++;
        }

        Console.WriteLine(issues == 0 ? "Doctor result: HEALTHY (0 issues)." : $"Doctor result: {issues} issue(s) found.");
        return issues == 0 ? 0 : 1;
    }
}
