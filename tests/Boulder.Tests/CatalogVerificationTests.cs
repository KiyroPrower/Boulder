using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Boulder.Core.Commands;
using Boulder.Core.Events;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Core.Regions;
using Boulder.Core.Security;
using Boulder.Core.Services;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Models;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

// ALC unload tests trigger blocking GC.Collect() and clear System.Text.Json caches, which contend with parallel unload and timing assertions.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Boulder.Tests;

/// <summary>Verifies the packaged 34-plugin catalog, source hygiene, and ALC load/reload/unload behavior.</summary>
public sealed partial class CatalogVerificationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] ForbiddenArchiveTokens =
    [
        "Boulder.Sdk.dll",
        "Boulder.Protocol.dll",
        "Boulder.Hooking.dll",
        "Boulder.Engine.Api.dll",
        "OTAPI.dll",
        "MonoMod.",
        "Newtonsoft.Json.dll",
        "TShockAPI.dll",
        "LazyAPI.dll",
        ".pdb",
        ".deps.json"
    ];

    private static readonly string[] ForbiddenCatalogSourceTokens =
    [
        "TShockAPI",
        "TerrariaApi.Server",
        "LazyAPI",
        "linq2db",
        "Newtonsoft.Json"
    ];

    private static readonly string[] ForbiddenPropsTokens =
    [
        "BoulderTerrariaTarget",
        "1.4.5.8",
        "3.3.14",
        "BOULDER_TERRARIA_1458"
    ];

    [Fact]
    public void CatalogManifest_And_DownloadableArchives_AreCompleteAndClean()
    {
        string repoRoot = FindRepoRoot();
        CatalogDocument catalog = ReadCatalogDocument(repoRoot);

        Assert.Equal(34, catalog.PluginCount);
        Assert.Equal(34, catalog.Plugins.Count);
        Assert.Equal(new[] { "boulder.official.welcome" }, catalog.DefaultReleasePlugins);
        Assert.Contains("boulder.happiness-removal", catalog.ExcludedFromDefaultRelease);

        CatalogPluginEntry happiness = Assert.Single(catalog.Plugins, p => p.Id == "boulder.happiness-removal");
        Assert.False(happiness.BundledInDefaultRelease);

        HashSet<string> expectedProjects = DiscoverExpectedCatalogProjects(repoRoot);
        HashSet<string> actualProjects = catalog.Plugins.Select(p => p.ProjectName).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(expectedProjects, actualProjects);

        Dictionary<string, string> checksums = ReadSha256Sums(repoRoot);
        Assert.Equal(34, checksums.Count);

        foreach (CatalogPluginEntry entry in catalog.Plugins)
        {
            VerifyArchiveEntry(repoRoot, entry, checksums);
        }
    }

    [Fact]
    public void CatalogSources_HaveNoLegacyTShockOr1458Artifacts()
    {
        string repoRoot = FindRepoRoot();
        string catalogRoot = Path.Combine(repoRoot, "plugins", "catalog");
        int scannedFiles = 0;

        foreach (string file in EnumerateCatalogSourceFiles(catalogRoot))
        {
            scannedFiles++;
            string content = File.ReadAllText(file);
            AssertNoForbiddenTokens(file, content, ForbiddenCatalogSourceTokens, StringComparison.OrdinalIgnoreCase);
            Assert.False(
                content.Contains("Item.netID", StringComparison.Ordinal),
                $"Legacy 'Item.netID' reference found in '{file}'.");
        }

        Assert.True(scannedFiles >= 62, $"Expected at least 62 catalog .csproj/.cs files, scanned {scannedFiles}.");

        foreach (string propsPath in new[]
        {
            Path.Combine(repoRoot, "Directory.Build.props"),
            Path.Combine(catalogRoot, "Directory.Build.props")
        })
        {
            Assert.True(File.Exists(propsPath), $"Missing Directory.Build.props at '{propsPath}'.");
            string propsText = File.ReadAllText(propsPath);
            AssertNoForbiddenTokens(propsPath, propsText, ForbiddenPropsTokens, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("Boulder.Plugin.BedSet", "boulder.catalog.bedset")]
    [InlineData("Boulder.Plugin.Back", "boulder.catalog.back")]
    [InlineData("Boulder.Plugin.AutoTeam", "boulder.catalog.autoteam")]
    [InlineData("Boulder.Plugin.ListPlugins", "boulder.catalog.listplugins")]
    [InlineData("Boulder.Plugin.HelpPlus", "boulder.catalog.helpplus")]
    public async Task PureSdkCatalogPlugins_LoadHotReloadAndUnloadCleanly(string project, string expectedId)
    {
        string repoRoot = FindRepoRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"boulder_cat_{Guid.NewGuid():N}");

        try
        {
            (string pluginsDir, string targetDll, PluginManifest manifest) = await StageCatalogPluginAsync(repoRoot, project, tempRoot);
            await VerifyPluginLifecycleAsync(tempRoot, pluginsDir, targetDll, manifest, expectedId);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static async Task<(string PluginsDir, string DllPath, PluginManifest Manifest)> StageCatalogPluginAsync(
        string repoRoot,
        string project,
        string tempRoot)
    {
        (string builtDll, string builtManifest) = FindCatalogPluginBuildOutputs(repoRoot, project);
        string pluginsDir = Path.Combine(tempRoot, "plugins");
        string pluginFolder = Path.Combine(pluginsDir, project);
        Directory.CreateDirectory(pluginFolder);

        string targetDll = Path.Combine(pluginFolder, project + ".dll");
        string targetManifest = Path.Combine(pluginFolder, "plugin.json");
        File.Copy(builtDll, targetDll, overwrite: true);
        File.Copy(builtManifest, targetManifest, overwrite: true);

        PluginManifest? manifest = JsonSerializer.Deserialize<PluginManifest>(
            await File.ReadAllTextAsync(targetManifest),
            JsonOptions);
        Assert.NotNull(manifest);
        return (pluginsDir, targetDll, manifest);
    }

    private static async Task VerifyPluginLifecycleAsync(
        string tempRoot,
        string pluginsDir,
        string targetDll,
        PluginManifest manifest,
        string expectedId)
    {
        using ILoggerFactory loggers = LoggerFactory.Create(_ => { });
        await using var db = new BoulderDatabase(Path.Combine(tempRoot, "boulder.db"));
        await db.InitializeSchemaAsync();

        var permissions = new PermissionService(new GroupRepository(db));
        await permissions.ReloadAsync();
        using var regions = new SpatialRegionIndex(new RegionRepository(db));
        var storageRepo = new PluginStorageRepository(db);
        var sharedServices = new PluginServiceRegistry();
        var events = new EventBus(new TickProfiler(), loggers.CreateLogger<EventBus>());
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        var commands = new CommandRegistry(services, loggers.CreateLogger<CommandRegistry>());

        await using var manager = new PluginManager(
            pluginsDir,
            new CatalogIdleServer(commands),
            events,
            commands,
            new PacketPipeline(),
            permissions,
            regions,
            loggers,
            sharedServices,
            storageRepo);

        LoadedPluginInfo? loaded = await manager.LoadPluginAsync(targetDll, manifest);
        Assert.NotNull(loaded);
        Assert.Equal(expectedId, loaded.Id);

        await VerifyReloadAndUnloadAsync(manager, expectedId);
    }

    [Fact]
    public async Task All34PackagedPlugins_LoadAndRegisterCommands_WithoutFailures()
    {
        string repoRoot = FindRepoRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"boulder_all34_{Guid.NewGuid():N}");
        string pluginsDir = Path.Combine(tempRoot, "plugins");
        Directory.CreateDirectory(pluginsDir);

        try
        {
            foreach (string zipPath in Directory.EnumerateFiles(Path.Combine(repoRoot, "plugins", "downloads"), "*.zip"))
            {
                ZipFile.ExtractToDirectory(zipPath, pluginsDir, overwriteFiles: true);
            }

            using ILoggerFactory loggers = LoggerFactory.Create(_ => { });
            await using var db = new BoulderDatabase(Path.Combine(tempRoot, "boulder.db"));
            await db.InitializeSchemaAsync();
            var permissions = new PermissionService(new GroupRepository(db));
            await permissions.ReloadAsync();
            using var regions = new SpatialRegionIndex(new RegionRepository(db));
            var storageRepo = new PluginStorageRepository(db);
            var sharedServices = new PluginServiceRegistry();
            var events = new EventBus(new TickProfiler(), loggers.CreateLogger<EventBus>());
            await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
            var commands = new CommandRegistry(services, loggers.CreateLogger<CommandRegistry>());

            await using var manager = new PluginManager(
                pluginsDir,
                new CatalogIdleServer(commands),
                events,
                commands,
                new PacketPipeline(),
                permissions,
                regions,
                loggers,
                sharedServices,
                storageRepo);

            int loaded = await manager.LoadAllFromDirectoryAsync();
            IReadOnlyList<PluginDiagnostic> diags = manager.GetDiagnostics();
            string unexpectedFailures = string.Join("; ", diags
                .Where(d => d.State != PluginLifecycleState.Enabled && !(d.ErrorMessage?.Contains("'Terraria.Main'", StringComparison.Ordinal) ?? false))
                .Select(d => $"{d.Id}:{d.State}({d.ErrorMessage})"));
            Assert.True(loaded >= 32 && string.IsNullOrEmpty(unexpectedFailures), $"Loaded={loaded}/34 UnexpectedFailures=[{unexpectedFailures}]");
            AssertEssentialsCommandsRegistered(commands);
            Assert.True(commands.GetAllCommands().Count >= 55, $"Expected >= 55 commands, got {commands.GetAllCommands().Count}");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static void AssertEssentialsCommandsRegistered(CommandRegistry commands)
    {
        string[] expected =
        [
            "efind", "delhome", "sethome", "myhome", "tpallow", "ruler", "eback", "b",
            "down", "left", "right", "up", "spawn", "tp", "tpa", "tpaccept", "tpyes", "tpdeny", "tpno",
            "freezetime", "kickall", "=", "more", "stack",
            "mute", "pvpget", "send", "sudo", "timecmd", "cancel", "essentialsplus", "eplus"
        ];
        foreach (string cmd in expected)
        {
            Assert.True(commands.HasCommand(cmd), $"Missing EssentialsPlus command '/{cmd}'");
        }
    }

    private static async Task VerifyReloadAndUnloadAsync(PluginManager manager, string expectedId)
    {
        var reload = await manager.HotReloadPluginAsync(expectedId);
        Assert.True(reload.Success, reload.Message);
        Assert.Contains("collected cleanly", reload.Message);

        var unload = await manager.UnloadPluginAsync(expectedId);
        Assert.True(unload.Success, unload.Message);
        Assert.True(unload.ContextCollected, unload.Message);
    }

    private static string FindRepoRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory, "Boulder.sln")))
            {
                return directory;
            }

            directory = Directory.GetParent(directory)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate Boulder.sln above test output directory.");
    }

    private static CatalogDocument ReadCatalogDocument(string repoRoot)
    {
        string path = Path.Combine(repoRoot, "plugins", "catalog.json");
        Assert.True(File.Exists(path), $"Missing catalog manifest at '{path}'.");
        CatalogDocument? doc = JsonSerializer.Deserialize<CatalogDocument>(File.ReadAllText(path), JsonOptions);
        return doc ?? throw new InvalidOperationException("Failed to deserialize plugins/catalog.json.");
    }

    private static HashSet<string> DiscoverExpectedCatalogProjects(string repoRoot)
    {
        string catalogDir = Path.Combine(repoRoot, "plugins", "catalog");
        var projects = Directory.EnumerateDirectories(catalogDir)
            .Where(d => Directory.EnumerateFiles(d, "*.csproj").Any())
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.True(projects.Count >= 31, $"Expected at least 31 catalog projects, found {projects.Count}.");
        projects.Add("Boulder.WelcomePlugin");
        projects.Add("Boulder.HappinessRemoval");
        projects.Add("Boulder.Challenger.WerewolfDash");
        return projects;
    }

    private static Dictionary<string, string> ReadSha256Sums(string repoRoot)
    {
        string sumsPath = Path.Combine(repoRoot, "plugins", "downloads", "SHA256SUMS.txt");
        Assert.True(File.Exists(sumsPath), $"Missing SHA256SUMS.txt at '{sumsPath}'.");

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string rawLine in File.ReadAllLines(sumsPath))
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            string[] parts = rawLine.Split("  ", StringSplitOptions.None);
            Assert.Equal(2, parts.Length);
            Assert.Equal(64, parts[0].Length);
            result.Add(parts[1].Trim(), parts[0].Trim().ToLowerInvariant());
        }

        return result;
    }

    private static void VerifyArchiveEntry(
        string repoRoot,
        CatalogPluginEntry entry,
        IReadOnlyDictionary<string, string> checksums)
    {
        string downloadsPath = Path.Combine(repoRoot, "plugins", "downloads", entry.ZipName);
        string declaredPath = Path.GetFullPath(Path.Combine(repoRoot, entry.DownloadPath.Replace('/', Path.DirectorySeparatorChar)));
        Assert.Equal(Path.GetFullPath(downloadsPath), declaredPath);
        Assert.True(File.Exists(downloadsPath), $"Missing archive '{downloadsPath}'.");

        byte[] zipBytes = File.ReadAllBytes(downloadsPath);
        string actualSha = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

        Assert.True(checksums.TryGetValue(entry.ZipName, out string? sumSha), $"Missing '{entry.ZipName}' in SHA256SUMS.txt.");
        Assert.Equal(entry.Sha256, actualSha);
        Assert.Equal(sumSha, actualSha);
        Assert.Equal(entry.SizeBytes, zipBytes.LongLength);

        VerifyArchiveContents(downloadsPath, entry);
    }

    private static void VerifyArchiveContents(string zipPath, CatalogPluginEntry entry)
    {
        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        string[] actualNames = archive.Entries
            .Select(e => e.FullName.Replace('\\', '/'))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        string[] expectedNames =
        [
            $"{entry.ProjectName}/{entry.ProjectName}.dll",
            $"{entry.ProjectName}/CREDITS.md",
            $"{entry.ProjectName}/plugin.json"
        ];

        Assert.Equal(expectedNames, actualNames);

        foreach (string name in actualNames)
        {
            AssertNoForbiddenTokens(zipPath, name, ForbiddenArchiveTokens, StringComparison.OrdinalIgnoreCase);
        }

        VerifyZipManifest(archive.GetEntry($"{entry.ProjectName}/plugin.json")!, entry);
        VerifyZipCredits(archive.GetEntry($"{entry.ProjectName}/CREDITS.md")!, entry);
    }

    private static void VerifyZipManifest(ZipArchiveEntry manifestEntry, CatalogPluginEntry entry)
    {
        using Stream stream = manifestEntry.Open();
        PluginManifest? manifest = JsonSerializer.Deserialize<PluginManifest>(stream, JsonOptions);
        Assert.NotNull(manifest);
        Assert.Equal(PluginManifest.Api2Version, manifest.ApiVersion);
        Assert.Equal(entry.Id, manifest.Id);
    }

    private static void VerifyZipCredits(ZipArchiveEntry creditsEntry, CatalogPluginEntry entry)
    {
        using Stream stream = creditsEntry.Open();
        using var reader = new StreamReader(stream);
        string creditsText = reader.ReadToEnd();

        Assert.False(string.IsNullOrWhiteSpace(creditsText), $"Empty CREDITS.md in '{entry.ZipName}'.");
        Assert.True(
            OriginalAuthorsHeaderRegex().IsMatch(creditsText),
            $"CREDITS.md in '{entry.ZipName}' is missing original creator attribution.");
        Assert.NotEmpty(entry.OriginalAuthors);

        string normalized = creditsText.Replace("`", string.Empty);
        foreach (string author in entry.OriginalAuthors)
        {
            Assert.Contains(author, normalized, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static IEnumerable<string> EnumerateCatalogSourceFiles(string catalogRoot)
    {
        foreach (string file in Directory.EnumerateFiles(catalogRoot, "*.*", SearchOption.AllDirectories))
        {
            if (IsInBuildDirectory(file))
            {
                continue;
            }

            if (file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }
    }

    private static bool IsInBuildDirectory(string filePath)
    {
        string normalized = filePath.Replace('/', Path.DirectorySeparatorChar);
        string binSegment = $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}";
        string objSegment = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
        return normalized.Contains(binSegment, StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains(objSegment, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertNoForbiddenTokens(
        string sourceLabel,
        string content,
        IReadOnlyList<string> forbiddenTokens,
        StringComparison comparison)
    {
        foreach (string token in forbiddenTokens)
        {
            Assert.False(
                content.Contains(token, comparison),
                $"Forbidden token '{token}' found in '{sourceLabel}'.");
        }
    }

    private static (string DllPath, string ManifestPath) FindCatalogPluginBuildOutputs(string repoRoot, string project)
    {
        string binDir = Path.Combine(repoRoot, "plugins", "catalog", project, "bin");
        Assert.True(Directory.Exists(binDir), $"Missing bin directory '{binDir}'. Build the solution before running catalog tests.");

        string? dllPath = Directory.EnumerateFiles(binDir, project + ".dll", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        Assert.NotNull(dllPath);

        string? outDir = Path.GetDirectoryName(dllPath);
        string manifestPath = outDir is not null && File.Exists(Path.Combine(outDir, "plugin.json"))
            ? Path.Combine(outDir, "plugin.json")
            : Path.Combine(repoRoot, "plugins", "catalog", project, "plugin.json");

        Assert.True(File.Exists(manifestPath), $"Missing plugin.json for '{project}' at '{manifestPath}'.");
        return (dllPath, manifestPath);
    }

    [GeneratedRegex(@"Original\s+(?:Authors?|Creator(?:\(s\))?)", RegexOptions.IgnoreCase)]
    private static partial Regex OriginalAuthorsHeaderRegex();

    private sealed class CatalogDocument
    {
        [JsonPropertyName("pluginCount")]
        public int PluginCount { get; set; }

        [JsonPropertyName("defaultReleasePlugins")]
        public List<string> DefaultReleasePlugins { get; set; } = new();

        [JsonPropertyName("excludedFromDefaultRelease")]
        public List<string> ExcludedFromDefaultRelease { get; set; } = new();

        [JsonPropertyName("plugins")]
        public List<CatalogPluginEntry> Plugins { get; set; } = new();
    }

    private sealed class CatalogPluginEntry
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("projectName")]
        public string ProjectName { get; set; } = string.Empty;

        [JsonPropertyName("bundledInDefaultRelease")]
        public bool BundledInDefaultRelease { get; set; }

        [JsonPropertyName("originalAuthors")]
        public List<string> OriginalAuthors { get; set; } = new();

        [JsonPropertyName("downloadPath")]
        public string DownloadPath { get; set; } = string.Empty;

        [JsonPropertyName("zipName")]
        public string ZipName { get; set; } = string.Empty;

        [JsonPropertyName("sha256")]
        public string Sha256 { get; set; } = string.Empty;

        [JsonPropertyName("sizeBytes")]
        public long SizeBytes { get; set; }
    }

    private sealed class CatalogIdleServer : IBoulderServer
    {
        private readonly ICommandRegistry _commands;

        public CatalogIdleServer(ICommandRegistry commands) => _commands = commands;

        public string Version => "0.6.0-test";
        public string EngineName => "CatalogTest";
        public bool IsRunning => true;
        public int MaxPlayers => 8;
        public IReadOnlyList<IBoulderPlayer> OnlinePlayers => Array.Empty<IBoulderPlayer>();
        public IBoulderPlayer? GetPlayer(int index) => null;
        public IBoulderPlayer? FindPlayerByName(string nameOrPartial) => null;
        public void Broadcast(string message, RgbaColor? color = null) { }
        public ValueTask<bool> ExecuteCommandAsync(ICommandSender sender, string rawCommand, CancellationToken ct = default) =>
            _commands.DispatchAsync(sender, rawCommand, ct);
        public void RunOnMainThread(Action action) => action();
        public WorldSummary GetWorldSummary() => new("CatalogTest", 4200, 1200, false, true, 0, 2100, 300);
        public ServerMetricsSnapshot GetMetricsSnapshot() => throw new NotSupportedException();
        public ValueTask SaveWorldAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
        public void RequestShutdown(string reason = "") { }
    }
}
