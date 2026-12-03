using System.Collections.Concurrent;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging;

namespace Boulder.Plugin.Back;

public sealed class BackPlugin : BoulderPluginBase
{
    private readonly record struct DeathLocation(int TileX, int TileY);

    private readonly ConcurrentDictionary<int, DeathLocation> _deathLocations = new();
    private readonly ConcurrentDictionary<int, DateTimeOffset> _cooldowns = new();
    private BackConfig _config = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.back",
        "Back",
        new Version(1, 0, 0, 11),
        "Megghy, XiEn (熙恩)",
        "Allows players to teleport back to their last death location with a configurable cooldown.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _config = context.LoadConfig<BackConfig>();

        context.Subscribe<PlayerDeathEvent>(OnPlayerDeath);
        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.RegisterCommands(this);

        context.Logger.LogInformation("Back enabled (cooldown={CooldownSeconds}s).", _config.CooldownSeconds);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _deathLocations.Clear();
        _cooldowns.Clear();
        return ValueTask.CompletedTask;
    }

    [Command(
        "back",
        Permission = "back",
        Description = "Return to your last death location.",
        Usage = "/back",
        PlayerOnly = true)]
    public void BackCommand(CommandContext ctx)
    {
        IBoulderPlayer? player = ctx.Player;
        if (player is null)
        {
            return;
        }

        if (player.IsDead)
        {
            ctx.ReplyError("You have not respawned yet and cannot teleport back to your death location.");
            return;
        }

        if (!_deathLocations.TryGetValue(player.Index, out DeathLocation location))
        {
            ctx.ReplyError("You have not died yet.");
            return;
        }

        TimeSpan remaining = GetRemainingCooldown(player.Index);
        if (remaining > TimeSpan.Zero)
        {
            ctx.ReplyError($"You need to wait {remaining.TotalSeconds:F1} seconds before using this command again.");
            return;
        }

        player.Teleport(location.TileX, location.TileY);
        SetCooldown(player.Index);
        ctx.ReplySuccess($"Teleported to your last death location (<{location.TileX}, {location.TileY}>).");
    }

    private void OnPlayerDeath(PlayerDeathEvent e)
    {
        if (e.IsCancelled)
        {
            return;
        }

        _deathLocations[e.Player.Index] = new DeathLocation(e.Player.TileX, e.Player.TileY);
    }

    private void OnPlayerJoined(PlayerJoinedEvent e) => ClearPlayerState(e.Player.Index);

    private void OnPlayerLeft(PlayerLeftEvent e) => ClearPlayerState(e.PlayerIndex);

    private void ClearPlayerState(int playerIndex)
    {
        _deathLocations.TryRemove(playerIndex, out _);
        _cooldowns.TryRemove(playerIndex, out _);
    }

    private TimeSpan GetRemainingCooldown(int playerIndex)
    {
        if (!_cooldowns.TryGetValue(playerIndex, out DateTimeOffset cooldownEnd))
        {
            return TimeSpan.Zero;
        }

        TimeSpan remaining = cooldownEnd - DateTimeOffset.UtcNow;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private void SetCooldown(int playerIndex)
    {
        int seconds = Math.Max(0, _config.CooldownSeconds);
        if (seconds == 0)
        {
            _cooldowns.TryRemove(playerIndex, out _);
            return;
        }

        _cooldowns[playerIndex] = DateTimeOffset.UtcNow.AddSeconds(seconds);
    }
}
