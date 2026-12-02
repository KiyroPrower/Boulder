using System.Diagnostics;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Extensibility;
using Boulder.Sdk.Gameplay;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using OTAPI;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Events;
using Terraria.Net.Sockets;

namespace Boulder.Engine.Otapi.Events;

/// <summary>
/// Publishes engine-sourced API 2.0 events. Every detour is attached only while an event channel,
/// gameplay rule, or entity-behavior provider needs it, so an idle server pays nothing.
/// Handlers run on the thread that called the engine method (the game loop, except world load/generation).
/// </summary>
internal sealed class EngineEventBridge : IDisposable
{
    private const int NoProjectile = 1000;
    private const int NoWorldItem = 400;

    private readonly IEventBus _events;
    private readonly Func<IGameplayRulesEngine?> _rules;
    private readonly Func<IExtensibilityRegistry?> _extensibility;
    private readonly Func<int, IBoulderPlayer?> _getPlayer;
    private readonly ILogger _logger;
    private readonly List<LazyDetour> _detours = new();
    private readonly object _sync = new();

    private volatile bool _active;
    private WorldFlags? _lastFlags;
    private (bool Raining, float Wind)? _lastWeather;

    public EngineEventBridge(
        IEventBus events,
        Func<IGameplayRulesEngine?> rules,
        Func<IExtensibilityRegistry?> extensibility,
        Func<int, IBoulderPlayer?> getPlayer,
        ILogger logger)
    {
        _events = events;
        _rules = rules;
        _extensibility = extensibility;
        _getPlayer = getPlayer;
        _logger = logger;
        DefineDetours();
    }

    public IReadOnlyList<string> AttachedDetours
    {
        get
        {
            lock (_sync)
            {
                return _detours.Where(d => d.IsAttached).Select(d => d.Name).ToArray();
            }
        }
    }

    /// <summary>Starts attaching detours on demand. Call once the engine environment is initialized.</summary>
    public void Activate()
    {
        _events.SubscriptionCountChanged += OnSubscriptionsChanged;
        if (_rules() is { } rules)
        {
            rules.RulesChanged += Sync;
        }

        _active = true;
        Sync();
    }

    public void Sync()
    {
        lock (_sync)
        {
            foreach (LazyDetour detour in _detours)
            {
                detour.Sync(_active, _logger);
            }
        }
    }

    public void Dispose()
    {
        _events.SubscriptionCountChanged -= OnSubscriptionsChanged;
        if (_rules() is { } rules)
        {
            rules.RulesChanged -= Sync;
        }

        _active = false;
        Sync();
    }

    private void OnSubscriptionsChanged(Type eventType, int count) => Sync();

    private bool Wants<T>() where T : BoulderEvent => _events.HasSubscribers<T>();

    private bool HasEntityBehaviors => _extensibility()?.GetProviders<IEntityBehaviorProvider>().Count > 0;

    private void Define(string name, Func<bool> needed, Action attach, Action detach) =>
        _detours.Add(new LazyDetour(name, needed, attach, detach));

    private void DefineDetours()
    {
        Define("NPC.NewNPC",
            () => Wants<NpcSpawnAttemptEvent>() || _rules() is { HasSpawnRules: true },
            () => On.Terraria.NPC.NewNPC += OnNewNpc,
            () => On.Terraria.NPC.NewNPC -= OnNewNpc);
        Define("NPC.AI",
            () => Wants<NpcAiUpdateEvent>() || _rules() is { HasNpcAiProviders: true } || HasEntityBehaviors,
            () => On.Terraria.NPC.AI += OnNpcAi,
            () => On.Terraria.NPC.AI -= OnNpcAi);
        Define("NPC.TargetClosest",
            Wants<NpcTargetChangeEvent>,
            () => On.Terraria.NPC.TargetClosest += OnTargetClosest,
            () => On.Terraria.NPC.TargetClosest -= OnTargetClosest);
        Define("NPC.StrikeNPC",
            () => Wants<NpcHurtEvent>() || Wants<ProjectileDamageEvent>() || _rules() is { HasCombatRules: true },
            () => On.Terraria.NPC.StrikeNPC += OnStrikeNpc,
            () => On.Terraria.NPC.StrikeNPC -= OnStrikeNpc);
        Define("NPC.HealEffect",
            Wants<NpcHealEvent>,
            () => On.Terraria.NPC.HealEffect_int_bool += OnNpcHealEffect,
            () => On.Terraria.NPC.HealEffect_int_bool -= OnNpcHealEffect);
        Define("NPC.CheckActive",
            Wants<NpcDespawnEvent>,
            () => On.Terraria.NPC.CheckActive += OnNpcCheckActive,
            () => On.Terraria.NPC.CheckActive -= OnNpcCheckActive);
        Define("OTAPI.NPC.DropLoot",
            () => Wants<NpcLootEvent>() || Wants<NpcDropEvent>() || _rules() is { HasLootRules: true },
            () =>
            {
                Hooks.NPC.DropLoot += OnDropLoot;
                Hooks.NPC.BossBag += OnBossBag;
            },
            () =>
            {
                Hooks.NPC.DropLoot -= OnDropLoot;
                Hooks.NPC.BossBag -= OnBossBag;
            });
        Define("Projectile.NewProjectile",
            Wants<ProjectileSpawnEvent>,
            () => On.Terraria.Projectile.NewProjectile_IEntitySource_float_float_float_float_int_int_float_int_float_float_float_NewProjectileModifier += OnNewProjectile,
            () => On.Terraria.Projectile.NewProjectile_IEntitySource_float_float_float_float_int_int_float_int_float_float_float_NewProjectileModifier -= OnNewProjectile);
        Define("Projectile.AI",
            () => Wants<ProjectileUpdateEvent>() || HasEntityBehaviors,
            () => On.Terraria.Projectile.AI += OnProjectileAi,
            () => On.Terraria.Projectile.AI -= OnProjectileAi);
        Define("Projectile.Kill",
            Wants<ProjectileKillEvent>,
            () => On.Terraria.Projectile.Kill += OnProjectileKill,
            () => On.Terraria.Projectile.Kill -= OnProjectileKill);
        Define("Projectile.HandleMovement",
            Wants<ProjectileCollisionEvent>,
            () => On.Terraria.Projectile.HandleMovement += OnProjectileMovement,
            () => On.Terraria.Projectile.HandleMovement -= OnProjectileMovement);
        Define("Item.NewItem",
            Wants<ItemCreateEvent>,
            () => On.Terraria.Item.NewItem_IEntitySource_Vector2_int_int_int_NewItemOwnership_Nullable1_NewItemModifier_bool += OnNewItem,
            () => On.Terraria.Item.NewItem_IEntitySource_Vector2_int_int_int_NewItemOwnership_Nullable1_NewItemModifier_bool -= OnNewItem);
        Define("WorldItem.GetShimmered",
            Wants<ItemTransformEvent>,
            () => On.Terraria.WorldItem.GetShimmered += OnShimmered,
            () => On.Terraria.WorldItem.GetShimmered -= OnShimmered);
        Define("WorldFile.SaveWorld",
            () => Wants<WorldSavingEvent>() || Wants<WorldSavedEvent>(),
            () => On.Terraria.IO.WorldFile.SaveWorld += OnSaveWorld,
            () => On.Terraria.IO.WorldFile.SaveWorld -= OnSaveWorld);
        Define("WorldGen.GenerateWorld",
            Wants<WorldGenerationEvent>,
            () => On.Terraria.WorldGen.GenerateWorld += OnGenerateWorld,
            () => On.Terraria.WorldGen.GenerateWorld -= OnGenerateWorld);
        Define("GenPass.Apply",
            Wants<WorldGenerationStepEvent>,
            () => On.Terraria.WorldBuilding.GenPass.Apply += OnGenPassApply,
            () => On.Terraria.WorldBuilding.GenPass.Apply -= OnGenPassApply);
        Define("Main.StartInvasion",
            Wants<WorldInvasionEvent>,
            () => On.Terraria.Main.StartInvasion += OnStartInvasion,
            () => On.Terraria.Main.StartInvasion -= OnStartInvasion);
        Define("WorldGen.StartHardmode",
            () => Wants<WorldEventStartEvent>() || _rules() is { HasWorldInteractionRules: true },
            () => On.Terraria.WorldGen.StartHardmode += OnStartHardmode,
            () => On.Terraria.WorldGen.StartHardmode -= OnStartHardmode);
        Define("Main.UpdateTime",
            Wants<WorldTimeUpdateEvent>,
            () => On.Terraria.Main.UpdateTime += OnUpdateTime,
            () => On.Terraria.Main.UpdateTime -= OnUpdateTime);
        Define("Netplay.OnConnectionAccepted",
#if BOULDER_TERRARIA_1458
            () => Wants<ConnectionAttemptEvent>() || Wants<ConnectionEstablishedEvent>(),
#else
            Wants<ConnectionAttemptEvent>,
#endif
            () => On.Terraria.Netplay.OnConnectionAccepted += OnConnectionAccepted,
            () => On.Terraria.Netplay.OnConnectionAccepted -= OnConnectionAccepted);
#if !BOULDER_TERRARIA_1458
        // 1.4.6.1 only queues the socket on accept; the slot is assigned later by RemoteClient.Activate.
        Define("RemoteClient.Activate",
            Wants<ConnectionEstablishedEvent>,
            () => On.Terraria.RemoteClient.Activate += OnClientActivate,
            () => On.Terraria.RemoteClient.Activate -= OnClientActivate);
#endif
    }

    private bool Passes<T>(T evt) where T : CancellableBoulderEvent
    {
        _events.Publish(evt);
        return !evt.IsCancelled;
    }

    private void TickBehaviors(string kind, int index)
    {
        if (_extensibility() is not { } extensibility)
        {
            return;
        }

        foreach (IEntityBehaviorProvider behavior in extensibility.GetProviders<IEntityBehaviorProvider>())
        {
            try
            {
                behavior.OnEntityTick(kind, index);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Entity behavior '{Behavior}' failed on {Kind} #{Index}.", behavior.BehaviorName, kind, index);
            }
        }
    }

    // ---- NPC ----

    private int OnNewNpc(On.Terraria.NPC.orig_NewNPC orig, IEntitySource source, int x, int y, int type, int start,
        float ai0, float ai1, float ai2, float ai3, int target)
    {
        IGameplayRulesEngine? rules = _rules();
        if (rules is { HasSpawnRules: true })
        {
            var context = new SpawnRuleContext(type, x, y, target);
            rules.EvaluateSpawn(context);
            if (context.IsDenied)
            {
                return Main.maxNPCs;
            }

            (type, x, y) = (context.NpcType, context.X, context.Y);
        }

        if (Wants<NpcSpawnAttemptEvent>())
        {
            var evt = new NpcSpawnAttemptEvent(type, x, y, target);
            if (!Passes(evt))
            {
                return Main.maxNPCs;
            }

            (type, x, y) = (evt.NpcType, evt.X, evt.Y);
        }

        return orig(source, x, y, type, start, ai0, ai1, ai2, ai3, target);
    }

    private void OnNpcAi(On.Terraria.NPC.orig_AI orig, NPC self)
    {
        if (Wants<NpcAiUpdateEvent>() && !Passes(new NpcAiUpdateEvent(self.whoAmI, self.type, self.aiStyle,
                self.position.X, self.position.Y, self.velocity.X, self.velocity.Y, self.target)))
        {
            return;
        }

        NpcAiContext? context = null;
        bool skipVanilla = false;
        IGameplayRulesEngine? rules = _rules();
        if (rules is { HasNpcAiProviders: true })
        {
            context = new NpcAiContext(self.whoAmI, self.type, self.aiStyle, self.position.X, self.position.Y,
                self.velocity.X, self.velocity.Y, self.target, self.life, self.lifeMax);
            skipVanilla = rules.EvaluateNpcAi(context);
        }

        if (!skipVanilla)
        {
            orig(self);
        }

        // Applied after vanilla AI so a provider's values win for this tick.
        if (context is { ApplyMutations: true })
        {
            self.position = new Vector2(context.X, context.Y);
            self.velocity = new Vector2(context.VelocityX, context.VelocityY);
            self.target = Math.Clamp(context.TargetPlayerIndex, 0, 255);

            // shortcut: syncs mutated NPCs every 6th tick; make it provider-configurable if smoother motion is needed.
            if ((Main.GameUpdateCount + (uint)self.whoAmI) % 6 == 0)
            {
                self.netUpdate = true;
            }
        }

        TickBehaviors("npc", self.whoAmI);
    }

    private void OnTargetClosest(On.Terraria.NPC.orig_TargetClosest orig, NPC self, bool faceTarget)
    {
        int before = self.target;
        orig(self, faceTarget);
        if (self.target == before)
        {
            return;
        }

        var evt = new NpcTargetChangeEvent(self.whoAmI, self.type, before, self.target);
        self.target = Passes(evt) ? Math.Clamp(evt.NewTargetIndex, 0, 255) : before;
    }

    private int OnStrikeNpc(On.Terraria.NPC.orig_StrikeNPC orig, NPC self, int damage, float knockBack, int hitDirection,
        bool crit, bool fromNet, int owner, Entity entity)
    {
        int originalDamage = damage;
        IBoulderPlayer? attacker = owner is >= 0 and < 255 ? _getPlayer(owner) : null;

        if (entity is Projectile projectile && Wants<ProjectileDamageEvent>())
        {
            var evt = new ProjectileDamageEvent(projectile.whoAmI, projectile.type, projectile.owner, self.whoAmI, damage);
            if (!Passes(evt))
            {
                self.netUpdate = true;
                return 0;
            }

            damage = evt.Damage;
        }

        IGameplayRulesEngine? rules = _rules();
        if (rules is { HasCombatRules: true })
        {
            var context = new CombatDamageContext(attacker is null ? "npc" : "pve", damage, self.defense, crit, knockBack,
                attacker, null, self.whoAmI, self.type);
            rules.EvaluateCombat(context);
            if (context.IsCancelled)
            {
                self.netUpdate = true;
                return 0;
            }

            damage = context.ComputeEffectiveDamage();
            crit = context.IsCritical;
            knockBack = context.KnockBack;
        }

        if (Wants<NpcHurtEvent>())
        {
            var evt = new NpcHurtEvent(self.whoAmI, self.type, damage, knockBack, hitDirection, crit, attacker);
            if (!Passes(evt))
            {
                self.netUpdate = true;
                return 0;
            }

            (damage, knockBack, crit) = (evt.Damage, evt.KnockBack, evt.IsCritical);
        }

        int dealt = orig(self, damage, knockBack, hitDirection, crit, fromNet, owner, entity);
        if (damage != originalDamage)
        {
            self.netUpdate = true; // The attacking client predicted the original damage.
        }

        return dealt;
    }

    private void OnNpcHealEffect(On.Terraria.NPC.orig_HealEffect_int_bool orig, NPC self, int healAmount, bool broadcast)
    {
        _events.Publish(new NpcHealEvent(self.whoAmI, self.type, healAmount));
        orig(self, healAmount, broadcast);
    }

    private void OnNpcCheckActive(On.Terraria.NPC.orig_CheckActive orig, NPC self)
    {
        bool wasAlive = self.active && self.life > 0;
        int type = self.type;
        orig(self);
        // On a server CheckActive also zeroes life when it despawns, so only the earlier value is meaningful.
        if (wasAlive && !self.active)
        {
            _events.Publish(new NpcDespawnEvent(self.whoAmI, type, self.TypeName));
        }
    }

    private void OnDropLoot(object? sender, Hooks.NPC.DropLootEventArgs args)
    {
        if (args.Event != HookEvent.Before || args.Result == HookResult.Cancel || args.Npc is null)
        {
            return;
        }

        (bool keep, int type, int stack, int prefix) = EvaluateDrop(args.Npc, args.Source, args.X, args.Y, args.Width,
            args.Height, args.Type, args.Stack, args.Pfix, isBossBag: false);
        if (!keep)
        {
            args.Result = HookResult.Cancel;
            args.ItemIndex = NoWorldItem; // The default 0 would point callers at a real item slot.
            return;
        }

        (args.Type, args.Stack, args.Pfix) = (type, stack, prefix);
    }

    private void OnBossBag(object? sender, Hooks.NPC.BossBagEventArgs args)
    {
        if (args.Result == HookResult.Cancel || args.Npc is null)
        {
            return;
        }

        (bool keep, int type, int stack, int prefix) = EvaluateDrop(args.Npc, args.Source, args.X, args.Y, args.Width,
            args.Height, args.Type, args.Stack, args.Pfix, isBossBag: true);
        if (!keep)
        {
            args.Result = HookResult.Cancel;
            return;
        }

        (args.Type, args.Stack, args.Pfix) = (type, stack, prefix);
    }

    private (bool Keep, int Type, int Stack, int Prefix) EvaluateDrop(NPC npc, IEntitySource source, int x, int y,
        int width, int height, int type, int stack, int prefix, bool isBossBag)
    {
        IGameplayRulesEngine? rules = _rules();
        if (rules is { HasLootRules: true })
        {
            var context = new LootRuleContext(npc.whoAmI, npc.type, type, stack, prefix, x, y);
            rules.EvaluateLoot(context);
            foreach ((int bonusType, int bonusStack, int bonusPrefix) in context.BonusDrops)
            {
                Item.NewItem(source, new Vector2(x + width / 2, y + height / 2), bonusType, bonusStack, bonusPrefix);
            }

            if (context.IsCancelled)
            {
                return (false, type, stack, prefix);
            }

            (type, stack, prefix) = (context.ItemType, context.Stack, context.Prefix);
        }

        if (Wants<NpcLootEvent>())
        {
            var evt = new NpcLootEvent(npc.whoAmI, npc.type, type, stack, prefix, x, y);
            if (!Passes(evt))
            {
                return (false, type, stack, prefix);
            }

            (type, stack, prefix) = (evt.ItemType, evt.Stack, evt.Prefix);
        }

        if (Wants<NpcDropEvent>())
        {
            var evt = new NpcDropEvent(npc.whoAmI, npc.type, type, stack, isBossBag, x, y);
            if (!Passes(evt))
            {
                return (false, type, stack, prefix);
            }

            (type, stack) = (evt.ItemType, evt.Stack);
        }

        return (true, type, stack, prefix);
    }

    // ---- Projectiles and items ----

    private int OnNewProjectile(
        On.Terraria.Projectile.orig_NewProjectile_IEntitySource_float_float_float_float_int_int_float_int_float_float_float_NewProjectileModifier orig,
        IEntitySource source, float x, float y, float velocityX, float velocityY, int type, int damage, float knockBack,
        int owner, float ai0, float ai1, float ai2, NewProjectileModifier modifier)
    {
        var evt = new ProjectileSpawnEvent(-1, type, owner, x, y, velocityX, velocityY, damage, knockBack,
            owner is >= 0 and < 255 ? _getPlayer(owner) : null);
        return Passes(evt)
            ? orig(source, x, y, evt.VelocityX, evt.VelocityY, evt.ProjectileType, evt.Damage, evt.KnockBack, owner, ai0, ai1, ai2, modifier)
            : NoProjectile;
    }

    private void OnProjectileAi(On.Terraria.Projectile.orig_AI orig, Projectile self)
    {
        if (Wants<ProjectileUpdateEvent>() && !Passes(new ProjectileUpdateEvent(self.whoAmI, self.type, self.owner,
                self.position.X, self.position.Y, self.velocity.X, self.velocity.Y)))
        {
            return;
        }

        orig(self);
        TickBehaviors("projectile", self.whoAmI);
    }

    private void OnProjectileKill(On.Terraria.Projectile.orig_Kill orig, Projectile self)
    {
        if (self.active && !Passes(new ProjectileKillEvent(self.whoAmI, self.type, self.owner, self.position.X, self.position.Y)))
        {
            return;
        }

        orig(self);
    }

    private void OnProjectileMovement(On.Terraria.Projectile.orig_HandleMovement orig, Projectile self, Vector2 wetVelocity)
    {
        Vector2 before = self.velocity;
        bool collides = self.tileCollide;
        orig(self, wetVelocity);

        // A tile collision shows up as a changed velocity on a tile-colliding projectile.
        if (collides && self.velocity != before &&
            !Passes(new ProjectileCollisionEvent(self.whoAmI, self.type, self.position.X, self.position.Y, before.X, before.Y)))
        {
            self.velocity = before;
        }
    }

    private int OnNewItem(
        On.Terraria.Item.orig_NewItem_IEntitySource_Vector2_int_int_int_NewItemOwnership_Nullable1_NewItemModifier_bool orig,
        IEntitySource source, Vector2 center, int type, int stack, int prefix, NewItemOwnership ownership,
        Vector2? velocity, Item.NewItemModifier modifier, bool noBroadcast)
    {
        var evt = new ItemCreateEvent(type, stack, prefix, center.X, center.Y);
        return Passes(evt)
            ? orig(source, center, evt.ItemType, evt.Stack, evt.Prefix, ownership, velocity, modifier, noBroadcast)
            : NoWorldItem;
    }

    private void OnShimmered(On.Terraria.WorldItem.orig_GetShimmered orig, WorldItem self)
    {
        int previousType = self.type;
        int previousStack = self.stack;
        orig(self);
        if (self.type == previousType)
        {
            return;
        }

        var evt = new ItemTransformEvent(self.whoAmI, previousType, self.type, "shimmer");
        bool keep = Passes(evt);
        int wanted = keep ? evt.NewItemType : previousType;
        if (wanted != self.type)
        {
            self.inner.SetDefaults(wanted);
            if (!keep)
            {
                self.stack = previousStack;
            }

            NetMessage.SendData((int)PacketId.ItemDrop, -1, -1, null, self.whoAmI);
        }
    }

    // ---- World ----

    private void OnSaveWorld(On.Terraria.IO.WorldFile.orig_SaveWorld orig, bool resetTime, bool useTemps, bool canBeSkipped)
    {
        string name = Main.worldName ?? string.Empty;
        if (!Passes(new WorldSavingEvent(name, isCloudSave: false, resetTime)))
        {
            _logger.LogWarning("World save of '{World}' was cancelled by a plugin.", name);
            return;
        }

        long start = Stopwatch.GetTimestamp();
        orig(resetTime, useTemps, canBeSkipped);
        _events.Publish(new WorldSavedEvent(name, Stopwatch.GetElapsedTime(start).TotalMilliseconds));
    }

    private bool OnGenerateWorld(On.Terraria.WorldGen.orig_GenerateWorld orig,
        Terraria.WorldBuilding.GenerationProgress progress, Terraria.WorldBuilding.WorldGenerator.Controller controller)
    {
        _events.Publish(new WorldGenerationEvent(Main.worldName ?? string.Empty, Main.ActiveWorldFileData?.Seed ?? 0, Main.maxTilesX, Main.maxTilesY));
        return orig(progress, controller);
    }

    private void OnGenPassApply(On.Terraria.WorldBuilding.GenPass.orig_Apply orig, Terraria.WorldBuilding.GenPass self,
        Terraria.WorldBuilding.GenerationProgress progress, Terraria.IO.GameConfiguration configuration)
    {
        if (Passes(new WorldGenerationStepEvent(self.Name, self.Weight)))
        {
            orig(self, progress, configuration);
        }
    }

    private void OnStartInvasion(On.Terraria.Main.orig_StartInvasion orig, int type)
    {
        var evt = new WorldInvasionEvent(type, 0);
        if (!Passes(evt))
        {
            return;
        }

        orig(evt.InvasionType);
        if (evt.InvasionSize > 0 && Main.invasionType > 0)
        {
            Main.invasionSize = evt.InvasionSize;
            Main.invasionSizeStart = evt.InvasionSize;
        }
    }

    private void OnStartHardmode(On.Terraria.WorldGen.orig_StartHardmode orig, bool force)
    {
        IGameplayRulesEngine? rules = _rules();
        if (rules is { HasWorldInteractionRules: true })
        {
            var context = new WorldInteractionRuleContext("progression", null, isHardmode: Main.hardMode);
            rules.EvaluateWorldInteraction(context);
            if (context.IsDenied)
            {
                _logger.LogWarning("Hardmode start denied by a progression rule: {Reason}", context.DenyMessage ?? "(no reason)");
                return;
            }
        }

        if (!Wants<WorldEventStartEvent>() || Passes(new WorldEventStartEvent("hardmode")))
        {
            orig(force);
        }
    }

    private void OnUpdateTime(On.Terraria.Main.orig_UpdateTime orig)
    {
        bool wasDay = Main.dayTime;
        double before = Main.time;
        orig();
        if (Main.dayTime == wasDay)
        {
            return;
        }

        var evt = new WorldTimeUpdateEvent(Main.time, Main.dayTime, Main.dayRate);
        if (!Passes(evt))
        {
            Main.dayTime = wasDay;
            Main.time = before;
        }
        else
        {
            if (evt.Time == Main.time && evt.IsDayTime == Main.dayTime)
            {
                return;
            }

            Main.time = evt.Time;
            Main.dayTime = evt.IsDayTime;
        }

        NetMessage.SendData((int)PacketId.WorldInfo);
    }

    // ---- Connections ----

    private void OnConnectionAccepted(On.Terraria.Netplay.orig_OnConnectionAccepted orig, ISocket client)
    {
        string address = client.GetRemoteAddress()?.ToString() ?? "unknown";
        if (Wants<ConnectionAttemptEvent>() && !Passes(new ConnectionAttemptEvent(address)))
        {
            client.Close();
            return;
        }

        orig(client);

#if BOULDER_TERRARIA_1458
        for (int i = 0; i < Netplay.Clients.Length; i++)
        {
            if (ReferenceEquals(Netplay.Clients[i]?.Socket, client))
            {
                _events.Publish(new ConnectionEstablishedEvent(i, address));
                break;
            }
        }
#endif
    }

#if !BOULDER_TERRARIA_1458
    private void OnClientActivate(On.Terraria.RemoteClient.orig_Activate orig, RemoteClient self, ISocket socket)
    {
        orig(self, socket);
        _events.Publish(new ConnectionEstablishedEvent(self.Id, socket.GetRemoteAddress()?.ToString() ?? "unknown"));
    }
#endif

    // ---- Polled world state (called once per tick) ----

    private readonly record struct WorldFlags(bool BloodMoon, bool Eclipse, bool PumpkinMoon, bool FrostMoon, bool SlimeRain, bool Invasion, bool LanternNight);

    private static WorldFlags ReadFlags() => new(Main.bloodMoon, Main.eclipse, Main.pumpkinMoon, Main.snowMoon,
        Main.slimeRain, Main.invasionType > 0, LanternNight.LanternsUp);

    public void PollWorldState()
    {
        PollEvents();
        PollWeather();
    }

    private void PollEvents()
    {
        if (!Wants<WorldEventStartEvent>() && !Wants<WorldEventEndEvent>())
        {
            _lastFlags = null;
            return;
        }

        WorldFlags now = ReadFlags();
        if (_lastFlags is not { } last)
        {
            _lastFlags = now;
            return;
        }

        if (now == last)
        {
            return;
        }

        bool reverted = false;
        reverted |= Transition("bloodMoon", last.BloodMoon, now.BloodMoon, () => Main.bloodMoon = false);
        reverted |= Transition("eclipse", last.Eclipse, now.Eclipse, () => Main.eclipse = false);
        reverted |= Transition("pumpkinMoon", last.PumpkinMoon, now.PumpkinMoon, () => Main.pumpkinMoon = false);
        reverted |= Transition("frostMoon", last.FrostMoon, now.FrostMoon, () => Main.snowMoon = false);
        reverted |= Transition("slimeRain", last.SlimeRain, now.SlimeRain, () => Main.StopSlimeRain(false));
        reverted |= Transition("invasion", last.Invasion, now.Invasion, () => Main.invasionType = 0);
        reverted |= Transition("lanternNight", last.LanternNight, now.LanternNight, () => LanternNight.ToggleManualLanterns());

        _lastFlags = ReadFlags();
        if (reverted)
        {
            NetMessage.SendData((int)PacketId.WorldInfo);
        }
    }

    private bool Transition(string kind, bool was, bool isNow, Action revert)
    {
        if (was == isNow)
        {
            return false;
        }

        if (!isNow)
        {
            _events.Publish(new WorldEventEndEvent(kind));
            return false;
        }

        // Observed one tick after the engine set the flag; cancelling reverts it.
        if (Passes(new WorldEventStartEvent(kind)))
        {
            return false;
        }

        revert();
        return true;
    }

    private void PollWeather()
    {
        if (!Wants<WorldWeatherUpdateEvent>())
        {
            _lastWeather = null;
            return;
        }

        (bool Raining, float Wind) now = (Main.raining, Main.windSpeedTarget);
        if (_lastWeather is not { } last)
        {
            _lastWeather = now;
            return;
        }

        if (now.Raining == last.Raining && Math.Abs(now.Wind - last.Wind) < 0.001f)
        {
            return;
        }

        var evt = new WorldWeatherUpdateEvent(now.Raining, Main.rainTime, now.Wind);
        (bool Raining, float Wind) wanted = Passes(evt) ? (evt.IsRaining, evt.WindSpeedTarget) : last;
        _lastWeather = wanted;
        if (wanted != now)
        {
            Main.raining = wanted.Raining;
            Main.windSpeedTarget = Math.Clamp(wanted.Wind, -0.8f, 0.8f);
            NetMessage.SendData((int)PacketId.WorldInfo);
        }
    }
}
