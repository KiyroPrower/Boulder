using Boulder.Sdk;

namespace Boulder.Engine.Otapi.Essentials;

public static class EssentialsPermissions
{
    public const string Admin = "essentials.admin";
    public const string Find = "essentials.find";
    public const string FreezeTime = "essentials.freezetime";
    public const string HomeDelete = "essentials.home.delete";
    public const string HomeSet = "essentials.home.set";
    public const string HomeTp = "essentials.home.tp";
    public const string KickAll = "essentials.kickall";
    public const string LastCommand = "essentials.lastcommand";
    public const string More = "essentials.more";
    public const string Mute = "essentials.mute";
    public const string TpAllow = "essentials.tpallow";
    public const string PvP = "essentials.pvp";
    public const string Ruler = "essentials.ruler";
    public const string Send = "essentials.send";
    public const string Sudo = "essentials.sudo";
    public const string SudoForce = "essentials.sudo.force";
    public const string SudoSuper = "essentials.sudo.super";
    public const string SudoInvisible = "essentials.sudo.invisible";
    public const string TimeCmd = "essentials.timecmd";
    public const string TpBack = "essentials.tp.eback";
    public const string TpDown = "essentials.tp.down";
    public const string TpLeft = "essentials.tp.left";
    public const string TpRight = "essentials.tp.right";
    public const string TpUp = "essentials.tp.up";
    public const string TpSpawn = "essentials.tp.spawn";
    public const string TpSelf = "essentials.tp.self";
    public const string TpOthers = "essentials.tp.others";
    public const string TpAsk = "essentials.tp.tpa";
    public const string TpOverride = "essentials.tp.override";

    private const int MaxNumericPermissionScan = 100;

    /// <summary>
    /// Evaluates TShock-style tiered numeric permissions (e.g. <c>root.*</c>, <c>root.5</c>, or bare <c>root</c>).
    /// </summary>
    public static int GetDynamicPermission(ICommandSender sender, string root)
    {
        if (sender.IsConsole || sender.HasPermission(root + ".*"))
        {
            return int.MaxValue;
        }

        int max = 0;
        for (int level = MaxNumericPermissionScan; level >= 1; level--)
        {
            if (sender.HasPermission($"{root}.{level}"))
            {
                max = level;
                break;
            }
        }

        return max == 0 && sender.HasPermission(root) ? 1 : max;
    }

    /// <summary>
    /// Accepts both canonical <c>essentials.home.set</c> and legacy upstream <c>essentials.home.delete</c>.
    /// </summary>
    public static bool HasHomeSetPermission(ICommandSender sender) =>
        sender.HasPermission(HomeSet) || sender.HasPermission(HomeDelete);

    /// <summary>
    /// Returns the effective maximum home count across canonical <c>essentials.home.set</c> and legacy <c>essentials.home.delete</c>.
    /// </summary>
    public static int GetHomeLimit(ICommandSender sender) =>
        Math.Max(
            GetDynamicPermission(sender, HomeSet),
            GetDynamicPermission(sender, HomeDelete));
}
