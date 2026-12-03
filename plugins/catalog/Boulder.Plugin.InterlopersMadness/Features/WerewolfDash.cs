using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Terraria;

namespace Boulder.Plugin.InterlopersMadness;

public static class DashRules
{
    public static bool CanStart(
        long now,
        long cooldownUntil,
        bool grounded,
        double dxPixels,
        double dyPixels,
        double minPixels,
        double maxPixels,
        double maxHeightPixels,
        Func<bool> lineOfSight)
    {
        if (now < cooldownUntil || !grounded)
        {
            return false;
        }

        double absDx = Math.Abs(dxPixels);
        if (absDx < minPixels || absDx > maxPixels || Math.Abs(dyPixels) > maxHeightPixels)
        {
            return false;
        }

        return lineOfSight();
    }

    public static int Direction(double dxPixels) => dxPixels >= 0.0 ? 1 : -1;
}

internal sealed class WerewolfDash : IFeature
{
    private const int CheckEveryTicks = 3;

    private readonly IBoulderEngineAccess? _engine;
    private readonly IBoulderServer _server;
    private readonly long[] _cooldownUntil = new long[Main.maxNPCs + 1];
    private readonly long[] _dashUntil = new long[Main.maxNPCs + 1];
    private readonly int[] _dashDirection = new int[Main.maxNPCs + 1];
    private WerewolfDashConfig _config = new();

    public string Name => "WerewolfDash";
    public bool Enabled => _config.Enabled;

    public WerewolfDash(IBoulderEngineAccess? engine, IBoulderServer server)
    {
        _engine = engine;
        _server = server;
    }

    public void Reload(MadnessConfig config) => _config = config.WerewolfDash;

    public void Clear()
    {
        Array.Clear(_cooldownUntil);
        Array.Clear(_dashUntil);
        Array.Clear(_dashDirection);
    }

    public void Update(long tick)
    {
        IBoulderEngineAccess? engine = _engine;
        if (engine is null || !Enabled)
        {
            return;
        }

        NPC[] npcs = engine.Npcs;
        int limit = Math.Min(Main.maxNPCs, npcs.Length);
        for (int i = 0; i < limit; i++)
        {
            NPC npc = npcs[i];
            if (npc is null || !npc.active || npc.type != _config.NpcId || npc.life <= 0)
            {
                _dashUntil[i] = 0L;
                _cooldownUntil[i] = 0L;
                continue;
            }

            if (tick < _dashUntil[i])
            {
                StepActiveDash(engine, npc, i, tick);
            }
            else if (tick % CheckEveryTicks == 0L)
            {
                TryStart(engine, npc, i, tick);
            }
        }
    }

    private void StepActiveDash(IBoulderEngineAccess engine, NPC npc, int index, long tick)
    {
        if (npc.collideX)
        {
            _dashUntil[index] = 0L;
            return;
        }

        Push(engine, npc, _dashDirection[index], hop: false, sync: tick % CheckEveryTicks == 0L);
    }

    private void TryStart(IBoulderEngineAccess engine, NPC npc, int index, long tick)
    {
        int targetIndex = npc.target;
        if ((uint)targetIndex >= 255u || (uint)targetIndex >= (uint)engine.Players.Length)
        {
            return;
        }

        Player target = engine.Players[targetIndex];
        if (target is null || !target.active || target.dead)
        {
            return;
        }

        IBoulderPlayer? boulderPlayer = _server.GetPlayer(targetIndex);
        if (boulderPlayer is not null && Perms.IsImmune(boulderPlayer))
        {
            return;
        }

        double dxPixels = target.Center.X - npc.Center.X;
        double dyPixels = target.Center.Y - npc.Center.Y;
        bool canStart = DashRules.CanStart(
            tick,
            _cooldownUntil[index],
            npc.velocity.Y == 0f,
            dxPixels,
            dyPixels,
            _config.MinRangeTiles * 16.0,
            _config.MaxRangeTiles * 16.0,
            _config.MaxHeightDifferenceTiles * 16.0,
            () => Collision.CanHit(npc.position, npc.width, npc.height, target.position, target.width, target.height));
        if (!canStart)
        {
            return;
        }

        int direction = DashRules.Direction(dxPixels);
        _dashDirection[index] = direction;
        _dashUntil[index] = tick + _config.DurationTicks;
        _cooldownUntil[index] = tick + _config.CooldownTicks;
        npc.direction = direction;
        npc.spriteDirection = direction;
        Push(engine, npc, direction, hop: true, sync: true);
    }

    private void Push(IBoulderEngineAccess engine, NPC npc, int direction, bool hop, bool sync)
    {
        npc.velocity.X = direction * _config.Speed;
        if (hop)
        {
            npc.velocity.Y = -_config.HopSpeed;
        }

        if (sync)
        {
            npc.netUpdate = true;
            engine.SendNetMessage((int)PacketId.NpcUpdate, -1, -1, null, npc.whoAmI);
        }
    }
}
