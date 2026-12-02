using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Boulder.Core.Events;
using Boulder.Core.Networking;
using Boulder.Core.Profiler;
using Boulder.Core.Services;
using Boulder.Core.Threading;
using Boulder.Hooking;
using Boulder.Protocol;
using Boulder.Protocol.Packets;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging.Abstractions;
using Mono.Cecil.Cil;
using MonoMod.Cil;

namespace Boulder.Benchmarking;

/// <summary>Host-side overhead without a game engine. Run with: dotnet run -c Release -- &lt;output.json&gt;</summary>
internal static class Program
{
    private static long _sink;

    private sealed class Plain : BoulderEvent;

    private sealed class Stoppable : CancellableBoulderEvent;

    private interface IGreeter
    {
        int Greet(int value);
    }

    private sealed class Greeter : IGreeter
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public int Greet(int value) => value + 1;
    }

    private static class Targets
    {
        [MethodImpl(MethodImplOptions.NoInlining)] public static int Unhooked(int v) => v + 1;
        [MethodImpl(MethodImplOptions.NoInlining)] public static int Detoured(int v) => v + 1;
        [MethodImpl(MethodImplOptions.NoInlining)] public static int Prefixed(int v) => v + 1;
        [MethodImpl(MethodImplOptions.NoInlining)] public static int Postfixed(int v) => v + 1;
        [MethodImpl(MethodImplOptions.NoInlining)] public static int Patched(int v) => v + 1;
    }

    private delegate int Orig(int v);

    private sealed class Middleware(string owner) : IPacketMiddleware
    {
        public string OwnerId => owner;
        public int Priority => 0;
        public void Handle(ref PacketContext context) => _sink += context.RawPacketId;
    }

    private sealed class NullTransport : IPacketTransport
    {
        public void SendRawPacket(int playerIndex, byte[] framedPacket) { }
        public void BroadcastRawPacket(byte[] framedPacket, int excludePlayerIndex) { }
        public void SendNetMessage(PacketId packetId, int remoteClient, int ignoreClient, string? text, int number,
            float number2, float number3, float number4, int number5, int number6, int number7) { }
    }

    private static int Main(string[] args)
    {
        var results = new List<Measurement>();
        Events(results);
        Packets(results);
        Services(results);
        Hooks(results);
        Dispatcher(results);

        var report = new
        {
            machine = new
            {
                os = RuntimeInformation.OSDescription,
                runtime = RuntimeInformation.FrameworkDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                logicalProcessors = Environment.ProcessorCount
            },
            results
        };
        string path = args.Length > 0 ? args[0] : "bench-host.json";
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        foreach (Measurement m in results)
        {
            Console.WriteLine($"{m.Group,-22} {m.Name,-52} median {m.MedianNs,10:0.0} ns  mean {m.MeanNs,10:0.0}  sd {m.StdDevNs,8:0.0}  {m.BytesPerOperation,7:0} B");
        }

        return _sink == long.MinValue ? 1 : 0;
    }

    private static void Events(List<Measurement> results)
    {
        const int Ops = 100_000;
        foreach (int subscribers in new[] { 0, 1, 10 })
        {
            var bus = new EventBus(new TickProfiler(), NullLogger<EventBus>.Instance);
            for (int i = 0; i < subscribers; i++)
            {
                bus.Subscribe<Plain>($"p{i}", _ => _sink++);
            }

            results.Add(Measure.Run("event dispatch", $"allocate and publish, {subscribers} subscriber(s)", Ops, n =>
            {
                for (int i = 0; i < n; i++) bus.Publish(new Plain());
            }));
        }

        var guard = new EventBus(new TickProfiler(), NullLogger<EventBus>.Instance);
        results.Add(Measure.Run("event dispatch", "HasSubscribers check, nobody listening (host fast path)", Ops, n =>
        {
            for (int i = 0; i < n; i++) _sink += guard.HasSubscribers<Plain>() ? 1 : 0;
        }));

        foreach (bool cancel in new[] { false, true })
        {
            var bus = new EventBus(new TickProfiler(), NullLogger<EventBus>.Instance);
            bus.Subscribe<Stoppable>("p", e => { if (cancel) e.Cancel("bench"); });
            results.Add(Measure.Run("event cancellation", cancel ? "one handler that cancels" : "one handler that does not cancel", Ops, n =>
            {
                for (int i = 0; i < n; i++) bus.Publish(new Stoppable());
            }));
        }
    }

    private static void Packets(List<Measurement> results)
    {
        const int Ops = 100_000;
        byte[] payload = [1, 50, 0];
        foreach (int count in new[] { 0, 1, 10 })
        {
            var pipeline = new PacketPipeline();
            for (int i = 0; i < count; i++) pipeline.Register(new Middleware($"p{i}"));
            results.Add(Measure.Run("packet middleware", $"PacketPipeline.Execute, {count} middleware(s)", Ops, n =>
            {
                for (int i = 0; i < n; i++) _sink += pipeline.Execute(0, PacketDirection.Inbound, 35, payload, out _) ? 1 : 0;
            }));
        }

        var service = new PacketService(new NullTransport(), NullLogger<PacketService>.Instance);
        service.RegisterHandler<PlayerHealPacket>("p", PacketId.EffectHeal, c => _sink += c.Packet.Amount);
        results.Add(Measure.Run("packet middleware", "PacketService typed handler (read)", Ops, n =>
        {
            for (int i = 0; i < n; i++) service.Process(0, PacketDirection.Inbound, 35, payload, out _, out _);
        }));
    }

    private static void Services(List<Measurement> results)
    {
        const int Ops = 200_000;
        IGreeter direct = new Greeter();
        var registry = new PluginServiceRegistry();
        registry.Register<IGreeter>("provider", direct);
        results.Add(Measure.Run("plugin services", "direct interface call (baseline)", Ops, n =>
        {
            for (int i = 0; i < n; i++) _sink += direct.Greet(i);
        }));
        results.Add(Measure.Run("plugin services", "resolve from registry, then call", Ops, n =>
        {
            for (int i = 0; i < n; i++)
                if (registry.TryResolve<IGreeter>(out IGreeter? service)) _sink += service!.Greet(i);
        }));
    }

    private static void Hooks(List<Measurement> results)
    {
        const int Ops = 100_000;
        using var hooks = new HookManager(NullLogger<HookManager>.Instance);
        System.Reflection.MethodInfo Method(string name) => typeof(Targets).GetMethod(name)!;

        results.Add(Measure.Run("hooks (managed)", "unhooked method (baseline)", Ops, n =>
        {
            for (int i = 0; i < n; i++) _sink += Targets.Unhooked(i);
        }));
        hooks.AddOnHook("b", Method(nameof(Targets.Detoured)), new Func<Orig, int, int>((orig, v) => orig(v)));
        results.Add(Measure.Run("hooks (managed)", "RuntimeDetour (AddOnHook) calling orig", Ops, n =>
        {
            for (int i = 0; i < n; i++) _sink += Targets.Detoured(i);
        }));
        hooks.AddPrefix("b", Method(nameof(Targets.Prefixed)), _ => { });
        results.Add(Measure.Run("hooks (managed)", "managed prefix (boxing and DynamicInvoke)", Ops, n =>
        {
            for (int i = 0; i < n; i++) _sink += Targets.Prefixed(i);
        }));
        hooks.AddPostfix("b", Method(nameof(Targets.Postfixed)), _ => { });
        results.Add(Measure.Run("hooks (managed)", "managed postfix", Ops, n =>
        {
            for (int i = 0; i < n; i++) _sink += Targets.Postfixed(i);
        }));
        hooks.AddILHook("b", Method(nameof(Targets.Patched)), il =>
        {
            var cursor = new ILCursor(il);
            while (cursor.TryGotoNext(MoveType.Before, x => x.OpCode == OpCodes.Ret))
            {
                cursor.Emit(OpCodes.Ldc_I4_1);
                cursor.Emit(OpCodes.Add);
                cursor.Index++;
            }
        });
        results.Add(Measure.Run("hooks (managed)", "IL hook (two inlined instructions)", Ops, n =>
        {
            for (int i = 0; i < n; i++) _sink += Targets.Patched(i);
        }));
    }

    private static void Dispatcher(List<Measurement> results)
    {
        using var queue = new BlockingCollection<Action>();
        var dispatcher = new GameThreadDispatcher(queue.Add);
        var pump = new Thread(() =>
        {
            dispatcher.BindMainThread();
            foreach (Action work in queue.GetConsumingEnumerable()) work();
        }) { IsBackground = true };
        pump.Start();

        results.Add(Measure.Run("game thread dispatcher", "cross-thread InvokeOnMainThreadAsync, idle pump (not a 60 TPS loop)", 2_000, n =>
        {
            for (int i = 0; i < n; i++) _sink += dispatcher.InvokeOnMainThreadAsync(() => 1).GetAwaiter().GetResult();
        }));
        dispatcher.InvokeOnMainThreadAsync(() =>
        {
            results.Add(Measure.Run("game thread dispatcher", "InvokeOnMainThreadAsync already on the game thread", 100_000, n =>
            {
                for (int i = 0; i < n; i++) _sink += dispatcher.InvokeOnMainThreadAsync(() => 1).Result;
            }));
            return 0;
        }).GetAwaiter().GetResult();
        queue.CompleteAdding();
        pump.Join();
    }
}
