using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using Boulder.Core.Configuration;
using Boulder.Sdk;
using Microsoft.Extensions.Logging;

namespace Boulder.Engine.Otapi;

/// <summary>
/// Optional zero-compile-dependency runtime bridge that allows Boulder to host existing
/// TShock 6.x / TSAPI plugins from ServerPlugins/ inside the same OTAPI 3.3.14 process,
/// while Boulder owns the host bootstrap, Packet Firewall, 60 TPS Profiler, Async WAL DB,
/// Native Hot-Reloadable Plugins, and Live Web Admin Dashboard.
/// </summary>
public sealed class TShockCompatBridge : IDisposable
{
    private readonly BoulderConfig.CompatSettings _settings;
    private readonly ILogger<TShockCompatBridge> _logger;
    private Assembly? _tsapiAssembly;
    private Type? _serverApiType;
    private FieldInfo? _tshockPlayersField;
    private bool _tshockPlayersLookupDone;
    private bool _attached;
    private bool _resolverInstalled;

    public TShockCompatBridge(BoulderConfig.CompatSettings settings, ILogger<TShockCompatBridge> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public bool IsActive => _attached;

    public bool TryAttachBeforeLaunch(string[] args)
    {
        if (!_settings.EnableTShockPluginBridge)
        {
            return false;
        }

        string baseDir = AppContext.BaseDirectory;
        string tsapiPath = Path.IsPathRooted(_settings.TsapiAssemblyPath)
            ? _settings.TsapiAssemblyPath
            : Path.Combine(baseDir, _settings.TsapiAssemblyPath);

        if (!File.Exists(tsapiPath))
        {
            _logger.LogWarning("TShock Compat Bridge enabled, but TSAPI assembly was not found at '{Path}'. Continuing in pure Boulder mode.", tsapiPath);
            return false;
        }

        InstallAssemblyResolver(baseDir);

        try
        {
            _tsapiAssembly = Assembly.LoadFrom(tsapiPath);
            Type? programType = _tsapiAssembly.GetType("TerrariaApi.Server.Program");
            _serverApiType = _tsapiAssembly.GetType("TerrariaApi.Server.ServerApi");

            if (programType is null || _serverApiType is null)
            {
                _logger.LogError("Could not locate TerrariaApi.Server.Program / ServerApi in '{Path}'.", tsapiPath);
                return false;
            }

            // Mirror TerrariaApi.Server.Program.Main's exact 3 pre-launch steps
            MethodInfo? prepareSavePath = programType.GetMethod("PrepareSavePath", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            prepareSavePath?.Invoke(null, new object[] { args });

            MethodInfo? initInternals = programType.GetMethod("InitialiseInternals", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            initInternals?.Invoke(null, null);

            PropertyInfo? hooksProp = _serverApiType.GetProperty("Hooks", BindingFlags.Static | BindingFlags.Public);
            object? hookManager = hooksProp?.GetValue(null);
            MethodInfo? attachMethod = hookManager?.GetType().GetMethod("AttachOTAPIHooks", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (attachMethod is null)
            {
                _logger.LogError("Could not locate HookManager.AttachOTAPIHooks.");
                return false;
            }

            attachMethod.Invoke(hookManager, new object[] { args });
            _attached = true;
            _logger.LogInformation("Boulder TShock 6.x Plugin Compatibility Bridge active (hosting legacy plugins from '{Dir}').",
                _settings.LegacyPluginsDirectory);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize Boulder TShock Compat Bridge. Continuing in pure Boulder mode.");
            return false;
        }
    }

    public IReadOnlyList<LegacyPluginInfo> GetLoadedLegacyPlugins()
    {
        if (!_attached || _serverApiType is null)
        {
            return Array.Empty<LegacyPluginInfo>();
        }

        try
        {
            PropertyInfo? pluginsProp = _serverApiType.GetProperty("Plugins", BindingFlags.Static | BindingFlags.Public);
            if (pluginsProp?.GetValue(null) is not IEnumerable containers)
            {
                return Array.Empty<LegacyPluginInfo>();
            }

            var list = new List<LegacyPluginInfo>();
            foreach (object? container in containers)
            {
                if (container is null) continue;
                object? plugin = container.GetType().GetProperty("Plugin")?.GetValue(container);
                if (plugin is null) continue;

                Type pt = plugin.GetType();
                string name = pt.GetProperty("Name")?.GetValue(plugin)?.ToString() ?? pt.Name;
                string version = pt.GetProperty("Version")?.GetValue(plugin)?.ToString() ?? "0.0";
                string author = pt.GetProperty("Author")?.GetValue(plugin)?.ToString() ?? "Unknown";
                string desc = pt.GetProperty("Description")?.GetValue(plugin)?.ToString() ?? string.Empty;
                bool enabled = pt.GetProperty("Enabled")?.GetValue(plugin) is bool b ? b : true;

                list.Add(new LegacyPluginInfo(name, version, author, desc, enabled));
            }

            return list.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch
        {
            return Array.Empty<LegacyPluginInfo>();
        }
    }

    /// <summary>
    /// Forwards a console/WebAdmin command cleanly into TShockAPI.Commands.HandleCommand(TSPlayer.Server, "/...")
    /// when not matched by Boulder's native CommandRegistry.
    /// </summary>
    public bool TryExecuteLegacyCommand(string rawCommand)
    {
        if (!_attached || string.IsNullOrWhiteSpace(rawCommand))
        {
            return false;
        }

        try
        {
            Assembly? tshockAsm = AppDomain.CurrentDomain
                .GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "TShockAPI", StringComparison.OrdinalIgnoreCase));
            if (tshockAsm is null)
            {
                return false;
            }

            Type? commandsType = tshockAsm.GetType("TShockAPI.Commands");
            Type? tsPlayerType = tshockAsm.GetType("TShockAPI.TSPlayer");
            if (commandsType is null || tsPlayerType is null)
            {
                return false;
            }

            object? serverPlayer = tsPlayerType.GetField("Server", BindingFlags.Static | BindingFlags.Public)?.GetValue(null);
            MethodInfo? handleCmd = commandsType.GetMethod("HandleCommand", BindingFlags.Static | BindingFlags.Public);
            if (serverPlayer is null || handleCmd is null)
            {
                return false;
            }

            string normalized = rawCommand.Trim();
            if (!normalized.StartsWith('/'))
            {
                normalized = "/" + normalized;
            }

            object? result = handleCmd.Invoke(null, new[] { serverPlayer, normalized });
            return result is bool ok && ok;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Legacy TShock command dispatch failed for '{Command}'.", rawCommand);
            return false;
        }
    }

    /// <summary>
    /// Checks whether a connected player holds a permission (or SuperAdmin wildcard) inside TShock's
    /// active group system so TShock-authenticated superadmins seamlessly access Boulder commands.
    /// </summary>
    public bool HasLegacyPermission(int playerIndex, string permission)
    {
        if (!_attached || playerIndex < 0 || string.IsNullOrWhiteSpace(permission))
        {
            return false;
        }

        try
        {
            if (!_tshockPlayersLookupDone)
            {
                _tshockPlayersLookupDone = true;
                Assembly? tshockAsm = AppDomain.CurrentDomain
                    .GetAssemblies()
                    .FirstOrDefault(a => string.Equals(a.GetName().Name, "TShockAPI", StringComparison.OrdinalIgnoreCase));
                _tshockPlayersField = tshockAsm?
                    .GetType("TShockAPI.TShock")?
                    .GetField("Players", BindingFlags.Static | BindingFlags.Public);
            }

            if (_tshockPlayersField?.GetValue(null) is not Array players || playerIndex >= players.Length)
            {
                return false;
            }

            object? tsPlayer = players.GetValue(playerIndex);
            if (tsPlayer is null)
            {
                return false;
            }

            object? group = tsPlayer.GetType().GetProperty("Group", BindingFlags.Instance | BindingFlags.Public)?.GetValue(tsPlayer);
            if (group is null)
            {
                return false;
            }

            MethodInfo? hasPerm = group.GetType().GetMethod("HasPermission", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
            return hasPerm?.Invoke(group, new object[] { permission }) is bool allowed && allowed;
        }
        catch
        {
            return false;
        }
    }

    public void DeInitialize()
    {
        if (!_attached || _serverApiType is null)
        {
            return;
        }

        try
        {
            MethodInfo? deInit = _serverApiType.GetMethod("DeInitialize", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            deInit?.Invoke(null, null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error during TShock Compat Bridge DeInitialize.");
        }
        finally
        {
            _attached = false;
        }
    }

    private void InstallAssemblyResolver(string baseDir)
    {
        if (_resolverInstalled)
        {
            return;
        }

        _resolverInstalled = true;
        string binDir = Path.Combine(baseDir, "bin");
        string compatDir = Path.Combine(baseDir, "compat");

        Assembly? Resolve(string? simpleName)
        {
            if (string.IsNullOrEmpty(simpleName))
            {
                return null;
            }

            // Always return already-loaded host/plugin assemblies (critical so OTAPI/ModFramework/TShockAPI have a single identity!)
            Assembly? loaded = AppDomain.CurrentDomain
                .GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase));
            if (loaded is not null)
            {
                return loaded;
            }

            // Never resolve from ServerPlugins/ here — TSAPI's own CurrentDomain_AssemblyResolve
            // manages ServerPlugins assemblies (like TShockAPI.dll and LazyAPI.dll) so they are never double-loaded.
            string dll = simpleName + ".dll";
            string[] candidates =
            {
                Path.Combine(baseDir, dll),
                Path.Combine(compatDir, dll),
                Path.Combine(binDir, dll)
            };

            foreach (string path in candidates)
            {
                if (File.Exists(path))
                {
                    return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
                }
            }

            // Fallback: Terraria / OTAPI embeds dependencies like Ionic.Zip.CF.dll as manifest resources
            Assembly otapiAsm = typeof(Terraria.Program).Assembly;
            string? resName = Array.Find(
                otapiAsm.GetManifestResourceNames(),
                n => n.EndsWith(dll, StringComparison.OrdinalIgnoreCase));
            if (resName is not null)
            {
                using Stream? stream = otapiAsm.GetManifestResourceStream(resName);
                if (stream is not null)
                {
                    return AssemblyLoadContext.Default.LoadFromStream(stream);
                }
            }

            return null;
        }

        AssemblyLoadContext.Default.Resolving += (_, name) => Resolve(name.Name);
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) => Resolve(new AssemblyName(args.Name).Name);
    }

    public void Dispose() => DeInitialize();
}
