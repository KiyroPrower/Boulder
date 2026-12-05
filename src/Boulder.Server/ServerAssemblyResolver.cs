using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Boulder.Server;

/// <summary>
/// Resolves managed server dependencies from the <c>lib/</c> subdirectory so the root executable folder stays clean.
/// </summary>
internal static class ServerAssemblyResolver
{
    private static int _registered;

    [ModuleInitializer]
    internal static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        AssemblyLoadContext.Default.Resolving += ResolveFromLib;
    }

    private static Assembly? ResolveFromLib(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName.Name))
        {
            return null;
        }

        string libDir = Path.Combine(AppContext.BaseDirectory, "lib");
        if (!Directory.Exists(libDir))
        {
            return null;
        }

        string? culture = assemblyName.CultureName;
        if (!string.IsNullOrEmpty(culture))
        {
            string satellite = Path.Combine(libDir, culture, assemblyName.Name + ".dll");
            if (File.Exists(satellite))
            {
                return context.LoadFromAssemblyPath(satellite);
            }
        }

        string candidate = Path.Combine(libDir, assemblyName.Name + ".dll");
        return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
    }
}
