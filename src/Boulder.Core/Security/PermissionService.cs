using Boulder.Sdk.Services;
using Boulder.Storage.Models;
using Boulder.Storage.Repositories;

namespace Boulder.Core.Security;

/// <summary>
/// Lock-free cached RBAC permission resolver supporting multi-level group inheritance,
/// wildcards, and explicit negations.
/// </summary>
public sealed class PermissionService : IPermissionService
{
    private readonly GroupRepository _groupRepo;
    private volatile Dictionary<string, ResolvedGroup> _groups = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Layers ordered from most-specific child group up to root ancestor.
    /// The first layer containing a matching rule decides allow/deny, ensuring child overrides beat ancestor rules cleanly.
    /// </summary>
    private sealed record ResolvedGroup(GroupRecord Record, IReadOnlyList<IReadOnlyList<string>> LayersChildFirst);

    public PermissionService(GroupRepository groupRepo)
    {
        _groupRepo = groupRepo;
    }

    public async ValueTask ReloadAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<GroupRecord> records = await _groupRepo.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var byName = records.ToDictionary(g => g.Name, StringComparer.OrdinalIgnoreCase);
        var resolved = new Dictionary<string, ResolvedGroup>(StringComparer.OrdinalIgnoreCase);

        foreach (GroupRecord rec in records)
        {
            var layers = ResolveLayersChildFirst(rec.Name, byName);
            resolved[rec.Name] = new ResolvedGroup(rec, layers);
        }

        _groups = resolved;
    }

    public bool HasPermission(string groupName, string permission)
    {
        if (string.IsNullOrWhiteSpace(permission))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(groupName))
        {
            return false;
        }

        if (!_groups.TryGetValue(groupName, out ResolvedGroup? group))
        {
            return false;
        }

        for (int i = 0; i < group.LayersChildFirst.Count; i++)
        {
            bool? decision = PermissionEvaluator.TryEvaluate(group.LayersChildFirst[i], permission);
            if (decision.HasValue)
            {
                return decision.Value;
            }
        }

        return false;
    }

    public GroupRecord? GetGroup(string groupName) =>
        _groups.TryGetValue(groupName, out ResolvedGroup? g) ? g.Record : null;

    public IReadOnlyList<string> GetGroupNames() =>
        _groups.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();

    private static List<IReadOnlyList<string>> ResolveLayersChildFirst(
        string startGroup,
        Dictionary<string, GroupRecord> map)
    {
        var layers = new List<IReadOnlyList<string>>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? current = startGroup;

        while (!string.IsNullOrWhiteSpace(current) && visited.Add(current) && map.TryGetValue(current, out GroupRecord? g))
        {
            layers.Add(g.Permissions);
            current = g.ParentName;
        }

        return layers;
    }
}
