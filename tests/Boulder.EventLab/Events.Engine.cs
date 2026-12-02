using Boulder.Sdk.Events;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.EventLab;

/// <summary>Events sourced in engine methods (NPC, projectile, item), plus lifecycle and suite order.</summary>
public sealed partial class LabPlugin
{
    private const string PotsPass = "Pots";

    /// <summary>Generation runs after plugins load, so its handlers must be armed at enable time.</summary>
    private void ArrangeWorldGeneration() =>
        When<WorldGenerationStepEvent>(e => { if (e.StepName == PotsPass) e.Cancel("lab"); });

    private async Task RunEventSuiteAsync()
    {
        WriteContractInventory();
        await RunLifecycleCases();
        await RunConnectionCases();
        if (_a is null || _b is null || _a.Slot < 0 || _b.Slot < 0)
        {
            return;
        }

        await Section("network", RunNetworkCases);
        await Section("player", RunPlayerCases);
        await Section("tiles", RunTileCases);
        await Section("packet-api", RunPacketApiCases);
        await Section("npc", RunNpcCases);
        await Section("projectile", RunProjectileCases);
        await Section("item", RunItemCases);
        await Section("remaining-mutations", RunRemainingMutationCases);
        await Section("world-state", RunWorldStateCases);
        await Section("flood", RunFloodCases);
        await Section("disconnect", RunDisconnectCases);
    }

    private async Task Section(string name, Func<Task> run)
    {
        try
        {
            await run();
        }
        catch (Exception ex)
        {
            Record("lab", $"section {name} aborted", false, ex.ToString());
        }

        Flush();
    }

    private async Task RunLifecycleCases()
    {
        void seen<T>(int minimum = 1) where T : BoulderEvent =>
            Record(typeof(T).Name, "observe", Count<T>() >= minimum, $"fired {Count<T>()} time(s)");

        seen<ServerInitializingEvent>();
        seen<ServerInitializedEvent>();
        seen<ServerStartingEvent>();
        seen<ServerStartedEvent>();
        seen<ServerTickEvent>(10);
        seen<WorldLoadingEvent>();
        seen<WorldLoadedEvent>();
        if (Count<WorldGenerationEvent>() > 0)
        {
            seen<WorldGenerationEvent>();
            seen<WorldGenerationStepEvent>(20);
            await Case(nameof(WorldGenerationStepEvent), "cancel", async () =>
            {
                int pots = await Game(() =>
                {
                    int count = 0;
                    for (int x = 0; x < Main.maxTilesX; x++)
                    {
                        for (int y = 0; y < Main.maxTilesY; y++)
                        {
                            if (Main.tile[x, y].active() && Main.tile[x, y].type == TileID.Pots)
                            {
                                count++;
                            }
                        }
                    }

                    return count;
                });
                bool sawPass = All<WorldGenerationStepEvent>().Any(e => e.StepName == PotsPass);
                return Verdict(sawPass && pots < 400, $"passSeen={sawPass} potTiles={pots} (a normal small world has thousands)");
            });
        }

        await Case(nameof(ServerErrorEvent), "observe", async () =>
        {
            ServerErrorEvent? error = await Fire<ServerErrorEvent>(() =>
            {
                _context.Server.RunOnMainThread(() => throw new InvalidOperationException("lab-error"));
                return Task.CompletedTask;
            }, e => e.Message.Contains("lab-error", StringComparison.Ordinal));
            return Verdict(error is not null);
        });
    }

    private async Task RunDisconnectCases()
    {
        await RejoinIfDropped();
        _botsExpected = false;
        Clear<PlayerDisconnectingEvent>();
        Clear<PlayerDisconnectedEvent>();
        Clear<PlayerLeftEvent>();
        Clear<ConnectionClosedEvent>();
        _b.Dispose();
        await LabBot.WaitAsync(() => Count<PlayerDisconnectedEvent>() > 0, 15000);
        await Settle(20);
        Record(nameof(PlayerDisconnectingEvent), "observe", Count<PlayerDisconnectingEvent>() > 0);
        Record(nameof(PlayerDisconnectedEvent), "observe", Count<PlayerDisconnectedEvent>() > 0);
        Record(nameof(PlayerLeftEvent), "observe", Count<PlayerLeftEvent>() > 0);
        Record(nameof(ConnectionClosedEvent), "observe", Count<ConnectionClosedEvent>() > 0);
        _a.Dispose();
        await Settle(30);
    }

    // ---- NPC ----

    private Vector2 SkyPoint => new((_ox + 25) * 16, (_oy + 6) * 16);

    private Task<int> NewNpc(int type, Vector2? at = null) => Game(() =>
    {
        Vector2 p = at ?? SkyPoint;
        return NPC.NewNPC(new EntitySource_WorldEvent(), (int)p.X, (int)p.Y, type);
    });

    private Task ClearHostiles() => Game(() =>
    {
        for (int i = 0; i < Main.maxNPCs; i++)
        {
            if (Main.npc[i].active && !Main.npc[i].townNPC)
            {
                Main.npc[i].active = false;
            }
        }
    });

    private Task ClearWorldItems() => Game(() =>
    {
        for (int i = 0; i < Main.maxItems; i++)
        {
            Main.item[i].TurnToAir();
        }
    });

    private static bool WorldHasItem(int type) =>
        Enumerable.Range(0, Main.maxItems).Any(i => Main.item[i] is { IsAir: false } item && item.type == type);

    /// <summary>Case whose trigger and verification run synchronously on the game thread.</summary>
    private Task EngineCase<T>(string name, string check, Action<T>? act, Func<(bool Ok, string Note)> run) where T : BoulderEvent =>
        Case(name, check, async () =>
        {
            if (act is not null)
            {
                When(act);
            }

            Clear<T>();
            (bool ok, string note) = await Game(run);
            int fired = Count<T>();
            return Verdict(fired > 0 && ok, $"fired={fired} {note}");
        });

    private async Task RunNpcCases()
    {
        await ClearHostiles();
        int zombies() => NPC.CountNPCS(NPCID.Zombie);
        int spawn(int type) => NPC.NewNPC(new EntitySource_WorldEvent(), (int)SkyPoint.X, (int)SkyPoint.Y, type);

        await EngineCase<NpcSpawnAttemptEvent>(nameof(NpcSpawnAttemptEvent), "observe", null,
            () => { int i = spawn(NPCID.Zombie); return (Main.npc[i].active, $"index={i}"); });
        await EngineCase<NpcSpawnAttemptEvent>(nameof(NpcSpawnAttemptEvent), "cancel", e => e.Cancel("lab"),
            () => { int before = zombies(); int i = spawn(NPCID.Zombie); return (zombies() == before && i == Main.maxNPCs, $"returned={i}"); });
        await EngineCase<NpcSpawnAttemptEvent>(nameof(NpcSpawnAttemptEvent), "mutate:NpcType", e => e.NpcType = NPCID.Skeleton,
            () => { int i = spawn(NPCID.Zombie); return (Main.npc[i].type == NPCID.Skeleton, $"type={Main.npc[i].type}"); });

        await ClearHostiles();
        await EngineCase<NpcSpawnEvent>(nameof(NpcSpawnEvent), "observe", null,
            () => { int before = zombies(); spawn(NPCID.Zombie); return (zombies() == before + 1, ""); });
        await EngineCase<NpcSpawnEvent>(nameof(NpcSpawnEvent), "cancel", e => e.Cancel("lab"),
            () => { int before = zombies(); int i = spawn(NPCID.Zombie); return (zombies() == before, $"zombies {before}->{zombies()} index={i}"); });

        await ClearHostiles();
        int zombie = await NewNpc(NPCID.Zombie);
        NPC npc() => Main.npc[zombie];
        void prime()
        {
            npc().active = true;
            npc().life = npc().lifeMax = 100000;
            npc().defense = 0;
            npc().velocity = Vector2.Zero;
            npc().immune[255] = 0;
            Array.Clear(npc().ai);
        }

        (Vector2, float, float, float, float) state() => (npc().velocity, npc().ai[0], npc().ai[1], npc().ai[2], npc().ai[3]);
        await EngineCase<NpcAiUpdateEvent>(nameof(NpcAiUpdateEvent), "observe", null, () =>
        {
            prime();
            var before = state();
            npc().AI();
            return (!before.Equals(state()), "vanilla AI changed the NPC");
        });
        await EngineCase<NpcAiUpdateEvent>(nameof(NpcAiUpdateEvent), "cancel", e => { if (e.NpcIndex == zombie) e.Cancel("lab"); }, () =>
        {
            prime();
            var before = state();
            npc().AI();
            return (before.Equals(state()), "AI state unchanged");
        });

        void retarget()
        {
            prime();
            npc().position = PlayerA.position + new Vector2(48, 0);
            npc().target = 255;
            npc().TargetClosest(false);
        }

        await EngineCase<NpcTargetChangeEvent>(nameof(NpcTargetChangeEvent), "observe", null,
            () => { retarget(); return (npc().target != 255, $"target={npc().target}"); });
        await EngineCase<NpcTargetChangeEvent>(nameof(NpcTargetChangeEvent), "cancel", e => e.Cancel("lab"),
            () => { retarget(); return (npc().target == 255, $"target={npc().target}"); });
        await EngineCase<NpcTargetChangeEvent>(nameof(NpcTargetChangeEvent), "mutate:NewTargetIndex", e => e.NewTargetIndex = _b.Slot,
            () => { retarget(); return (npc().target == _b.Slot, $"target={npc().target} wanted={_b.Slot}"); });

        int strike(int damage)
        {
            npc().StrikeNPC(damage, 5f, 1);
            return 100000 - npc().life;
        }

        await EngineCase<NpcHurtEvent>(nameof(NpcHurtEvent), "observe", null, () => { prime(); int d = strike(100); return (d > 0, $"dealt={d}"); });
        await EngineCase<NpcHurtEvent>(nameof(NpcHurtEvent), "cancel", e => e.Cancel("lab"), () => { prime(); int d = strike(100); return (d == 0, $"dealt={d}"); });
        await EngineCase<NpcHurtEvent>(nameof(NpcHurtEvent), "mutate:Damage", e => e.Damage = 7, () => { prime(); int d = strike(100); return (d == 7, $"dealt={d}"); });
        await EngineCase<NpcHurtEvent>(nameof(NpcHurtEvent), "mutate:IsCritical", e => e.IsCritical = true, () => { prime(); int d = strike(100); return (d == 200, $"dealt={d}"); });
        await EngineCase<NpcHurtEvent>(nameof(NpcHurtEvent), "mutate:KnockBack", e => e.KnockBack = 0f, () => { prime(); strike(100); return (npc().velocity.X == 0f, $"vx={npc().velocity.X}"); });

        await EngineCase<NpcHealEvent>(nameof(NpcHealEvent), "observe", null, () => { prime(); npc().HealEffect(50); return (true, "notification of HealEffect"); });

        await Case(nameof(NpcDespawnEvent), "observe", async () =>
        {
            Clear<NpcDespawnEvent>();
            bool gone = await Game(() =>
            {
                int far = NPC.NewNPC(new EntitySource_WorldEvent(), 200 * 16, 100 * 16, NPCID.Zombie);
                Main.npc[far].timeLeft = 1;
                for (int i = 0; i < 5 && Main.npc[far].active; i++)
                {
                    Main.npc[far].CheckActive();
                }

                return !Main.npc[far].active;
            });
            return Verdict(gone && Count<NpcDespawnEvent>() > 0, $"despawned={gone}");
        });

        await ClearHostiles();
        (bool, string) killSlime(Func<bool> verify, string note)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int slime = spawn(NPCID.BlueSlime);
                Main.npc[slime].StrikeNPC(100000, 0f, 0);
            }

            return (verify(), note);
        }

        async Task freshLoot()
        {
            await ClearHostiles();
            await ClearWorldItems();
        }

        await freshLoot();
        await EngineCase<NpcDeathEvent>(nameof(NpcDeathEvent), "observe", null, () => killSlime(() => true, ""));
        await EngineCase<NpcKilledEvent>(nameof(NpcKilledEvent), "observe", null, () => killSlime(() => true, ""));
        await freshLoot();
        await EngineCase<NpcLootEvent>(nameof(NpcLootEvent), "observe", null, () => killSlime(() => WorldHasItem(ItemID.Gel), "gel dropped"));
        await freshLoot();
        await EngineCase<NpcLootEvent>(nameof(NpcLootEvent), "cancel", e => { if (e.ItemType == ItemID.Gel) e.Cancel("lab"); },
            () => killSlime(() => !WorldHasItem(ItemID.Gel), "no gel in the world"));
        await freshLoot();
        await EngineCase<NpcLootEvent>(nameof(NpcLootEvent), "mutate:ItemType", e => { if (e.ItemType == ItemID.Gel) e.ItemType = ItemID.IronBar; },
            () => killSlime(() => WorldHasItem(ItemID.IronBar) && !WorldHasItem(ItemID.Gel), "gel replaced by iron bar"));
        await freshLoot();
        await EngineCase<NpcDropEvent>(nameof(NpcDropEvent), "observe", null, () => killSlime(() => WorldHasItem(ItemID.Gel), "gel dropped"));
        await freshLoot();
        await EngineCase<NpcDropEvent>(nameof(NpcDropEvent), "cancel", e => { if (e.ItemType == ItemID.Gel) e.Cancel("lab"); },
            () => killSlime(() => !WorldHasItem(ItemID.Gel), "no gel in the world"));
        await freshLoot();
        await EngineCase<NpcDropEvent>(nameof(NpcDropEvent), "mutate:ItemType", e => { if (e.ItemType == ItemID.Gel) e.ItemType = ItemID.IronBar; },
            () => killSlime(() => WorldHasItem(ItemID.IronBar), "iron bar in the world"));
        await freshLoot();
    }

    // ---- projectiles ----

    private async Task RunProjectileCases()
    {
        await ClearHostiles();
        Task clear() => Game(() =>
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Main.projectile[i].active = false;
            }
        });
        int fire(int damage = 10, float vx = 1f, float vy = 0f, Vector2? at = null)
        {
            Vector2 p = at ?? SkyPoint + new Vector2(0, -120);
            return Projectile.NewProjectile(new EntitySource_WorldEvent(), p.X, p.Y, vx, vy, ProjectileID.WoodenArrowFriendly, damage, 2f, Main.myPlayer);
        }

        const string spawnName = nameof(ProjectileSpawnEvent);
        await clear();
        await EngineCase<ProjectileSpawnEvent>(spawnName, "observe", null, () => { int i = fire(); return (i < Main.maxProjectiles && Main.projectile[i].active, ""); });
        await EngineCase<ProjectileSpawnEvent>(spawnName, "cancel", e => e.Cancel("lab"), () => { int i = fire(); return (i == Main.maxProjectiles, $"returned={i}"); });
        await EngineCase<ProjectileSpawnEvent>(spawnName, "mutate:Damage", e => e.Damage = 77, () => { int i = fire(); return (Main.projectile[i].damage == 77, $"damage={Main.projectile[i].damage}"); });
        await EngineCase<ProjectileSpawnEvent>(spawnName, "mutate:VelocityX", e => e.VelocityX = 6f, () => { int i = fire(); return (Main.projectile[i].velocity.X == 6f, $"vx={Main.projectile[i].velocity.X}"); });
        await EngineCase<ProjectileSpawnEvent>(spawnName, "mutate:VelocityY", e => e.VelocityY = -3f, () => { int i = fire(); return (Main.projectile[i].velocity.Y == -3f, $"vy={Main.projectile[i].velocity.Y}"); });
        await EngineCase<ProjectileSpawnEvent>(spawnName, "mutate:KnockBack", e => e.KnockBack = 9f, () => { int i = fire(); return (Main.projectile[i].knockBack == 9f, $"kb={Main.projectile[i].knockBack}"); });
        await EngineCase<ProjectileSpawnEvent>(spawnName, "mutate:ProjectileType", e => e.ProjectileType = ProjectileID.FireArrow, () => { int i = fire(); return (Main.projectile[i].type == ProjectileID.FireArrow, $"type={Main.projectile[i].type}"); });

        // Client-originated spawn (packet 27).
        int generation = 1;
        int key = 0;
        void clientArrow() => _a.Send(27, w =>
        {
            Vector2 p = SkyPoint + new Vector2(0, -160);
            w.Write(key);
            w.Write(p.X);
            w.Write(p.Y);
            w.Write(1f);
            w.Write(0f);
            w.Write((short)ProjectileID.WoodenArrowFriendly);
            w.Write((byte)(0x10 | 0x20));
            w.Write((short)10);
            w.Write(2f);
        });
        async Task freshKey()
        {
            await clear();
            _a.Forget();
            key = (int)ProjectileKey.Pack(_a.Slot, 600, generation++);
        }

        bool exists() => ((ProjectileKey)key).TryGet(out Projectile p) && p.active;
        await ObserveAndCancel<ProjectileSpawnEvent>(spawnName + " (packet 27)", freshKey, clientArrow, exists);
        await Mutate<ProjectileSpawnEvent>(spawnName + " (packet 27)", "Damage", freshKey, e => e.Damage = 3, clientArrow,
            () => (((ProjectileKey)key).TryGet(out Projectile p) && p.damage == 3, "server projectile damage 3"));

        int arrow = 0;
        await clear();
        await EngineCase<ProjectileUpdateEvent>(nameof(ProjectileUpdateEvent), "observe", null, () =>
        {
            arrow = fire();
            float before = Main.projectile[arrow].ai[0];
            Main.projectile[arrow].AI();
            return (Main.projectile[arrow].ai[0] != before, "arrow AI advanced its counter");
        });
        await EngineCase<ProjectileUpdateEvent>(nameof(ProjectileUpdateEvent), "cancel", e => e.Cancel("lab"), () =>
        {
            float before = Main.projectile[arrow].ai[0];
            Main.projectile[arrow].AI();
            return (Main.projectile[arrow].ai[0] == before, "counter unchanged");
        });

        await clear();
        await EngineCase<ProjectileKillEvent>(nameof(ProjectileKillEvent), "observe", null, () => { int i = fire(); Main.projectile[i].Kill(); return (!Main.projectile[i].active, ""); });
        await EngineCase<ProjectileKillEvent>(nameof(ProjectileKillEvent), "cancel", e => e.Cancel("lab"), () => { int i = fire(); Main.projectile[i].Kill(); return (Main.projectile[i].active, "still active"); });

        await ResetArea();
        (bool, string) slam(bool expectRestored)
        {
            int i = fire(vx: 0f, vy: 10f, at: new Vector2((_ox + 30) * 16, (_oy + 10) * 16 - 14));
            Projectile p = Main.projectile[i];
            Vector2 before = p.velocity;
            p.HandleMovement(p.velocity);
            return (!expectRestored || p.velocity == before, $"velocity {before} -> {p.velocity}");
        }

        await clear();
        await EngineCase<ProjectileCollisionEvent>(nameof(ProjectileCollisionEvent), "observe", null, () => slam(false));
        await clear();
        await EngineCase<ProjectileCollisionEvent>(nameof(ProjectileCollisionEvent), "cancel", e => e.Cancel("lab"), () => slam(true));

        int target = await NewNpc(NPCID.Zombie);
        int hit()
        {
            NPC npc = Main.npc[target];
            npc.active = true;
            npc.life = npc.lifeMax = 100000;
            npc.defense = 0;
            Array.Clear(npc.immune);
            int i = fire(damage: 100, at: npc.Center);
            Projectile p = Main.projectile[i];
            p.Center = npc.Center;
            p.Damage();
            return 100000 - npc.life;
        }

        await clear();
        await EngineCase<ProjectileDamageEvent>(nameof(ProjectileDamageEvent), "observe", null, () => { int d = hit(); return (d > 0, $"dealt={d}"); });
        await EngineCase<ProjectileDamageEvent>(nameof(ProjectileDamageEvent), "cancel", e => e.Cancel("lab"), () => { int d = hit(); return (d == 0, $"dealt={d}"); });
        await EngineCase<ProjectileDamageEvent>(nameof(ProjectileDamageEvent), "mutate:Damage", e => e.Damage = 1, () => { int d = hit(); return (d is > 0 and <= 2, $"dealt={d}"); });
        await clear();
        await ClearHostiles();
    }

    // ---- items ----

    private async Task RunItemCases()
    {
        await ClearWorldItems();
        int create(int type, int stack = 1, int prefix = 0) =>
            Item.NewItem(new EntitySource_WorldEvent(), SkyPoint, type, stack, prefix);

        const string created = nameof(ItemCreateEvent);
        await EngineCase<ItemCreateEvent>(created, "observe", null, () => { int i = create(ItemID.Wood, 3); return (Main.item[i].type == ItemID.Wood, ""); });
        await EngineCase<ItemCreateEvent>(created, "cancel", e => e.Cancel("lab"), () => { int i = create(ItemID.Wood); return (i == Main.maxItems, $"returned={i}"); });
        await EngineCase<ItemCreateEvent>(created, "mutate:ItemType", e => e.ItemType = ItemID.IronBar, () => { int i = create(ItemID.Wood); return (Main.item[i].type == ItemID.IronBar, ""); });
        await EngineCase<ItemCreateEvent>(created, "mutate:Stack", e => e.Stack = 9, () => { int i = create(ItemID.Wood); return (Main.item[i].stack == 9, $"stack={Main.item[i].stack}"); });
        await EngineCase<ItemCreateEvent>(created, "mutate:Prefix", e => e.Prefix = PrefixID.Large, () => { int i = create(ItemID.CopperBroadsword); return (Main.item[i].prefix == PrefixID.Large, $"prefix={Main.item[i].prefix}"); });

        int source = await Game(() => Array.FindIndex(ItemID.Sets.ShimmerTransformToItem, 1, t => t > 0));
        (bool, string) shimmer(Func<int, bool> verify)
        {
            int i = create(source);
            Main.item[i].GetShimmered();
            return (verify(Main.item[i].type), $"{source} -> {Main.item[i].type}");
        }

        await ClearWorldItems();
        await EngineCase<ItemTransformEvent>(nameof(ItemTransformEvent), "observe", null, () => shimmer(t => t != source));
        await ClearWorldItems();
        await EngineCase<ItemTransformEvent>(nameof(ItemTransformEvent), "cancel", e => e.Cancel("lab"), () => shimmer(t => t == source));
        await ClearWorldItems();
        await EngineCase<ItemTransformEvent>(nameof(ItemTransformEvent), "mutate:NewItemType", e => e.NewItemType = ItemID.IronBar, () => shimmer(t => t == ItemID.IronBar));
        await ClearWorldItems();
    }

    private void TapEverything()
    {
        // Connection and network
        Listen<ConnectionAttemptEvent>(); Listen<ConnectionEstablishedEvent>(); Listen<ConnectionClosedEvent>();
        Listen<ProtocolValidationEvent>(); Listen<PacketReceivedEvent>(); Listen<PacketSendingEvent>();
        Listen<PacketSentEvent>(); Listen<PacketRejectedEvent>(); Listen<PacketRateLimitedEvent>();

        // Players
        Listen<PlayerConnectingEvent>(); Listen<PlayerJoiningEvent>(); Listen<PlayerJoinedEvent>();
        Listen<PlayerConnectedEvent>(); Listen<PlayerInitializedEvent>(); Listen<PlayerSpawnEvent>();
        Listen<PlayerRespawnEvent>(); Listen<PlayerDisconnectingEvent>(); Listen<PlayerDisconnectedEvent>();
        Listen<PlayerLeftEvent>(); Listen<PlayerDeathEvent>(); Listen<PlayerHurtEvent>(); Listen<PlayerHealEvent>();
        Listen<PlayerMoveEvent>(); Listen<PlayerTeleportEvent>(); Listen<PlayerCommandEvent>(); Listen<PlayerChatEvent>();
        Listen<PlayerInventoryUpdateEvent>(); Listen<PlayerInventoryChangeEvent>(); Listen<PlayerItemUseEvent>();
        Listen<PlayerItemDropEvent>(); Listen<PlayerItemPickupEvent>(); Listen<PlayerEquipmentChangeEvent>();
        Listen<PlayerBuffApplyEvent>(); Listen<PlayerBuffRemoveEvent>(); Listen<PlayerPvpToggleEvent>();
        Listen<PlayerTeamChangeEvent>(); Listen<PlayerInteractionEvent>();

        // World
        Listen<WorldLoadingEvent>(); Listen<WorldLoadedEvent>(); Listen<WorldSavingEvent>(); Listen<WorldSavedEvent>();
        Listen<WorldGenerationEvent>(); Listen<WorldGenerationStepEvent>(); Listen<WorldTileUpdateEvent>();
        Listen<WorldTilePlaceEvent>(); Listen<WorldTileBreakEvent>(); Listen<WorldWallUpdateEvent>();
        Listen<WorldLiquidUpdateEvent>(); Listen<TileEditEvent>(); Listen<WorldChestOpenEvent>();
        Listen<WorldChestCloseEvent>(); Listen<WorldTimeUpdateEvent>(); Listen<WorldWeatherUpdateEvent>();
        Listen<WorldInvasionEvent>(); Listen<WorldEventStartEvent>(); Listen<WorldEventEndEvent>();

        // NPC, projectile, item
        Listen<NpcSpawnAttemptEvent>(); Listen<NpcSpawnEvent>(); Listen<NpcDespawnEvent>(); Listen<NpcDeathEvent>();
        Listen<NpcKilledEvent>(); Listen<NpcHurtEvent>(); Listen<NpcHealEvent>(); Listen<NpcAiUpdateEvent>();
        Listen<NpcTargetChangeEvent>(); Listen<NpcLootEvent>(); Listen<NpcDropEvent>(); Listen<NpcInteractionEvent>();
        Listen<ProjectileSpawnEvent>(); Listen<ProjectileUpdateEvent>(); Listen<ProjectileCollisionEvent>();
        Listen<ProjectileDamageEvent>(); Listen<ProjectileKillEvent>();
        Listen<ItemCreateEvent>(); Listen<ItemUseEvent>(); Listen<ItemConsumeEvent>(); Listen<ItemDropEvent>();
        Listen<ItemPickupEvent>(); Listen<ItemTransformEvent>(); Listen<ItemPrefixChangeEvent>();

        // Server lifecycle
        Listen<ServerInitializingEvent>(); Listen<ServerInitializedEvent>(); Listen<ServerStartingEvent>();
        Listen<ServerStartedEvent>(); Listen<ServerTickEvent>(); Listen<ServerStoppingEvent>();
        Listen<ServerStoppedEvent>(); Listen<ServerErrorEvent>();
    }
}
