using Boulder.Engine.Api;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Terraria;

namespace Boulder.Plugin.InterlopersMadness;

public static class SporeMath
{
    public static int Stack(long now, long expiresAt, int perBlock, int cap) =>
        (int)Math.Min(cap, Math.Max(0L, expiresAt - now) + perBlock);
}

internal sealed class ChlorophyteSpores : IFeature
{
    private const byte KillTileAction = 0;

    private readonly IBoulderEngineAccess? _engine;
    private readonly long[] _expiresAt = new long[256];
    private ChlorophyteConfig _config = new();
    private HashSet<int> _tiles = new();
    private long _now;

    public string Name => "Chlorophyte";
    public bool Enabled => _config.Enabled;

    public ChlorophyteSpores(IBoulderEngineAccess? engine)
    {
        _engine = engine;
    }

    public void Reload(MadnessConfig config)
    {
        _config = config.Chlorophyte;
        _tiles = new HashSet<int>(_config.TileIds);
    }

    public void Update(long tick) => _now = tick;

    public void PlayerLeft(int index)
    {
        if ((uint)index < (uint)_expiresAt.Length)
        {
            _expiresAt[index] = 0L;
        }
    }

    public void Clear() => Array.Clear(_expiresAt);

    public void OnTileEdit(TileEditEvent evt)
    {
        IBoulderEngineAccess? engine = _engine;
        if (engine is null
            || !Enabled
            || evt.IsCancelled
            || !_config.Spored.Enabled
            || evt.Action != KillTileAction
            || evt.Data != 0)
        {
            return;
        }

        IBoulderPlayer player = evt.Player;
        int idx = player.Index;
        if (!player.IsConnected || (uint)idx >= (uint)engine.Players.Length || (uint)idx >= (uint)_expiresAt.Length)
        {
            return;
        }

        Player nativePlayer = engine.Players[idx];
        if (nativePlayer is null || nativePlayer.dead)
        {
            return;
        }

        int tileType = TileTouch.TypeAt(engine, evt.TileX, evt.TileY);
        if (tileType >= 0 && _tiles.Contains(tileType) && !Perms.IsImmune(player))
        {
            int duration = SporeMath.Stack(_now, _expiresAt[idx], _config.TicksPerBlock, _config.MaxTicks);
            _expiresAt[idx] = _now + duration;
            player.AddBuff(_config.Spored.BuffId, duration);
        }
    }
}
