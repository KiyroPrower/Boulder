namespace Boulder.Core.Security;

/// <summary>
/// Hierarchical wildcard + explicit negation permission evaluator.
/// Examples:
///   "*" matches everything
///   "boulder.admin.*" matches "boulder.admin.kick", "boulder.admin.ban", "boulder.admin"
///   "-boulder.admin.stop" explicitly denies "boulder.admin.stop" even when "boulder.admin.*" is granted.
/// Higher specificity wins; on equal specificity, negation wins over grant.
/// </summary>
public static class PermissionEvaluator
{
    public static bool Evaluate(IEnumerable<string> rules, string requestedPermission) =>
        TryEvaluate(rules, requestedPermission) == true;

    /// <summary>
    /// Returns true (allowed), false (explicitly denied), or null (no rule matched in this layer).
    /// </summary>
    public static bool? TryEvaluate(IEnumerable<string> rules, string requestedPermission)
    {
        if (string.IsNullOrWhiteSpace(requestedPermission))
        {
            return true;
        }

        string target = requestedPermission.Trim().ToLowerInvariant();
        int bestSpecificity = -1;
        bool bestDecision = false;

        foreach (string rawRule in rules)
        {
            if (string.IsNullOrWhiteSpace(rawRule))
            {
                continue;
            }

            string rule = rawRule.Trim().ToLowerInvariant();
            bool isNegated = rule.StartsWith('-');
            string pattern = isNegated ? rule[1..] : rule;

            int specificity = MatchSpecificity(pattern, target);
            if (specificity < 0)
            {
                continue;
            }

            if (specificity > bestSpecificity)
            {
                bestSpecificity = specificity;
                bestDecision = !isNegated;
            }
            else if (specificity == bestSpecificity && isNegated)
            {
                // Explicit negation overrides allow at equal specificity within the same group layer
                bestDecision = false;
            }
        }

        return bestSpecificity >= 0 ? bestDecision : null;
    }

    /// <summary>
    /// Returns match specificity (higher is more specific), or -1 if no match.
    /// </summary>
    private static int MatchSpecificity(string pattern, string target)
    {
        if (pattern == "*")
        {
            return 0;
        }

        if (pattern == target)
        {
            return 10_000 + pattern.Length;
        }

        if (pattern.EndsWith(".*", StringComparison.Ordinal))
        {
            string prefix = pattern[..^2];
            if (target == prefix || target.StartsWith(prefix + ".", StringComparison.Ordinal))
            {
                return 100 + prefix.Length;
            }
        }

        return -1;
    }
}
