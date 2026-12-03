using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging;

namespace Boulder.Plugin.AutoTeam;

public sealed class AutoTeamPlugin : BoulderPluginBase
{
    private const string ExemptPermission = "noautoteam";

    private IPluginContext? _context;
    private AutoTeamConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.autoteam",
        "AutoTeam",
        new Version(2, 4, 9, 1),
        "ShiQi (十七), GanDiXiEn (肝帝熙恩)",
        "Automatically assigns and enforces player teams based on permission group configuration.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _config = context.LoadConfig<AutoTeamConfig>();

        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerTeamChangeEvent>(OnPlayerTeamChange, EventPriority.High);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "AutoTeam enabled (active={Enabled}, mappedGroups={GroupCount}).",
            _config.Enabled,
            _config.GroupTeam.Count);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "autoteam",
        Aliases = ["at"],
        Permission = "autoteam.toggle",
        Description = "Toggle automatic group-based team assignment.",
        Usage = "/autoteam")]
    public void ToggleCommand(CommandContext ctx)
    {
        _config.Enabled = !_config.Enabled;
        _context?.SaveConfig(_config);

        string status = _config.Enabled ? "enabled" : "disabled";
        ctx.ReplySuccess($"AutoTeam is now {status}.");

        if (_config.Enabled && _context is not null)
        {
            foreach (IBoulderPlayer player in _context.Server.OnlinePlayers)
            {
                ApplyConfiguredTeam(player, notifyOnMatch: false);
            }
        }
    }

    private void OnPlayerJoined(PlayerJoinedEvent e) => ApplyConfiguredTeam(e.Player, notifyOnMatch: true);

    private void OnPlayerTeamChange(PlayerTeamChangeEvent e)
    {
        if (e.IsCancelled || !TryValidateEnforcedTeam(e.Player, out string teamName, out byte teamIndex))
        {
            return;
        }

        if (e.NewTeam == teamIndex)
        {
            return;
        }

        e.Cancel("Team assignment is locked by AutoTeam.");
        e.Player.SetTeam(teamIndex, sync: true);
        e.Player.SendInfo($"Your team is locked to {teamName}.");
    }

    private void ApplyConfiguredTeam(IBoulderPlayer player, bool notifyOnMatch)
    {
        if (!TryValidateEnforcedTeam(player, out string teamName, out byte teamIndex))
        {
            return;
        }

        if (!notifyOnMatch && player.Team == teamIndex)
        {
            return;
        }

        player.SetTeam(teamIndex, sync: true);
        player.SendInfo($"Your team has been switched to {teamName}.");
    }

    private bool TryValidateEnforcedTeam(IBoulderPlayer player, out string teamName, out byte teamIndex)
    {
        teamName = string.Empty;
        teamIndex = 0;

        if (!_config.Enabled || !player.IsConnected || player.HasPermission(ExemptPermission))
        {
            return false;
        }

        if (!_config.TryGetTeamName(player.GroupName, out teamName))
        {
            return false;
        }

        if (TryParseTeamIndex(teamName, out teamIndex))
        {
            return true;
        }

        player.SendWarning($"Team configuration error: '{teamName}' is not a valid team name.");
        return false;
    }

    private static bool TryParseTeamIndex(string teamName, out byte teamIndex)
    {
        switch (teamName.Trim().ToLowerInvariant())
        {
            case "none":
            case "无队伍":
                teamIndex = 0;
                return true;
            case "red":
            case "红队":
                teamIndex = 1;
                return true;
            case "green":
            case "绿队":
                teamIndex = 2;
                return true;
            case "blue":
            case "蓝队":
                teamIndex = 3;
                return true;
            case "yellow":
            case "黄队":
                teamIndex = 4;
                return true;
            case "pink":
            case "粉队":
                teamIndex = 5;
                return true;
            default:
                teamIndex = 0;
                return false;
        }
    }
}
