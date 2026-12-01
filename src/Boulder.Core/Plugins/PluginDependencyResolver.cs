using Boulder.Sdk;

namespace Boulder.Core.Plugins;

public sealed record DiscoveredPlugin(
    PluginManifest Manifest,
    string AssemblyPath,
    string? ManifestPath);

public sealed record DependencyResolutionResult(
    IReadOnlyList<DiscoveredPlugin> OrderedPlugins,
    IReadOnlyList<PluginDiagnostic> Failures);

/// <summary>
/// Validates plugin.json manifests (API version, duplicate IDs, missing required dependencies,
/// conflicts) and computes deterministic topological load order via Kahn's algorithm + LoadOrder tie-breaking.
/// </summary>
public static class PluginDependencyResolver
{
    public static DependencyResolutionResult Resolve(IReadOnlyList<DiscoveredPlugin> discovered)
    {
        var failures = new List<PluginDiagnostic>();
        var validById = new Dictionary<string, DiscoveredPlugin>(StringComparer.OrdinalIgnoreCase);

        // Stage 1: Validate manifest fields, API compatibility, and duplicate IDs
        foreach (DiscoveredPlugin item in discovered)
        {
            PluginManifest m = item.Manifest;
            if (string.IsNullOrWhiteSpace(m.Id))
            {
                failures.Add(Fail(item, "Manifest 'id' is required."));
                continue;
            }

            if (!IsApiCompatible(m.ApiVersion))
            {
                failures.Add(Fail(item, $"Incompatible apiVersion '{m.ApiVersion}' (host supports 1.x and 2.x)."));
                continue;
            }

            if (!File.Exists(item.AssemblyPath))
            {
                failures.Add(Fail(item, $"Entry assembly not found: '{item.AssemblyPath}'."));
                continue;
            }

            if (!validById.TryAdd(m.Id, item))
            {
                failures.Add(Fail(item, $"Duplicate plugin ID '{m.Id}'."));
            }
        }

        // Stage 2: Check conflicts and missing required dependencies iteratively (cascading failures cleanly)
        bool changed;
        do
        {
            changed = false;
            foreach (DiscoveredPlugin item in validById.Values.ToArray())
            {
                string? conflict = item.Manifest.Conflicts
                    .FirstOrDefault(c => validById.ContainsKey(c));
                if (conflict is not null)
                {
                    validById.Remove(item.Manifest.Id);
                    failures.Add(Fail(item, $"Conflicts with plugin '{conflict}'."));
                    changed = true;
                    continue;
                }

                string? missingDep = item.Manifest.Dependencies
                    .FirstOrDefault(d => !validById.ContainsKey(d));
                if (missingDep is not null)
                {
                    validById.Remove(item.Manifest.Id);
                    failures.Add(Fail(item, $"Missing required dependency '{missingDep}'."));
                    changed = true;
                }
            }
        } while (changed);

        // Stage 3: Kahn's topological sort (required + present optional dependencies) with LoadOrder tie-break
        var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (string id in validById.Keys)
        {
            inDegree[id] = 0;
            dependents[id] = new List<string>();
        }

        foreach (DiscoveredPlugin item in validById.Values)
        {
            var allDeps = item.Manifest.Dependencies
                .Concat(item.Manifest.OptionalDependencies.Where(validById.ContainsKey))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (string dep in allDeps)
            {
                if (string.Equals(dep, item.Manifest.Id, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                dependents[dep].Add(item.Manifest.Id);
                inDegree[item.Manifest.Id]++;
            }
        }

        var ready = validById.Values
            .Where(p => inDegree[p.Manifest.Id] == 0)
            .OrderBy(p => p.Manifest.LoadOrder)
            .ThenBy(p => p.Manifest.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var ordered = new List<DiscoveredPlugin>(validById.Count);
        while (ready.Count > 0)
        {
            DiscoveredPlugin next = ready[0];
            ready.RemoveAt(0);
            ordered.Add(next);

            foreach (string dependentId in dependents[next.Manifest.Id])
            {
                inDegree[dependentId]--;
                if (inDegree[dependentId] == 0)
                {
                    ready.Add(validById[dependentId]);
                    ready.Sort((a, b) =>
                    {
                        int c = a.Manifest.LoadOrder.CompareTo(b.Manifest.LoadOrder);
                        return c != 0 ? c : string.Compare(a.Manifest.Id, b.Manifest.Id, StringComparison.OrdinalIgnoreCase);
                    });
                }
            }
        }

        // Any remaining plugins are part of a dependency cycle
        if (ordered.Count < validById.Count)
        {
            var resolvedIds = ordered.Select(p => p.Manifest.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (DiscoveredPlugin cyclic in validById.Values.Where(p => !resolvedIds.Contains(p.Manifest.Id)))
            {
                failures.Add(Fail(cyclic, "Circular dependency detected."));
            }
        }

        return new DependencyResolutionResult(ordered, failures);
    }

    private static bool IsApiCompatible(string? apiVersion)
    {
        if (string.IsNullOrWhiteSpace(apiVersion))
        {
            return true;
        }

        return Version.TryParse(apiVersion.Contains('.') ? apiVersion : apiVersion + ".0", out Version? v) && v.Major is 1 or 2;
    }

    private static PluginDiagnostic Fail(DiscoveredPlugin item, string reason) => new(
        string.IsNullOrWhiteSpace(item.Manifest.Id) ? Path.GetFileNameWithoutExtension(item.AssemblyPath) : item.Manifest.Id,
        string.IsNullOrWhiteSpace(item.Manifest.Name) ? Path.GetFileNameWithoutExtension(item.AssemblyPath) : item.Manifest.Name,
        item.Manifest.Version,
        PluginLifecycleState.Failed,
        item.AssemblyPath,
        item.Manifest.Dependencies,
        0,
        reason);
}
