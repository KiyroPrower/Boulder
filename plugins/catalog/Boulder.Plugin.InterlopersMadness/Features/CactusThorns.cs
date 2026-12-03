using Boulder.Engine.Api;
using Boulder.Sdk;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.InterlopersMadness;

public static class CactusScan
{
    public const int Ebonsand = 112;
    public const int Pearlsand = 116;
    public const int Crimsand = 234;

    public static bool IsEvilSand(int tileType) =>
        tileType == Ebonsand || tileType == Pearlsand || tileType == Crimsand;

    public static bool GrowsOnEvilSand(
        Func<int, int, int> typeAt,
        int x,
        int y,
        int cactusType,
        int maxTiles = 64)
    {
        HashSet<(int, int)> visited = new() { (x, y) };
        Queue<(int, int)> queue = new();
        queue.Enqueue((x, y));

        while (queue.Count > 0)
        {
            (int cx, int cy) = queue.Dequeue();
            int below = typeAt(cx, cy + 1);
            if (below != cactusType && below >= 0 && IsEvilSand(below))
            {
                return true;
            }

            EnqueueNeighbors(typeAt, cx, cy, cactusType, maxTiles, visited, queue);
        }

        return false;
    }

    private static void EnqueueNeighbors(
        Func<int, int, int> typeAt,
        int cx,
        int cy,
        int cactusType,
        int maxTiles,
        HashSet<(int, int)> visited,
        Queue<(int, int)> queue)
    {
        ReadOnlySpan<(int X, int Y)> neighbors =
        [
            (cx, cy + 1),
            (cx, cy - 1),
            (cx - 1, cy),
            (cx + 1, cy)
        ];

        for (int i = 0; i < neighbors.Length; i++)
        {
            if (visited.Count >= maxTiles)
            {
                break;
            }

            (int nx, int ny) = neighbors[i];
            if (typeAt(nx, ny) == cactusType && visited.Add((nx, ny)))
            {
                queue.Enqueue((nx, ny));
            }
        }
    }
}

internal sealed class CactusThorns : IFeature
{
    private const long NeverHit = long.MinValue / 2;

    private readonly IBoulderEngineAccess? _engine;
    private readonly long[] _lastHit = new long[256];
    private CactusConfig _config = new();
    private long _now;

    public string Name => "Cactus";
    public bool Enabled => _config.Enabled;

    public CactusThorns(IBoulderEngineAccess? engine)
    {
        _engine = engine;
        Array.Fill(_lastHit, NeverHit);
    }

    public void Reload(MadnessConfig config) => _config = config.Cactus;

    public void Update(long tick) => _now = tick;

    public void PlayerLeft(int index)
    {
        if ((uint)index < (uint)_lastHit.Length)
        {
            _lastHit[index] = NeverHit;
        }
    }

    public void Clear() => Array.Fill(_lastHit, NeverHit);

    public void Tick(IBoulderPlayer player, Player nativePlayer)
    {
        IBoulderEngineAccess? engine = _engine;
        int index = player.Index;
        if (engine is null || (uint)index >= (uint)_lastHit.Length)
        {
            return;
        }

        if (_now - _lastHit[index] < _config.CooldownTicks)
        {
            return;
        }

        if (!TileTouch.Find(engine, nativePlayer, _config.MarginPixels, static t => t == TileID.Cactus, out int tileX, out int tileY))
        {
            return;
        }

        if (Perms.IsImmune(player))
        {
            return;
        }

        bool onEvilSand = CactusScan.GrowsOnEvilSand(
            (x, y) => TileTouch.TypeAt(engine, x, y),
            tileX,
            tileY,
            TileID.Cactus);
        int damage = onEvilSand ? _config.EvilDamage : _config.Damage;
        if (damage <= 0)
        {
            return;
        }

        _lastHit[index] = _now;
        int direction = nativePlayer.Center.X < tileX * 16 + 8 ? -1 : 1;
        PlayerDeathReason reason = PlayerDeathReason.ByCustomReason(FormatDeathMessage(_config.DeathMessage, player.Name));
        engine.VersionAdapter.SendPlayerHurt(
            index,
            reason,
            damage,
            direction,
            critical: false,
            pvp: false,
            cooldownCounter: 0);
    }

    private static string FormatDeathMessage(string template, string playerName)
    {
        try
        {
            return string.Format(template, playerName);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}
