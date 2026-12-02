using System.Collections.Concurrent;
using System.Reflection;
using OTAPI;
using Terraria;
using Terraria.ID;

namespace Boulder.EventLab;

/// <summary>
/// Explains where inbound packets stop. One observer is subscribed to OTAPI's GetData before the bridge attaches
/// (it runs first) and one after startup (it runs last), so a packet cancelled in between was consumed by the
/// handlers listed in the dumped invocation list. Observation only: nothing is changed.
/// </summary>
public sealed partial class LabPlugin
{
    private readonly ConcurrentDictionary<int, (int First, int CancelledAtEnd)> _trace = new();

    private void TraceFirst(object? sender, Hooks.MessageBuffer.GetDataEventArgs args) =>
        _trace.AddOrUpdate(args.PacketId, (1, 0), (_, s) => (s.First + 1, s.CancelledAtEnd));

    private void TraceLast(object? sender, Hooks.MessageBuffer.GetDataEventArgs args)
    {
        if (args.Result == HookResult.Cancel)
        {
            _trace.AddOrUpdate(args.PacketId, (0, 1), (_, s) => (s.First, s.CancelledAtEnd + 1));
        }
    }

    private static string DescribeChain()
    {
        FieldInfo? field = typeof(Hooks.MessageBuffer).GetField("GetData", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Delegate[] chain = (field?.GetValue(null) as Delegate)?.GetInvocationList() ?? Array.Empty<Delegate>();
        return string.Join(" -> ", chain.Select(d => $"{d.Method.DeclaringType?.Assembly.GetName().Name}:{d.Method.DeclaringType?.Name}.{d.Method.Name}"));
    }

    private async Task RunTraceSuiteAsync()
    {
        Hooks.MessageBuffer.GetData += TraceLast;
        Record("chain", "GetData invocation order", true, DescribeChain());

        // Count what reaches Boulder's own event bus, which sits wherever Boulder subscribed in that chain.
        var reached = new ConcurrentDictionary<int, int>();
        _context.Subscribe<Boulder.Sdk.Events.PacketReceivedEvent>(e => reached.AddOrUpdate(e.RawPacketId, 1, (_, n) => n + 1));

        bool joined = await JoinBots();
        Record("lab", "two clients joined", joined);
        if (!joined)
        {
            return;
        }

        await Settle(180); // Let anti-cheat join grace periods end.
        _trace.Clear();
        reached.Clear();
        (_ox, _oy) = await Game(() => (Main.spawnTileX + 25, Main.spawnTileY - 50));
        await ResetArea();

        async Task Probe(string action, int packetId, Action send, Func<bool> engineChanged)
        {
            _trace.TryRemove(packetId, out _);
            reached.TryRemove(packetId, out _);
            send();
            await Settle(30);
            (int first, int cancelled) = _trace.GetValueOrDefault(packetId);
            bool changed = await Game(engineChanged);
            Record(action, $"packet {packetId}", true,
                $"seenBeforeBridge={first} cancelledByEndOfChain={cancelled} reachedBoulder={reached.GetValueOrDefault(packetId)} engineApplied={changed}");
        }

        await Game(() => { PlayerA.SpawnX = -1; });
        await Probe("spawn (recall)", 12, () => _a.Spawn(2, 50, 60), () => PlayerA.SpawnX == 50);
        await Probe("team change", 45, () => Team(_a, 2), () => PlayerA.team == 2);
        await Probe("pvp toggle", 30, () => Pvp(_a, true), () => PlayerA.hostile);
        await Game(() => { PlayerA.position = new Microsoft.Xna.Framework.Vector2((_ox + 2) * 16, (_oy + 7) * 16); });
        Slot(_a, 0, ItemID.DirtBlock, 99);
        Move(_a, await Game(() => PlayerA.position), false, 0);
        await Settle(30);
        await Probe("tile place (holding dirt)", 17, () => Tile(_a, 1, _ox, _oy + 9, TileID.Dirt), () => Main.tile[_ox, _oy + 9].active());
        await Game(() => SetSolid(_ox + 3, _oy + 9, TileID.Stone));
        await Probe("tile break", 17, () => Tile(_a, 0, _ox + 3, _oy + 9), () => !Main.tile[_ox + 3, _oy + 9].active());
        await Probe("heal effect", 35, () => Heal(_a, 20), () => true);
        await Probe("chat", 82, () => Chat(_a, "trace"), () => true);

        // Same actions with the state a real client would have.
        await Task.Delay(6500); // Let any anti-spam window between team and PvP changes pass.
        await Game(() => PlayerA.hostile = false);
        await Probe("pvp toggle after 6s pause", 30, () => Pvp(_a, true), () => PlayerA.hostile);
        await Task.Delay(6500);
        await Game(() => PlayerA.team = 0);
        await Probe("team change after 6s pause", 45, () => Team(_a, 3), () => PlayerA.team == 3);
        Slot(_a, 0, ItemID.CopperPickaxe, 1);
        Move(_a, await Game(() => PlayerA.position), false, 0);
        await Settle(30);
        await Game(() => SetSolid(_ox + 3, _oy + 9, TileID.Stone));
        await Probe("tile break holding a pickaxe", 17, () => Tile(_a, 0, _ox + 3, _oy + 9), () => !Main.tile[_ox + 3, _oy + 9].active());

        Hooks.MessageBuffer.GetData -= TraceLast;
        _a.Dispose();
        _b.Dispose();
    }
}
