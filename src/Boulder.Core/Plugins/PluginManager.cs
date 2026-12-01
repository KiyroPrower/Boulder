using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Boulder.Core.Scheduling;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Services;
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
    int ReloadCount);

/// <summary>
/// Manages isolated, collectible, hot-reloadable Boulder plugins with automatic resource cleanup
/// and zero Windows DLL file locking (shadow-copy stream loading).
/// </summary>
public sealed class PluginManager : IAsyncDisposable
{
    private readonly IBoulderServer _server;
    private readonly IEventBus _events;
    private readonly ICommandRegistry _commands;
    private readonly PacketPipeline _packets;
    private readonly IPermissionService _permissions;
    private readonly IRegionService _regions;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<PluginManager> _logger;
    private readonly PluginScheduler _scheduler;
    private readonly string _pluginsDirectory;
    private readonly ConcurrentDictionary<string, PluginSlot> _slots = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private static readonly JsonSerializerOptions PluginConfigJson = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private sealed class PluginSlot
    {
        public required PluginMetadata Metadata { get; init; }
        public required string AssemblyPath { get; init; }
        public required PluginLoadContext LoadContext { get; init; }
        public required IBoulderPlugin Instance { get; init; }
        public required ServiceProvider ServiceProvider { get; init; }
        public required DateTimeOffset LoadedAtUtc { get; init; }
        public required int ReloadCount { get; init; }
    }

    private sealed class ScopedPluginContext : IPluginContext
    {
        private readonly PluginManager _manager;

        public ScopedPluginContext(
            PluginManager manager,
            PluginMetadata metadata,
            IServiceProvider services,
            ILogger logger,
            string dataDirectory)
        {
            _manager = manager;
            Metadata = metadata;
            Services = services;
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
        public ILogger Logger { get; }
        public string DataDirectory { get; }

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

            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), PluginConfigJson) ?? new T();
        }

        public void SaveConfig<T>(T config, string fileName = "config.json") where T : class
        {
            Directory.CreateDirectory(DataDirectory);
            string path = Path.Combine(DataDirectory, fileName);
            File.WriteAllText(path, JsonSerializer.Serialize(config, PluginConfigJson));
        }

        public IDisposable RunEvery(TimeSpan interval, Action action) =>
            _manager._scheduler.RunEvery(Metadata.Id, interval, action);

        public IDisposable RunAfter(TimeSpan delay, Action action) =>
            _manager._scheduler.RunAfter(Metadata.Id, delay, action);
    }

    public PluginManager(
        string pluginsDirectory,
        IBoulderServer server,
        IEventBus events,
        ICommandRegistry commands,
        PacketPipeline packets,
        IPermissionService permissions,
        IRegionService regions,
        ILoggerFactory loggerFactory)
    {
        _pluginsDirectory = Path.GetFullPath(pluginsDirectory);
        _server = server;
        _events = events;
        _commands = commands;
        _packets = packets;
        _permissions = permissions;
        _regions = regions;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<PluginManager>();
        _scheduler = new PluginScheduler(server);
        Directory.CreateDirectory(_pluginsDirectory);
    }

    public string PluginsDirectory => _pluginsDirectory;

    public IReadOnlyList<LoadedPluginInfo> GetLoadedPlugins() =>
        _slots.Values
            .OrderBy(s => s.Metadata.Name, StringComparer.OrdinalIgnoreCase)
            .Select(ToInfo)
            .ToArray();

    public async Task<int> LoadAllFromDirectoryAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_pluginsDirectory))
        {
            return 0;
        }

        int loaded = 0;
        foreach (string dllPath in Directory.EnumerateFiles(_pluginsDirectory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            string fileName = Path.GetFileName(dllPath);
            if (fileName.StartsWith("Boulder.Sdk", StringComparison.OrdinalIgnoreCase) ||
                fileName.StartsWith("Boulder.Protocol", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                LoadedPluginInfo? info = await LoadPluginAsync(dllPath, ct).ConfigureAwait(false);
                if (info is not null)
                {
                    loaded++;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load plugin assembly '{Path}'.", dllPath);
            }
        }

        return loaded;
    }

    public async Task<LoadedPluginInfo?> LoadPluginAsync(string dllPath, CancellationToken ct = default)
    {
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await LoadPluginCoreAsync(Path.GetFullPath(dllPath), reloadCount: 0, ct).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    /// <summary>
    /// Hot-reloads a running plugin in place: cleanly disables and unloads its collectible ALC,
    /// frees memory, re-reads the updated DLL bytes from disk, and re-enables it without restarting the server!
    /// </summary>
    public async Task<(bool Success, LoadedPluginInfo? Plugin, string Message)> HotReloadPluginAsync(
        string pluginId,
        CancellationToken ct = default)
    {
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_slots.TryGetValue(pluginId, out PluginSlot? existing))
            {
                return (false, null, $"Plugin '{pluginId}' is not currently loaded.");
            }

            string path = existing.AssemblyPath;
            int nextReload = existing.ReloadCount + 1;

            if (!File.Exists(path))
            {
                return (false, null, $"Plugin file no longer exists on disk: {path}");
            }

            WeakReference alcWeakRef = await UnloadSlotLockedAsync(existing, ct).ConfigureAwait(false);
            bool collected = WaitForAlcCollection(alcWeakRef);

            LoadedPluginInfo? reloaded = await LoadPluginCoreAsync(path, nextReload, ct).ConfigureAwait(false);
            if (reloaded is null)
            {
                return (false, null, $"Plugin '{pluginId}' failed to reload from '{path}'.");
            }

            string gcNote = collected ? "old ALC collected cleanly" : "old ALC scheduled for GC";
            _logger.LogInformation("Hot-reloaded plugin '{Id}' v{Version} (reload #{Count}, {GcNote}).",
                reloaded.Id, reloaded.Version, reloaded.ReloadCount, gcNote);

            return (true, reloaded, $"Hot-reloaded '{reloaded.Name}' v{reloaded.Version} (#{reloaded.ReloadCount}, {gcNote}).");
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
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_slots.TryGetValue(pluginId, out PluginSlot? slot))
            {
                return (false, false, $"Plugin '{pluginId}' is not loaded.");
            }

            WeakReference alcRef = await UnloadSlotLockedAsync(slot, ct).ConfigureAwait(false);
            bool collected = WaitForAlcCollection(alcRef);
            return (true, collected, $"Unloaded plugin '{slot.Metadata.Name}' (ALC collected: {collected}).");
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<LoadedPluginInfo?> LoadPluginCoreAsync(string fullPath, int reloadCount, CancellationToken ct)
    {
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Plugin assembly not found.", fullPath);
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

        Type? pluginType = assembly
            .GetTypes()
            .FirstOrDefault(t => !t.IsAbstract && !t.IsInterface && typeof(IBoulderPlugin).IsAssignableFrom(t));

        if (pluginType is null)
        {
            alc.Unload();
            return null;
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
        services.AddSingleton(_loggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        instance.ConfigureServices(services);
        ServiceProvider provider = services.BuildServiceProvider();

        string dataDir = Path.Combine(_pluginsDirectory, "data", meta.Id);
        Directory.CreateDirectory(dataDir);
        ILogger pluginLogger = _loggerFactory.CreateLogger($"Plugin.{meta.Id}");
        var context = new ScopedPluginContext(this, meta, provider, pluginLogger, dataDir);

        try
        {
            await instance.OnEnableAsync(context, ct).ConfigureAwait(false);
        }
        catch
        {
            CleanupOwnerResources(meta.Id);
            await provider.DisposeAsync().ConfigureAwait(false);
            alc.Unload();
            throw;
        }

        var slot = new PluginSlot
        {
            Metadata = meta,
            AssemblyPath = fullPath,
            LoadContext = alc,
            Instance = instance,
            ServiceProvider = provider,
            LoadedAtUtc = DateTimeOffset.UtcNow,
            ReloadCount = reloadCount
        };

        _slots[meta.Id] = slot;
        _logger.LogInformation("Loaded plugin '{Name}' ({Id}) v{Version} by {Author}.",
            meta.Name, meta.Id, meta.Version, meta.Author);
        return ToInfo(slot);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference> UnloadSlotLockedAsync(PluginSlot slot, CancellationToken ct)
    {
        _slots.TryRemove(slot.Metadata.Id, out _);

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
        return weakRef;
    }

    private void CleanupOwnerResources(string ownerId)
    {
        int cmds = _commands.UnregisterOwner(ownerId);
        int evts = _events.UnsubscribeOwner(ownerId);
        int mws = _packets.UnregisterOwner(ownerId);
        int jobs = _scheduler.CancelOwner(ownerId);
        _logger.LogInformation("Cleaned up resources for '{OwnerId}': {Cmds} cmd(s), {Evts} event(s), {Mws} packet middleware(s), {Jobs} timer(s).",
            ownerId, cmds, evts, mws, jobs);
    }

    private static bool WaitForAlcCollection(WeakReference weakRef)
    {
        for (int i = 0; i < 3 && weakRef.IsAlive; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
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
        s.ReloadCount);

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
