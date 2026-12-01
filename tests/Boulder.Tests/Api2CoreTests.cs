using Boulder.Core.Events;
using Boulder.Core.Extensibility;
using Boulder.Core.Gameplay;
using Boulder.Core.Profiler;
using Boulder.Core.Threading;
using Boulder.Sdk.Events;
using Boulder.Sdk.Gameplay;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Boulder.Tests;

public class Api2CoreTests
{
    private static EventBus NewBus() => new(new TickProfiler(), NullLogger<EventBus>.Instance);

    [Fact]
    public void EventBus_OrdersByPriority_RecordsMutationProvenance_AndDetectsConflicts()
    {
        EventBus bus = NewBus();
        var order = new List<string>();
        bus.Subscribe<PlayerHealEvent>("late", e => { order.Add("late"); e.Amount = 5; }, EventPriority.High);
        bus.Subscribe<PlayerHealEvent>("early", e => { order.Add("early"); e.Amount = 50; }, EventPriority.Low);
        bus.Subscribe<PlayerHealEvent>("mon", e => order.Add("mon"), EventPriority.Monitor);

        var evt = new PlayerHealEvent(null!, 10);
        bus.Publish(evt);

        Assert.Equal(new[] { "early", "late", "mon" }, order);
        Assert.Equal(5, evt.Amount);
        Assert.Equal(2, evt.Mutations.Count);
        Assert.Equal("early", evt.Mutations[0].PluginId);
        EventConflict c = Assert.Single(evt.Conflicts);
        Assert.Equal(("early", "late", "Amount"), (c.FirstPluginId, c.OverwritingPluginId, c.FieldName));
        Assert.Equal(1, bus.GetDiagnostics().Channels.Single().ConflictCount);
    }

    [Fact]
    public void EventBus_StopPropagation_SkipsLaterHandlersButNotMonitor_AndCancelIsAttributed()
    {
        EventBus bus = NewBus();
        var seen = new List<string>();
        bus.Subscribe<PlayerPvpToggleEvent>("a", e => { seen.Add("a"); e.Cancel("no pvp"); e.Context.StopPropagation(); }, EventPriority.Low);
        bus.Subscribe<PlayerPvpToggleEvent>("b", _ => seen.Add("b"), EventPriority.Normal);
        bus.Subscribe<PlayerPvpToggleEvent>("m", _ => seen.Add("m"), EventPriority.Monitor);

        var evt = new PlayerPvpToggleEvent(null!, true);
        bus.Publish(evt);

        Assert.Equal(new[] { "a", "m" }, seen);
        Assert.True(evt.IsCancelled);
        Assert.Equal("a", evt.CancelledBy);
        Assert.Equal("no pvp", evt.CancelReason);
    }

    [Fact]
    public void EventBus_IsolatesExceptions_AndNotifiesSubscriptionCountChanges()
    {
        EventBus bus = NewBus();
        var counts = new List<int>();
        bus.SubscriptionCountChanged += (_, n) => counts.Add(n);
        bus.Subscribe<ServerStoppingEvent>("bad", _ => throw new InvalidOperationException("x"));
        bool ran = false;
        bus.Subscribe<ServerStoppingEvent>("good", _ => ran = true);

        bus.Publish(new ServerStoppingEvent("t"));
        Assert.True(ran);
        Assert.Equal(1, bus.IsolatedExceptions);

        Assert.Equal(1, bus.UnsubscribeOwner("bad"));
        Assert.Equal(new[] { 1, 2, 1 }, counts);
        Assert.True(bus.HasSubscribers<ServerStoppingEvent>());
    }

    private sealed class Double : ICombatRuleProvider
    {
        public void EvaluateDamage(CombatDamageContext c) => c.DamageMultiplier *= 2;
    }

    private sealed class Boom : ICombatRuleProvider
    {
        public int Priority => -1;
        public void EvaluateDamage(CombatDamageContext c) => throw new InvalidOperationException("x");
    }

    private sealed class SkipAi : INpcAiProvider
    {
        public bool AppliesTo(int npcType, int aiStyle) => npcType == 1;
        public void UpdateAi(NpcAiContext c) { c.SkipVanillaAi = true; c.ApplyMutations = true; }
    }

    [Fact]
    public void GameplayRules_ComposeIsolateAndCleanupByOwner()
    {
        var eng = new GameplayRulesEngine(NullLogger<GameplayRulesEngine>.Instance);
        int changed = 0;
        eng.RulesChanged += () => changed++;
        eng.RegisterCombatRule("p1", new Boom());
        eng.RegisterCombatRule("p1", new Double());
        eng.RegisterCombatRule("p2", new Double());

        var ctx = new CombatDamageContext("pvp", 100, 0, false, 0f);
        eng.EvaluateCombat(ctx);
        Assert.Equal(400, ctx.ComputeEffectiveDamage());

        eng.RegisterNpcAiProvider("p2", new SkipAi());
        Assert.True(eng.EvaluateNpcAi(new NpcAiContext(0, 1, 0, 0, 0, 0, 0, 255, 10, 10)));
        Assert.False(eng.EvaluateNpcAi(new NpcAiContext(0, 2, 0, 0, 0, 0, 0, 255, 10, 10)));

        Assert.Equal(2, eng.CleanupOwner("p2"));
        Assert.False(eng.HasNpcAiProviders);
        Assert.True(eng.HasCombatRules);
        Assert.True(changed >= 5);
    }

    [Fact]
    public void ExtensibilityRegistry_PriorityAndExplicitReplacement()
    {
        var reg = new ExtensibilityRegistry();
        var a = new Double();
        var b = new Double();
        reg.RegisterProvider<ICombatRuleProvider>("a", a, priority: 1);
        reg.RegisterProvider<ICombatRuleProvider>("b", b, priority: 9);
        Assert.Same(b, reg.GetPrimaryProvider<ICombatRuleProvider>());
        Assert.Equal(2, reg.GetProviders<ICombatRuleProvider>().Count);

        var c = new Double();
        reg.RegisterProvider<ICombatRuleProvider>("c", c, replaceExisting: true);
        Assert.Single(reg.GetProviders<ICombatRuleProvider>());
        Assert.True(reg.GetAllRegistrations().Single().ReplacedPrevious);
        Assert.Equal(1, reg.CleanupOwner("c"));
        Assert.Null(reg.GetPrimaryProvider<ICombatRuleProvider>());
    }

    [Fact]
    public async Task Dispatcher_MarshalsToMainThread_InlineWhenOnMain_AndCancelsOwnerOnCleanup()
    {
        var queue = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var d = new GameThreadDispatcher(queue.Enqueue);
        var main = new Thread(() =>
        {
            d.BindMainThread();
            while (!stop)
            {
                if (queue.TryDequeue(out Action? w)) { w(); }
                else { Thread.Sleep(1); }
            }
        });
        main.Start();
        SpinWait.SpinUntil(() => d.MainThreadId != -1, 2000);

        Assert.False(d.IsMainThread);
        Assert.Throws<InvalidOperationException>(() => d.AssertMainThread("x"));
        int ranOn = await d.InvokeOnMainThreadAsync(() => Environment.CurrentManagedThreadId);
        Assert.Equal(d.MainThreadId, ranOn);
        await Assert.ThrowsAsync<InvalidOperationException>(() => d.InvokeOnMainThreadAsync<int>(() => throw new InvalidOperationException("y")));

        CancellationToken t = d.GetOwnerCancellationToken("plug");
        Assert.False(t.IsCancellationRequested);
        Assert.Equal(1, d.CleanupOwner("plug"));
        Assert.True(t.IsCancellationRequested);

        stop = true;
        main.Join(2000);
    }

    private volatile bool stop;
}
