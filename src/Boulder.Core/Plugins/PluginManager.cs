using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Boulder.Core.Scheduling;
using Boulder.Core.Services;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Services;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Plugins;

public sealed record LoadedPluginInfo(
    string Id,
    string Name,
    string Version,
    string Author,
    string Description,
    string AssemblyPath,
    DateTimeOffset LoadedAtUtc,
    int ReloadCount,
    PluginLifecycleState State = PluginLifecycleState.Enabled);

/// <summary>
/// Manages isolated, collectible, hot-reloadable Boulder plugins with formal lifecycle states,
/// plugin.json manifest validation, topological dependency resolution, cross-plugin services,
/// per-plugin isolated storage, and zero Windows DLL file locking.
/// </summary>
public sealed class PluginManager : IAsyncDisposable
{
    private readonly IBoulderServer _server;
    private readonly IEventBus _events;
    private readonly ICommandRegistry _commands;
    private readonly PacketPipeline _packets;
    private readonly IPermissionService _permissions;
    private readonly IRegionService _regions;
    private readonly IServiceRegistry _sharedServices;
    private readonly PluginStorageRepository? _storageRepo;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<PluginManager> _logger;
    private readonly PluginScheduler _scheduler;
    private readonly string _pluginsDirectory;
    private readonly ConcurrentDictionary<string, PluginSlot> _slots = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, PluginDiagnostic> _diagnostics = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private sealed class PluginSlot
    {
        public required PluginMetadata Metadata { get; init; }
        public required PluginManifest? Manifest { get; init; }
        public required string AssemblyPath { get; init; }
        public required PluginLoadContext LoadContext { get; init; }
        public required IBoulderPlugin Instance { get; init; }
        public required ServiceProvider ServiceProvider { get; init; }
        public required DateTimeOffset LoadedAtUtc { get; init; }
        public required int ReloadCount { get; init; }
        public PluginLifecycleState State { get; set; }
    }

    private sealed class ScopedPluginContext : IPluginContext
    {
        private readonly PluginManager _manager;
        // Per plugin instance: a JsonSerializerOptions caches metadata for every type it serializes, so a shared
        // static one would keep the plugin's config types, and with them its AssemblyLoadContext, alive.
        private readonly JsonSerializerOptions _configJson = new(JsonOpts);

        public ScopedPluginContext(
            PluginManager manager,
            PluginMetadata metadata,
            IServiceProvider services,
            IPluginStorage storage,
            ILogger logger,
            string dataDirectory)
        {
            _manager = manager;
            Metadata = metadata;
            Services = services;
            Storage = storage;
            Logger = logger;
            DataDirectory = dataDirectory;
        }

        public PluginMetadata Metadata { get; }
        public IServiceProvider Services { get; }
        public IBoulderServer Server => _manager._server;
        public IEventBus Events => _manager._events;
        public ICommandRegistry Commands => _manager._commands;
        public PacketPipeline Packets => _manager._packets;
        public IPermissionService Permissions => _manager._permissions;
        public IRegionService Regions => _manager._regions;
        public IServiceRegistry SharedServices => _manager._sharedServices;
        public IPluginStorage Storage { get; }
        public ILogger Logger { get; }
        public string DataDirectory { get; }

        public void ExposeService<TService>(TService service) where TService : class =>
            _manager._sharedServices.Register(Metadata.Id, service);

        public TService? GetPluginService<TService>() where TService : class =>
            _manager._sharedServices.TryResolve<TService>(out TService? svc) ? svc : null;

        public void RegisterCommands(object commandModule) =>
            _manager._commands.RegisterModule(Metadata.Id, commandModule);

        public void Subscribe<TEvent>(Action<TEvent> handler, EventPriority priority = EventPriority.Normal)
            where TEvent : BoulderEvent =>
            _manager._events.Subscribe(Metadata.Id, handler, priority);

        public void UsePacketMiddleware(IPacketMiddleware middleware)
        {
            if (!string.Equals(middleware.OwnerId, Metadata.Id, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Packet middleware OwnerId '{middleware.OwnerId}' must match plugin Id '{Metadata.Id}'.");
            }

            _manager._packets.Register(middleware);
        }

        public T LoadConfig<T>(string fileName = "config.json") where T : class, new()
        {
            string path = Path.Combine(DataDirectory, fileName);
            if (!File.Exists(path))
            {
                var created = new T();
                SaveConfig(created, fileName);
                return created;
            }

            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), _configJson) ?? new T();
        }

        public void SaveConfig<T>(T config, string fileName = "config.json") where T : class
        {
            Directory.CreateDirectory(DataDirectory);
            string path = Path.Combine(DataDirectory, fileName);
            File.WriteAllText(path, JsonSerializer.Serialize(config, _configJson));
        }

        public IDisposable RunEvery(TimeSpan interval, Action action) =>
            _manager._scheduler.RunEvery(Metadata.Id, interval, action);

        public IDisposable RunAfter(TimeSpan delay, Action action) =>
            _manager._scheduler.RunAfter(Metadata.Id, delay, action);
    }

    private sealed class InMemoryPluginStorage : IPluginStorage
    {
        private readonly ConcurrentDictionary<string, string> _map = new(StringComparer.Ordinal);
        public InMemoryPluginStorage(string pluginId) => PluginId = pluginId;
        public string PluginId { get; }
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) =>
            Task.FromResult(_map.TryGetValue(key, out string? j) ? JsonSerializer.Deserialize<T>(j) : default);
        public Task SetAsync<T>(string key, T value, CancellationToken ct = default)
        {
            _map[key] = JsonSerializer.Serialize(value);
            return Task.CompletedTask;
        }
        public Task<bool> DeleteAsync(string key, CancellationToken ct = default) =>
            Task.FromResult(_map.TryRemove(key, out _));
        public Task<IReadOnlyList<string>> ListKeysAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>(_map.Keys.OrderBy(k => k).ToArray());
    }

    public PluginManager(
        string pluginsDirectory,
        IBoulderServer server,
        IEventBus events,
        ICommandRegistry commands,
        PacketPipeline packets,
        IPermissionService permissions,
        IRegionService regions,
        ILoggerFactory loggerFactory,
        IServiceRegistry? sharedServices = null,
        PluginStorageRepository? storageRepo = null)
    {
        _pluginsDirectory = Path.GetFullPath(pluginsDirectory);
        _server = server;
        _events = events;
        _commands = commands;
        _packets = packets;
        _permissions = permissions;
        _regions = regions;
        _sharedServices = sharedServices ?? new PluginServiceRegistry();
        _storageRepo = storageRepo;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<PluginManager>();
        _scheduler = new PluginScheduler(server);
        Directory.CreateDirectory(_pluginsDirectory);
    }

    private readonly List<Boulder.Sdk.Diagnostics.IOwnerResourceCleaner> _cleaners = new();
    private readonly object _cleanersSync = new();

    /// <summary>Registers an API 2.0 subsystem to be cleaned for a plugin on every unload/reload.</summary>
    public void RegisterCleaner(Boulder.Sdk.Diagnostics.IOwnerResourceCleaner cleaner)
    {
        ArgumentNullException.ThrowIfNull(cleaner);
        lock (_cleanersSync)
        {
            _cleaners.Add(cleaner);
        }
    }

    private readonly List<(Type Contract, object Instance)> _hostServices = new();

    /// <summary>Makes a host singleton resolvable through every plugin's <c>IPluginContext.Services</c>.</summary>
    public void AddHostService<T>(T instance) where T : class => _hostServices.Add((typeof(T), instance));

    /// <summary>When set, plugins whose manifest or attribute requirements are unmet are refused.</summary>
    public Boulder.Sdk.Versioning.IEngineCapabilityRegistry? Capabilities { get; set; }

    private void EnsureCompatible(string pluginName, Boulder.Sdk.Versioning.PluginCompatibilityDeclaration declaration)
    {
        if (Capabilities?.Validate(declaration) is { IsCompatible: false } result)
        {
            throw new InvalidOperationException($"Plugin '{pluginName}' is incompatible with this server: {result.FailureReason}");
        }
    }

    /// <summary>Owner-scoped scheduler shared with <c>IGameThreadDispatcher</c>.</summary>
    public PluginScheduler Scheduler => _scheduler;

    public string PluginsDirectory => _pluginsDirectory;
    public IServiceRegistry SharedServices => _sharedServices;

    public IReadOnlyList<LoadedPluginInfo> GetLoadedPlugins() =>
        _slots.Values
            .OrderBy(s => s.Metadata.Name, StringComparer.OrdinalIgnoreCase)
            .Select(ToInfo)
            .ToArray();

    public IReadOnlyList<PluginDiagnostic> GetDiagnostics() =>
        _diagnostics.Values
            .OrderBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>
    /// Discovers both manifest-based plugins (plugins/&lt;dir&gt;/plugin.json) and standalone single-file DLLs
    /// (plugins/*.dll), validates manifests, resolves topological dependency order, and enables each cleanly.
    /// </summary>
    public async Task<int> LoadAllFromDirectoryAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_pluginsDirectory))
        {
            return 0;
        }

        List<DiscoveredPlugin> discovered = DiscoverPlugins(_pluginsDirectory);
        DependencyResolutionResult resolved = PluginDependencyResolver.Resolve(discovered);

        foreach (PluginDiagnostic fail in resolved.Failures)
        {
            _diagnostics[fail.Id] = fail;
            _logger.LogError("Plugin '{Id}' rejected during validation/dependency resolution: {Reason}", fail.Id, fail.ErrorMessage);
        }

        int loaded = 0;
        foreach (DiscoveredPlugin item in resolved.OrderedPlugins)
        {
            try
            {
                LoadedPluginInfo? info = await LoadPluginAsync(item.AssemblyPath, item.Manifest, ct).ConfigureAwait(false);
                if (info is not null)
                {
                    loaded++;
                }
            }
            catch (Exception ex)
            {
                string id = string.IsNullOrWhiteSpace(item.Manifest.Id)
                    ? Path.GetFileNameWithoutExtension(item.AssemblyPath)
                    : item.Manifest.Id;
                _diagnostics[id] = new PluginDiagnostic(
                    id, item.Manifest.Name, item.Manifest.Version,
                    PluginLifecycleState.Failed, item.AssemblyPath,
                    item.Manifest.Dependencies, 0, ex.Message);
                _logger.LogError(ex, "Isolated failure while loading plugin '{Id}' from '{Path}'. Server continues safely.", id, item.AssemblyPath);
            }
        }

        return loaded;
    }

    public static List<DiscoveredPlugin> DiscoverPlugins(string pluginsDirectory)
    {
        var results = new List<DiscoveredPlugin>();
        var handledDlls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Subdirectory manifest plugins: plugins/<folder>/plugin.json
        foreach (string manifestPath in Directory.EnumerateFiles(pluginsDirectory, "plugin.json", SearchOption.AllDirectories))
        {
            string? parentDir = Path.GetDirectoryName(manifestPath);
            if (parentDir is null || parentDir.Contains($"{Path.DirectorySeparatorChar}data{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                PluginManifest? manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(manifestPath), JsonOpts);
                if (manifest is null) continue;

                string entryDll = string.IsNullOrWhiteSpace(manifest.EntryAssembly)
                    ? Directory.EnumerateFiles(parentDir, "*.dll").FirstOrDefault() ?? string.Empty
                    : Path.Combine(parentDir, manifest.EntryAssembly);

                string fullDll = string.IsNullOrEmpty(entryDll) ? string.Empty : Path.GetFullPath(entryDll);
                if (!string.IsNullOrEmpty(fullDll)) handledDlls.Add(fullDll);
                results.Add(new DiscoveredPlugin(manifest, fullDll, manifestPath));
            }
            catch (Exception ex)
            {
                var broken = new PluginManifest { Id = Path.GetFileName(parentDir), Name = Path.GetFileName(parentDir) };
                results.Add(new DiscoveredPlugin(broken, manifestPath, $"Malformed plugin.json: {ex.Message}"));
            }
        }

        // 2. Standalone top-level DLLs (plugins/*.dll)
        foreach (string dllPath in Directory.EnumerateFiles(pluginsDirectory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            string fullDll = Path.GetFullPath(dllPath);
            if (handledDlls.Contains(fullDll))
            {
                continue;
            }

            string fileName = Path.GetFileName(dllPath);
            if (fileName.StartsWith("Boulder.Sdk", StringComparison.OrdinalIgnoreCase) ||
                fileName.StartsWith("Boulder.Protocol", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string sidecarManifest = Path.ChangeExtension(fullDll, ".plugin.json");
            PluginManifest manifest;
            if (File.Exists(sidecarManifest))
            {
                manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(sidecarManifest), JsonOpts)
                           ?? SynthesizeManifest(fullDll);
            }
            else
            {
                manifest = SynthesizeManifest(fullDll);
            }

            results.Add(new DiscoveredPlugin(manifest, fullDll, File.Exists(sidecarManifest) ? sidecarManifest : null));
        }

        return results;
    }

    private static PluginManifest SynthesizeManifest(string dllPath)
    {
        string baseName = Path.GetFileNameWithoutExtension(dllPath);
        return new PluginManifest
        {
            Id = baseName,
            Name = baseName,
            EntryAssembly = Path.GetFileName(dllPath),
            ApiVersion = PluginManifest.CurrentApiVersion
        };
    }

    public Task<LoadedPluginInfo?> LoadPluginAsync(string dllPath, CancellationToken ct = default) =>
        LoadPluginAsync(dllPath, manifest: null, ct);

    public async Task<LoadedPluginInfo?> LoadPluginAsync(string dllPath, PluginManifest? manifest, CancellationToken ct = default)
    {
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await LoadPluginCoreAsync(Path.GetFullPath(dllPath), manifest, reloadCount: 0, ct).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    // Collection is measured here, after the *LockedAsync helpers have returned. Only they hold the plugin
    // slot; measuring while one of their frames is alive reports a leak that does not exist.
    public async Task<(bool Success, LoadedPluginInfo? Plugin, string Message)> HotReloadPluginAsync(
        string pluginId,
        CancellationToken ct = default)
    {
        (LoadedPluginInfo? reloaded, WeakReference? old, string? error) =
            await ReloadLockedAsync(pluginId, ct).ConfigureAwait(false);
        if (reloaded is null || old is null)
        {
            return (false, null, error!);
        }

        bool collected = await WaitForAlcCollectionAsync(old).ConfigureAwait(false);
        string gcNote = collected ? "old ALC collected cleanly" : "old ALC still referenced";
        _logger.LogInformation("Hot-reloaded plugin '{Id}' v{Version} (reload #{Count}, {GcNote}).",
            reloaded.Id, reloaded.Version, reloaded.ReloadCount, gcNote);

        return (true, reloaded, $"Hot-reloaded '{reloaded.Name}' v{reloaded.Version} (#{reloaded.ReloadCount}, {gcNote}).");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<(LoadedPluginInfo? Plugin, WeakReference? OldContext, string? Error)> ReloadLockedAsync(
        string pluginId,
        CancellationToken ct)
    {
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_slots.TryGetValue(pluginId, out PluginSlot? existing))
            {
                return (null, null, $"Plugin '{pluginId}' is not currently loaded.");
            }

            string path = existing.AssemblyPath;
            PluginManifest? manifest = existing.Manifest;
            int nextReload = existing.ReloadCount + 1;

            if (!File.Exists(path))
            {
                return (null, null, $"Plugin file no longer exists on disk: {path}");
            }

            WeakReference old = await UnloadSlotLockedAsync(existing, ct).ConfigureAwait(false);
            LoadedPluginInfo? reloaded = await LoadPluginCoreAsync(path, manifest, nextReload, ct).ConfigureAwait(false);
            return reloaded is null
                ? (null, null, $"Plugin '{pluginId}' failed to reload from '{path}'.")
                : (reloaded, old, null);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task<(bool Success, bool ContextCollected, string Message)> UnloadPluginAsync(
        string pluginId,
        CancellationToken ct = default)
    {
        (string? name, WeakReference? context) = await UnloadByIdLockedAsync(pluginId, ct).ConfigureAwait(false);
        if (context is null)
        {
            return (false, false, $"Plugin '{pluginId}' is not loaded.");
        }

        bool collected = await WaitForAlcCollectionAsync(context).ConfigureAwait(false);
        return (true, collected, $"Unloaded plugin '{name}' (ALC collected: {collected}).");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<(string? Name, WeakReference? Context)> UnloadByIdLockedAsync(string pluginId, CancellationToken ct)
    {
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_slots.TryGetValue(pluginId, out PluginSlot? slot))
            {
                return (null, null);
            }

            string name = slot.Metadata.Name;
            return (name, await UnloadSlotLockedAsync(slot, ct).ConfigureAwait(false));
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<LoadedPluginInfo?> LoadPluginCoreAsync(
        string fullPath,
        PluginManifest? manifest,
        int reloadCount,
        CancellationToken ct)
    {
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Plugin assembly not found.", fullPath);
        }

        if (manifest is not null)
        {
            // Checked before the assembly loads, so nothing from an incompatible plugin runs.
            EnsureCompatible(manifest.Id, new Boulder.Sdk.Versioning.PluginCompatibilityDeclaration(
                manifest.ApiVersion, manifest.SupportedTerrariaVersions, manifest.RequiredCapabilities));
        }

        var alc = new PluginLoadContext(fullPath);
        Assembly assembly;
        try
        {
            byte[] dllBytes = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
            string pdbPath = Path.ChangeExtension(fullPath, ".pdb");
            using var dllStream = new MemoryStream(dllBytes);
            if (File.Exists(pdbPath))
            {
                byte[] pdbBytes = await File.ReadAllBytesAsync(pdbPath, ct).ConfigureAwait(false);
                using var pdbStream = new MemoryStream(pdbBytes);
                assembly = alc.LoadFromStream(dllStream, pdbStream);
            }
            else
            {
                assembly = alc.LoadFromStream(dllStream);
            }
        }
        catch
        {
            alc.Unload();
            throw;
        }

        Type? pluginType = !string.IsNullOrWhiteSpace(manifest?.EntryType)
            ? assembly.GetType(manifest.EntryType)
            : assembly.GetTypes().FirstOrDefault(t => !t.IsAbstract && !t.IsInterface && typeof(IBoulderPlugin).IsAssignableFrom(t));

        if (pluginType is null || !typeof(IBoulderPlugin).IsAssignableFrom(pluginType))
        {
            alc.Unload();
            return null;
        }

        if (pluginType.GetCustomAttribute<Boulder.Sdk.Versioning.PluginCompatibilityAttribute>() is { } requirement)
        {
            try
            {
                EnsureCompatible(pluginType.Name, requirement.ToDeclaration());
            }
            catch
            {
                alc.Unload();
                throw;
            }
        }

        var instance = (IBoulderPlugin)Activator.CreateInstance(pluginType)!;
        PluginMetadata meta = instance.Metadata;
        if (string.IsNullOrWhiteSpace(meta.Id))
        {
            alc.Unload();
            throw new InvalidOperationException($"Plugin type '{pluginType.FullName}' has an empty Metadata.Id.");
        }

        if (_slots.ContainsKey(meta.Id))
        {
            alc.Unload();
            throw new InvalidOperationException($"A plugin with ID '{meta.Id}' is already loaded.");
        }

        var services = new ServiceCollection();
        services.AddSingleton(_server);
        services.AddSingleton(_events);
        services.AddSingleton(_commands);
        services.AddSingleton(_packets);
        services.AddSingleton(_permissions);
        services.AddSingleton(_regions);
        services.AddSingleton(_sharedServices);
        services.AddSingleton(_loggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        foreach ((Type contract, object hostService) in _hostServices)
        {
            services.AddSingleton(contract, hostService);
        }

        instance.ConfigureServices(services);
        ServiceProvider provider = services.BuildServiceProvider();

        string configsRoot = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(_pluginsDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))) ?? _pluginsDirectory,
            "configs");
        string dataDir = Path.Combine(configsRoot, ResolveConfigFolderName(meta.Id));
        Directory.CreateDirectory(dataDir);
        IPluginStorage storage = _storageRepo is not null
            ? _storageRepo.CreateScoped(meta.Id)
            : new InMemoryPluginStorage(meta.Id);

        ILogger pluginLogger = _loggerFactory.CreateLogger($"Plugin.{meta.Id}");
        var context = new ScopedPluginContext(this, meta, provider, storage, pluginLogger, dataDir);

        SetDiagnostic(meta, PluginLifecycleState.Initialized, fullPath, manifest, reloadCount, null);

        try
        {
            await instance.OnEnableAsync(context, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CleanupOwnerResources(meta.Id);
            await provider.DisposeAsync().ConfigureAwait(false);
            alc.Unload();
            SetDiagnostic(meta, PluginLifecycleState.Failed, fullPath, manifest, reloadCount, ex.Message);
            throw;
        }

        var slot = new PluginSlot
        {
            Metadata = meta,
            Manifest = manifest,
            AssemblyPath = fullPath,
            LoadContext = alc,
            Instance = instance,
            ServiceProvider = provider,
            LoadedAtUtc = DateTimeOffset.UtcNow,
            ReloadCount = reloadCount,
            State = PluginLifecycleState.Enabled
        };

        _slots[meta.Id] = slot;
        SetDiagnostic(meta, PluginLifecycleState.Enabled, fullPath, manifest, reloadCount, null);
        _logger.LogInformation("Loaded plugin '{Name}' ({Id}) v{Version} by {Author}.",
            meta.Name, meta.Id, meta.Version, meta.Author);
        return ToInfo(slot);
    }

    internal static string ResolveConfigFolderName(string pluginId)
    {
        if (pluginId.StartsWith("boulder.catalog.", StringComparison.OrdinalIgnoreCase))
        {
            return pluginId["boulder.catalog.".Length..];
        }

        if (pluginId.StartsWith("boulder.official.", StringComparison.OrdinalIgnoreCase))
        {
            return pluginId["boulder.official.".Length..];
        }

        return pluginId.StartsWith("boulder.", StringComparison.OrdinalIgnoreCase)
            ? pluginId["boulder.".Length..]
            : pluginId;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference> UnloadSlotLockedAsync(PluginSlot slot, CancellationToken ct)
    {
        _slots.TryRemove(slot.Metadata.Id, out _);
        slot.State = PluginLifecycleState.Disabled;

        try
        {
            await slot.Instance.OnDisableAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in OnDisableAsync for plugin '{Id}'. Continuing unload.", slot.Metadata.Id);
        }

        CleanupOwnerResources(slot.Metadata.Id);
        await slot.ServiceProvider.DisposeAsync().ConfigureAwait(false);

        var weakRef = new WeakReference(slot.LoadContext, trackResurrection: true);
        slot.LoadContext.Unload();
        slot.State = PluginLifecycleState.Unloaded;
        SetDiagnostic(slot.Metadata, PluginLifecycleState.Unloaded, slot.AssemblyPath, slot.Manifest, slot.ReloadCount, null);
        return weakRef;
    }

    private void CleanupOwnerResources(string ownerId)
    {
        int cmds = _commands.UnregisterOwner(ownerId);
        int evts = _events.UnsubscribeOwner(ownerId);
        int mws = _packets.UnregisterOwner(ownerId);
        int jobs = _scheduler.CancelOwner(ownerId);
        int svcs = _sharedServices.UnregisterOwner(ownerId);
        Boulder.Sdk.Diagnostics.IOwnerResourceCleaner[] cleaners;
        lock (_cleanersSync)
        {
            cleaners = _cleaners.ToArray();
        }

        foreach (Boulder.Sdk.Diagnostics.IOwnerResourceCleaner cleaner in cleaners)
        {
            try
            {
                int n = cleaner.CleanupOwner(ownerId);
                if (n > 0)
                {
                    _logger.LogInformation("Cleaned up {Count} {Resource} for '{OwnerId}'.", n, cleaner.ResourceName, ownerId);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Cleanup of {Resource} for '{OwnerId}' failed; continuing unload.", cleaner.ResourceName, ownerId);
            }
        }
        _logger.LogInformation(
            "Cleaned up resources for '{OwnerId}': {Cmds} cmd(s), {Evts} event(s), {Mws} middleware(s), {Jobs} timer(s), {Svcs} shared service(s).",
            ownerId, cmds, evts, mws, jobs, svcs);
    }

    private void SetDiagnostic(
        PluginMetadata meta,
        PluginLifecycleState state,
        string path,
        PluginManifest? manifest,
        int reloadCount,
        string? error)
    {
        _diagnostics[meta.Id] = new PluginDiagnostic(
            meta.Id,
            meta.Name,
            meta.Version.ToString(),
            state,
            path,
            manifest?.Dependencies ?? meta.Dependencies ?? Array.Empty<string>(),
            reloadCount,
            error);
    }

    private async Task<bool> WaitForAlcCollectionAsync(WeakReference weakRef)
    {
        // Leave the unload call stack first: its frames can still hold the plugin instance.
        await Task.Yield();
        ClearSerializerCaches();
        return CollectUntilDead(weakRef);
    }

    // System.Text.Json shares reflection metadata between equal options and keeps member accessors in a static
    // cache, both of which pin a plugin's config types. The runtime's own hot-reload hook is the only way to
    // drop them. It is internal: if a .NET update removes it, unload still works but collection is delayed.
    private static readonly MethodInfo? ClearJsonCache = typeof(JsonSerializer).Assembly
        .GetType("System.Text.Json.JsonSerializerOptionsUpdateHandler")
        ?.GetMethod("ClearCache", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    private void ClearSerializerCaches()
    {
        if (ClearJsonCache is null)
        {
            _logger.LogWarning("This .NET runtime has no System.Text.Json cache reset; unloaded plugins that serialize their own types may stay in memory.");
            return;
        }

        ClearJsonCache.Invoke(null, new object?[] { null });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CollectUntilDead(WeakReference weakRef)
    {
        for (int i = 0; i < 10 && weakRef.IsAlive; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: i >= 2, compacting: i >= 3);
            GC.WaitForPendingFinalizers();
        }

        return !weakRef.IsAlive;
    }

    private static LoadedPluginInfo ToInfo(PluginSlot s) => new(
        s.Metadata.Id,
        s.Metadata.Name,
        s.Metadata.Version.ToString(),
        s.Metadata.Author,
        s.Metadata.Description,
        s.AssemblyPath,
        s.LoadedAtUtc,
        s.ReloadCount,
        s.State);

    public async ValueTask DisposeAsync()
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (PluginSlot slot in _slots.Values.ToArray())
            {
                await UnloadSlotLockedAsync(slot, CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            _scheduler.Dispose();
            _lifecycleLock.Release();
            _lifecycleLock.Dispose();
        }
    }
}
