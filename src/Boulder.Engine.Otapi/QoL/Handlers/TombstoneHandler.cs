using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Sdk.Events;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class TombstoneHandler
{
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;

    public TombstoneHandler(
        Func<QoLSettings> getConfig,
        Func<int, PlayerQoLState?> getPlayerState)
    {
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
    }

    public void OnProjectileSpawn(ProjectileSpawnEvent evt)
    {
        if (evt.IsCancelled)
        {
            return;
        }

        QoLSettings config = _getConfig();
        if (!config.World.EnableAntiTombstone)
        {
            return;
        }

        if (evt.ProjectileType < 0 ||
            evt.ProjectileType >= ProjectileID.Sets.IsAGravestone.Length ||
            !ProjectileID.Sets.IsAGravestone[evt.ProjectileType])
        {
            return;
        }

        int ownerIndex = evt.Owner?.Index ?? evt.OwnerPlayerIndex;
        if (ownerIndex < 0 || ownerIndex >= Main.maxPlayers)
        {
            return;
        }

        PlayerQoLState? state = _getPlayerState(ownerIndex);
        if (state is null || !state.BlockTombstones)
        {
            return;
        }

        evt.Cancel("Anti-Tombstone Shield");
    }
}
