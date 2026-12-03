using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.FullHealthRespawn;

public sealed class FullHealthRespawnPlugin : BoulderPluginBase
{
    private static readonly TimeSpan FirstSettleDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan FinalSettleDelay = TimeSpan.FromMilliseconds(750);

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.fullhealthrespawn",
        "FullHealthRespawn",
        new Version(1, 2, 1),
        "NotNow (不是现在)",
        "Automatically restores players to their full maximum health on join and respawn.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        context.Subscribe<PlayerJoinedEvent>(OnPlayerJoined);
        context.Subscribe<PlayerRespawnEvent>(OnPlayerRespawn);
        context.Subscribe<PlayerSpawnEvent>(OnPlayerSpawn);

        context.Logger.LogInformation(
            "FullHealthRespawn enabled (engineAccess={HasEngine}).",
            _engine is not null);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    private void OnPlayerJoined(PlayerJoinedEvent e) => ScheduleRestore(e.Player.Index);

    private void OnPlayerRespawn(PlayerRespawnEvent e) => ScheduleRestore(e.Player.Index);

    private void OnPlayerSpawn(PlayerSpawnEvent e)
    {
        // SpawnContext 0 (ReviveFromDeath) immediately raises PlayerRespawnEvent right after this event.
        if (!e.IsCancelled && e.SpawnContext != 0)
        {
            ScheduleRestore(e.Player.Index);
        }
    }

    private void ScheduleRestore(int playerIndex)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        context.Server.RunOnMainThread(() => RestoreHealth(playerIndex));
        context.RunAfter(FirstSettleDelay, () => RestoreHealth(playerIndex));
        context.RunAfter(FinalSettleDelay, () => RestoreHealth(playerIndex));
    }

    private void RestoreHealth(int playerIndex)
    {
        IBoulderPlayer? player = _context?.Server.GetPlayer(playerIndex);
        if (player is null || !player.IsConnected || player.IsDead)
        {
            return;
        }

        IBoulderEngineAccess? engine = _engine;
        if (engine is not null && (uint)playerIndex < (uint)engine.Players.Length)
        {
            Player? native = engine.Players[playerIndex];
            if (native is null || !native.active || native.dead)
            {
                return;
            }

            int maxLife = native.statLifeMax2;
            if (maxLife <= 0 || native.statLife >= maxLife)
            {
                return;
            }

            int missing = maxLife - native.statLife;
            native.statLife = maxLife;
            engine.SendNetMessage((int)PacketId.PlayerHealOther, -1, -1, null, playerIndex, missing);
            engine.SendNetMessage((int)PacketId.PlayerHp, -1, -1, null, playerIndex);
            return;
        }

        int missingFallback = player.MaxHealth - player.Health;
        if (missingFallback > 0)
        {
            player.Heal(missingFallback);
        }
    }
}
