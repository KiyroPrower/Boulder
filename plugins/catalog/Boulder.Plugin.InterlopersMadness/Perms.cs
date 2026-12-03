using Boulder.Sdk;

namespace Boulder.Plugin.InterlopersMadness;

internal static class Perms
{
    public const string Reload = "interlopersmadness.reload";
    public const string BossStats = "interlopersmadness.bossstats";
    public const string Immune = "interlopersmadness.immune";

    // Wildcards such as "*" or "interlopersmadness.*" must not implicitly grant immunity,
    // matching the original plugin's explicit permission check.
    private const string WildcardProbe = "interlopersmadness.__wildcard_probe__";

    public static bool IsImmune(IBoulderPlayer player) =>
        player.HasPermission(Immune) && !player.HasPermission(WildcardProbe);
}
