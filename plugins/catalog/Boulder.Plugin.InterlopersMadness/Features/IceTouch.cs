using Boulder.Engine.Api;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.InterlopersMadness;

public sealed class BreakCounter
{
    private readonly Queue<long> _times = new();

    public bool Record(long now, int windowTicks, int moreThan)
    {
        while (_times.Count > 0 && now - _times.Peek() > windowTicks)
        {
            _times.Dequeue();
        }

        _times.Enqueue(now);
        if (_times.Count <= moreThan)
        {
            return false;
        }

        _times.Clear();
        return true;
    }

    public void Reset() => _times.Clear();
}

public static class IceFallCheck
{
    public const float MinFallVelocity = 5f;
    public const int RecentFallGraceTicks = 15;

    public static bool Matches(
        float playerX,
        float playerY,
        int playerWidth,
        int playerHeight,
        float velocityY,
        bool iceSkate,
        bool solidAbove,
        int tileX,
        int tileY,
        long now,
        long lastFastFallTick)
    {
        if (iceSkate || solidAbove)
        {
            return false;
        }

        if (velocityY <= MinFallVelocity && now - lastFastFallTick > RecentFallGraceTicks)
        {
            return false;
        }

        float tileLeft = tileX * 16f;
        if (tileLeft + 16f < playerX - 32f || tileLeft > playerX + playerWidth + 32f)
        {
            return false;
        }

        float tileTop = tileY * 16f;
        float tileBottom = tileTop + 16f;
        float playerBottom = playerY + playerHeight;
        float fallReach = Math.Max(0f, velocityY) * 4f;
        return tileBottom >= playerY - 16f && tileTop <= playerBottom + 64f + fallReach;
    }
}

internal sealed class IceTouch : IFeature
{
    private const long NeverFell = long.MinValue / 2;
    private const byte KillTileAction = 0;

    private readonly IBoulderEngineAccess? _engine;
    private readonly IBoulderServer _server;
    private readonly BuffTracker _buffs;
    private readonly BreakCounter?[] _counters = new BreakCounter[256];
    private readonly long[] _lastFastFallTick = new long[256];
    private IceConfig _config = new();
    private HashSet<int> _iceTypes = new();
    private long _now;

    public string Name => "Ice";
    public bool Enabled => _config.Enabled;

    public IceTouch(IBoulderEngineAccess? engine, IBoulderServer server, BuffTracker buffs)
    {
        _engine = engine;
        _server = server;
        _buffs = buffs;
        Array.Fill(_lastFastFallTick, NeverFell);
    }

    public void Reload(MadnessConfig config)
    {
        _config = config.Ice;
        _iceTypes = new HashSet<int>(_config.IceTileIds);
    }

    public void Update(long tick)
    {
        _now = tick;
        IBoulderEngineAccess? engine = _engine;
        if (engine is null || !Enabled || !_config.Freeze.Enabled)
        {
            return;
        }

        Player[] nativePlayers = engine.Players;
        IReadOnlyList<IBoulderPlayer> online = _server.OnlinePlayers;
        for (int i = 0; i < online.Count; i++)
        {
            int idx = online[i].Index;
            if ((uint)idx >= (uint)nativePlayers.Length || (uint)idx >= (uint)_lastFastFallTick.Length)
            {
                continue;
            }

            Player nativePlayer = nativePlayers[idx];
            if (nativePlayer is { active: true, dead: false } && nativePlayer.velocity.Y > IceFallCheck.MinFallVelocity)
            {
                _lastFastFallTick[idx] = tick;
            }
        }
    }

    public void PlayerLeft(int index)
    {
        if ((uint)index < (uint)_counters.Length)
        {
            _counters[index] = null;
            _lastFastFallTick[index] = NeverFell;
        }
    }

    public void Clear()
    {
        Array.Clear(_counters);
        Array.Fill(_lastFastFallTick, NeverFell);
        _now = 0L;
    }

    public void Tick(IBoulderPlayer player, Player nativePlayer)
    {
        IBoulderEngineAccess? engine = _engine;
        if (engine is null || !_config.Chilled.Enabled || _iceTypes.Count == 0)
        {
            return;
        }

        if (TileTouch.Find(engine, nativePlayer, _config.MarginPixels, _iceTypes.Contains, out _, out _)
            && !Perms.IsImmune(player))
        {
            _buffs.Ensure(player, nativePlayer, _config.Chilled.BuffId, _config.Chilled.DurationTicks);
        }
    }

    public void OnTileEdit(TileEditEvent evt)
    {
        IBoulderEngineAccess? engine = _engine;
        if (engine is null
            || !Enabled
            || evt.IsCancelled
            || !_config.Freeze.Enabled
            || evt.Action != KillTileAction
            || evt.Data != 0)
        {
            return;
        }

        IBoulderPlayer player = evt.Player;
        int idx = player.Index;
        if (!player.IsConnected || (uint)idx >= (uint)engine.Players.Length || (uint)idx >= (uint)_counters.Length)
        {
            return;
        }

        if (TileTouch.TypeAt(engine, evt.TileX, evt.TileY) != TileID.BreakableIce)
        {
            return;
        }

        Player nativePlayer = engine.Players[idx];
        bool solidAbove = evt.TileY > 0 && WorldGen.SolidTile(evt.TileX, evt.TileY - 1, false);
        bool matched = IceFallCheck.Matches(
            nativePlayer.position.X,
            nativePlayer.position.Y,
            nativePlayer.width,
            nativePlayer.height,
            nativePlayer.velocity.Y,
            nativePlayer.iceSkate,
            solidAbove,
            evt.TileX,
            evt.TileY,
            _now,
            _lastFastFallTick[idx]);
        if (!matched)
        {
            return;
        }

        BreakCounter counter = _counters[idx] ??= new BreakCounter();
        if (counter.Record(_now, _config.BreakWindowTicks, _config.BreaksToFreezeMoreThan)
            && !Perms.IsImmune(player))
        {
            player.AddBuff(_config.Freeze.BuffId, _config.Freeze.DurationTicks);
        }
    }
}
