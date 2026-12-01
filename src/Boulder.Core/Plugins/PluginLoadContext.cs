using System.Reflection;
using System.Runtime.Loader;

namespace Boulder.Core.Plugins;

/// <summary>
/// Collectible AssemblyLoadContext enabling true zero-restart plugin hot-reload and clean GC unloading.
/// Shared host contracts (Boulder.Sdk, Boulder.Protocol, Microsoft.Extensions.*) resolve from the
/// default context so plugin types bind seamlessly against host interfaces.
/// </summary>
public sealed class PluginLoadContext : AssemblyLoadContext
{
    private static readonly HashSet<string> SharedHostAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "Boulder.Sdk",
        "Boulder.Protocol",
        "Boulder.Hooking",
        "Boulder.Engine.Api",
        "OTAPI",
        "OTAPI.Runtime",
        "ModFramework",
        "MonoMod.RuntimeDetour",
        "MonoMod.Core",
        "MonoMod.Utils",
        "Mono.Cecil",
        "Microsoft.Extensions.DependencyInjection.Abstractions",
        "Microsoft.Extensions.Logging.Abstractions"
    };

    private readonly AssemblyDependencyResolver _resolver;

    public PluginLoadContext(string pluginAssemblyPath)
        : base($"BoulderPlugin:{Path.GetFileNameWithoutExtension(pluginAssemblyPath)}", isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(pluginAssemblyPath);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not null && SharedHostAssemblies.Contains(assemblyName.Name))
        {
            return null; // Fall back to default host ALC
        }

        string? resolvedPath = _resolver.ResolveAssemblyToPath(assemblyName);
        if (resolvedPath is not null && File.Exists(resolvedPath))
        {
            // Load via shadow-copied bytes so Windows never locks dependency DLLs on disk!
            using var ms = new MemoryStream(File.ReadAllBytes(resolvedPath));
            return LoadFromStream(ms);
        }

        return null;
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        string? libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return libraryPath is not null ? LoadUnmanagedDllFromPath(libraryPath) : nint.Zero;
    }
}
