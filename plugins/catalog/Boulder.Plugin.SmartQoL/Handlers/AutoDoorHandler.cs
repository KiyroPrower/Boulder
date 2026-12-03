using Boulder.Engine.Api;
using Boulder.Plugin.SmartQoL.Configuration;
using Boulder.Plugin.SmartQoL.Models;
using Boulder.Protocol;
using Boulder.Sdk;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.SmartQoL.Handlers;

public sealed class AutoDoorHandler
{
    private readonly IPluginContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<PluginConfig> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;
    private readonly Dictionary<(int X, int Y), (long OpenedAtTick, int Direction)> _openedDoors = new();

    public AutoDoorHandler(
        IPluginContext context,
        IBoulderEngineAccess engine,
        Func<PluginConfig> getConfig,
        Func<int, PlayerQoLState?> getPlayerState)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
    }

    public void Tick(long currentTick)
    {
        PluginConfig config = _getConfig();
        if (!config.EnableAutoDoors || currentTick % 10 != 0 || _engine.Tiles.Width <= 0)
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;
        OpenDoorsAheadOfMovingPlayers(players, currentTick);
        CloseUnattendedOpenedDoors(players, currentTick);
    }

    public void Clear() => _openedDoors.Clear();

    private void OpenDoorsAheadOfMovingPlayers(IReadOnlyList<IBoulderPlayer> players, long currentTick)
    {
        for (int p = 0; p < players.Count; p++)
        {
            IBoulderPlayer bp = players[p];
            if (!SmartQoLHelpers.TryGetNativePlayer(bp, _engine, out Player tPlayer, requireAlive: true))
            {
                continue;
            }

            PlayerQoLState? state = _getPlayerState(bp.Index);
            if (state is null || !state.AutoDoorsEnabled || Math.Abs(tPlayer.velocity.X) < 0.25f)
            {
                continue;
            }

            int dir = tPlayer.velocity.X > 0 ? 1 : -1;
            int centerX = (int)(tPlayer.Center.X / 16f);
            int centerY = (int)(tPlayer.Center.Y / 16f);
            TryOpenDoorInFront(centerX, centerY, dir, currentTick);
        }
    }

    private void TryOpenDoorInFront(int centerX, int centerY, int dir, long currentTick)
    {
        IGuardedTileAccess tiles = _engine.Tiles;
        for (int dx = 1; dx <= 2; dx++)
        {
            int checkX = centerX + (dx * dir);
            if (checkX > 1 && checkX < tiles.Width - 2)
            {
                TryOpenDoorInColumn(tiles, checkX, centerY, dir, currentTick);
            }
        }
    }

    private void TryOpenDoorInColumn(IGuardedTileAccess tiles, int checkX, int centerY, int dir, long currentTick)
    {
        for (int dy = -1; dy <= 1; dy++)
        {
            int checkY = centerY + dy;
            if (!IsClosedDoorTile(tiles, checkX, checkY))
            {
                continue;
            }

            if (WorldGen.OpenDoor(checkX, checkY, dir))
            {
                _engine.SendNetMessage((int)PacketId.DoorUse, -1, -1, null, 0, checkX, checkY, dir);
                _openedDoors[(checkX, checkY)] = (currentTick, dir);
            }

            break;
        }
    }

    private static bool IsClosedDoorTile(IGuardedTileAccess tiles, int x, int y)
    {
        if (y <= 1 || y >= tiles.Height - 2)
        {
            return false;
        }

        ITile? tile = tiles.GetTile(x, y);
        return tile is not null && tile.active() && tile.type == TileID.ClosedDoor;
    }

    private void CloseUnattendedOpenedDoors(IReadOnlyList<IBoulderPlayer> players, long currentTick)
    {
        if (_openedDoors.Count == 0)
        {
            return;
        }

        List<(int X, int Y)>? toRemove = null;
        foreach (var kv in _openedDoors)
        {
            var (doorX, doorY) = kv.Key;
            var (openedAt, dir) = kv.Value;

            if (currentTick - openedAt < 25 || IsAnyPlayerNearTile(players, doorX, doorY, 3.5f))
            {
                continue;
            }

            ITile? tile = _engine.Tiles.GetTile(doorX, doorY);
            if (tile is not null && tile.active() && tile.type == TileID.OpenDoor)
            {
                if (WorldGen.CloseDoor(doorX, doorY, forced: true))
                {
                    _engine.SendNetMessage((int)PacketId.DoorUse, -1, -1, null, 1, doorX, doorY, dir);
                }
            }

            toRemove ??= new List<(int, int)>();
            toRemove.Add(kv.Key);
        }

        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                _openedDoors.Remove(key);
            }
        }
    }

    private bool IsAnyPlayerNearTile(IReadOnlyList<IBoulderPlayer> players, int tileX, int tileY, float radiusTiles)
    {
        float radiusPx = radiusTiles * 16f;
        float radiusSq = radiusPx * radiusPx;
        float wx = tileX * 16f + 8f;
        float wy = tileY * 16f + 8f;

        for (int p = 0; p < players.Count; p++)
        {
            if (!SmartQoLHelpers.TryGetNativePlayer(players[p], _engine, out Player tPlayer))
            {
                continue;
            }

            float dx = tPlayer.Center.X - wx;
            float dy = tPlayer.Center.Y - wy;
            if ((dx * dx) + (dy * dy) <= radiusSq)
            {
                return true;
            }
        }

        return false;
    }
}
