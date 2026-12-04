using System.Collections.Concurrent;
using Boulder.Engine.Api;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Gameplay;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Localization;

namespace Boulder.Challenger.WerewolfDash;

/// <summary>
/// Boulder API 2.0 Challenger Mode extension that gives Werewolves (<c>NPCID.Werewolf = 104</c>)
/// a telegraphed dash/lunge attack with counter-stagger windows, mid-dash poise, lunar frenzy scaling,
/// and Bleeding / Feral Bite debuffs on dash contact.
/// </summary>
public sealed class WerewolfDashPlugin : BoulderPluginBase, INpcAiProvider, ICombatRuleProvider, IWerewolfDashService
{
    private readonly ConcurrentDictionary<int, WerewolfNpcState> _states = new();
    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private WerewolfDashConfig _config = new();
    private long _totalDashesStarted;
    private long _totalCounterStaggers;
    private long _totalDashDebuffsApplied;
    private long _totalAfterimageTrailsEmitted;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.challenger.werewolfdash",
        "Challenger Mode: Werewolf Dash",
        new Version(1, 0, 0),
        "Boulder Team",
        "Adds a telegraphed dash attack, counter-stagger window, and lunar frenzy to Werewolves using Boulder API 2.0.");

    public bool IsEnabled
    {
        get => _config.Enabled;
        set => _config.Enabled = value;
    }

    int INpcAiProvider.Priority => 10;
    int ICombatRuleProvider.Priority => 10;

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();
        _config = context.LoadConfig<WerewolfDashConfig>();

        context.GameplayRules?.RegisterNpcAiProvider(Metadata.Id, this);
        context.GameplayRules?.RegisterCombatRule(Metadata.Id, this);
        context.Subscribe<NpcSpawnEvent>(OnNpcSpawned, EventPriority.Monitor);
        context.Subscribe<NpcDeathEvent>(OnNpcRemoved, EventPriority.Monitor);
        context.Subscribe<NpcDespawnEvent>(OnNpcDespawned, EventPriority.Monitor);
        context.Subscribe<PlayerHurtEvent>(OnPlayerHurt, EventPriority.Normal);
        context.ExposeService<IWerewolfDashService>(this);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "Challenger WerewolfDash enabled (enabled={Enabled}, speed={Speed}/{FrenzySpeed}, windup={Windup}t, engineAccess={HasEngine}).",
            _config.Enabled, _config.DashSpeed, _config.FrenzyDashSpeed, _config.WindupTicks, _engine is not null);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _states.Clear();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    public bool AppliesTo(int npcType, int aiStyle) =>
        _config.Enabled && Array.IndexOf(_config.TargetNpcTypes, npcType) >= 0;

    public void UpdateAi(NpcAiContext npc)
    {
        NPC? nativeNpc = TryGetNativeNpc(npc.NpcIndex);
        int generation = nativeNpc?.generation ?? 0;

        WerewolfNpcState state = _states.GetOrAdd(npc.NpcIndex, _ => new WerewolfNpcState
        {
            NpcType = npc.NpcType,
            Generation = generation,
            Phase = WerewolfDashPhase.Cooldown,
            PhaseTicksRemaining = Math.Max(0, _config.InitialSpawnCooldownTicks)
        });

        // Slot reused by another NPC or a freshly spawned Werewolf -> reset state cleanly
        if (state.NpcType != npc.NpcType || state.Generation != generation)
        {
            state = new WerewolfNpcState
            {
                NpcType = npc.NpcType,
                Generation = generation,
                Phase = WerewolfDashPhase.Cooldown,
                PhaseTicksRemaining = Math.Max(0, _config.InitialSpawnCooldownTicks)
            };
            _states[npc.NpcIndex] = state;
        }

        // Resolve target player (prefer engine target, fall back to nearest online living player)
        bool hasTarget = TryResolveTarget(npc, out int targetIndex, out float targetX, out float targetY);
        bool collidedX = false;
        bool lunarActive = false;
        bool hasLos = true;

        if (nativeNpc is not null)
        {
            collidedX = nativeNpc.collideX;
            lunarActive = IsLunarFrenzyActive();

            if (hasTarget && _config.RequireLineOfSight &&
                targetIndex is >= 0 and < 255 &&
                _engine!.Players[targetIndex] is { active: true, dead: false } nativePlayer)
            {
                hasLos = Collision.CanHitLine(
                    nativeNpc.position, nativeNpc.width, nativeNpc.height,
                    nativePlayer.position, nativePlayer.width, nativePlayer.height);
            }
        }

        float vx = npc.VelocityX;
        float vy = npc.VelocityY;

        WerewolfStepTransition transition = WerewolfDashStateMachine.Step(
            state,
            _config,
            npc.X,
            npc.Y,
            npc.Life,
            npc.LifeMax,
            collidedX,
            lunarActive,
            hasTarget,
            targetIndex,
            targetX,
            targetY,
            hasLos,
            ref vx,
            ref vy,
            out bool skipVanilla,
            out bool applyMutations);

        npc.VelocityX = vx;
        npc.VelocityY = vy;
        npc.SkipVanillaAi = skipVanilla;
        npc.ApplyMutations = applyMutations;
        if (hasTarget && state.Phase != WerewolfDashPhase.Cooldown)
        {
            npc.TargetPlayerIndex = targetIndex;
        }

        if (nativeNpc is not null)
        {
            if (state.Phase != WerewolfDashPhase.Cooldown)
            {
                nativeNpc.direction = transition.Facing;
                nativeNpc.spriteDirection = transition.Facing;
            }

            if (transition.StartedWindup)
            {
                BroadcastCombatText(
                    transition.IsFrenzy ? "*LUNAR LUNGE!*" : "*GRRR!*",
                    transition.IsFrenzy ? new Color(255, 60, 80) : new Color(255, 165, 65),
                    nativeNpc.Top.X,
                    nativeNpc.Top.Y - 12f);
                SyncNpcImmediate(npc.NpcIndex);
            }
            else if (transition.LaunchedDash)
            {
                Interlocked.Increment(ref _totalDashesStarted);
                nativeNpc.velocity = new Vector2(vx, vy);
                SyncNpcImmediate(npc.NpcIndex);
            }
            else if (transition.EndedDash)
            {
                SyncNpcImmediate(npc.NpcIndex);
            }

            if (state.Phase == WerewolfDashPhase.Dashing)
            {
                CheckDashContactDebuffs(nativeNpc, state);
            }
        }
        else if (transition.LaunchedDash)
        {
            Interlocked.Increment(ref _totalDashesStarted);
        }

        if (transition.EmitAfterimage)
        {
            float trailCenterX = nativeNpc is not null ? nativeNpc.Center.X : npc.X + 9f;
            float trailCenterY = nativeNpc is not null ? nativeNpc.Center.Y : npc.Y + 20f;
            if (WerewolfDashTrailEffects.EmitDashTrail(
                    _context,
                    _engine,
                    _config,
                    state,
                    in transition,
                    trailCenterX,
                    trailCenterY,
                    vx,
                    vy))
            {
                Interlocked.Increment(ref _totalAfterimageTrailsEmitted);
            }
        }
    }

    public void EvaluateDamage(CombatDamageContext context)
    {
        if (!_config.Enabled || context.NpcIndex < 0 || Array.IndexOf(_config.TargetNpcTypes, context.NpcType) < 0)
        {
            return;
        }

        if (!_states.TryGetValue(context.NpcIndex, out WerewolfNpcState? state))
        {
            return;
        }

        if (state.Phase == WerewolfDashPhase.Windup)
        {
            // Counter-hit bonus reward for striking during the windup telegraph!
            context.DamageMultiplier *= _config.WindupCounterMultiplier;
            int effective = context.ComputeEffectiveDamage();
            if (_config.StaggerDamageThreshold > 0 && effective >= _config.StaggerDamageThreshold &&
                WerewolfDashStateMachine.TryStaggerWindup(state, _config))
            {
                Interlocked.Increment(ref _totalCounterStaggers);
                if (TryGetNativeNpc(context.NpcIndex) is { } nativeNpc)
                {
                    BroadcastCombatText("COUNTER STAGGER!", new Color(255, 225, 80), nativeNpc.Top.X, nativeNpc.Top.Y - 18f);
                    SyncNpcImmediate(context.NpcIndex);
                }
            }
        }
        else if (state.Phase == WerewolfDashPhase.Dashing)
        {
            // Slight poise reduction while mid-lunge
            context.DamageMultiplier *= _config.MidDashDamageTakenMultiplier;
        }
    }

    public WerewolfDashPhase GetNpcPhase(int npcIndex) =>
        _states.TryGetValue(npcIndex, out WerewolfNpcState? s) ? s.Phase : WerewolfDashPhase.Cooldown;

    public WerewolfDashStats GetStats()
    {
        int total = 0, winding = 0, dashing = 0;
        foreach (WerewolfNpcState s in _states.Values)
        {
            total++;
            if (s.Phase == WerewolfDashPhase.Windup) winding++;
            else if (s.Phase == WerewolfDashPhase.Dashing) dashing++;
        }

        return new WerewolfDashStats(
            _config.Enabled,
            total,
            winding,
            dashing,
            Volatile.Read(ref _totalDashesStarted),
            Volatile.Read(ref _totalCounterStaggers),
            Volatile.Read(ref _totalDashDebuffsApplied),
            Volatile.Read(ref _totalAfterimageTrailsEmitted));
    }

    // ---- Commands ----

    [Command("wdash", Aliases = new[] { "werewolfdash" }, Description = "Inspect or control Challenger Werewolf Dash.", Usage = "/wdash <status|toggle|reload|spawn>")]
    public void WerewolfDashCommand(CommandContext ctx)
    {
        string sub = ctx.Args.Count > 0 ? ctx.Args[0].ToLowerInvariant() : "status";
        switch (sub)
        {
            case "status":
            {
                WerewolfDashStats s = GetStats();
                bool lunar = IsLunarFrenzyActive();
                ctx.ReplyInfo(
                    $"[Challenger WerewolfDash] Enabled={s.Enabled} | Tracked={s.ActiveTrackedWerewolves} " +
                    $"(Windup={s.CurrentlyWindingUp}, Dashing={s.CurrentlyDashing}) | " +
                    $"Dashes={s.TotalDashesStarted} | Staggers={s.TotalCounterStaggers} | Debuffs={s.TotalDashDebuffsApplied} | Trails={s.TotalAfterimageTrailsEmitted} | " +
                    $"LunarFrenzy={lunar} | Speed={_config.DashSpeed:0.0}/{_config.FrenzyDashSpeed:0.0}");
                return;
            }
            case "toggle":
            {
                if (!ctx.Sender.HasPermission("boulder.challenger.admin"))
                {
                    ctx.ReplyError("Permission 'boulder.challenger.admin' required.");
                    return;
                }

                _config.Enabled = !_config.Enabled;
                _context?.SaveConfig(_config);
                ctx.ReplySuccess($"[Challenger WerewolfDash] {(_config.Enabled ? "ENABLED" : "DISABLED")}.");
                return;
            }
            case "reload":
            {
                if (!ctx.Sender.HasPermission("boulder.challenger.admin"))
                {
                    ctx.ReplyError("Permission 'boulder.challenger.admin' required.");
                    return;
                }

                if (_context is not null)
                {
                    _config = _context.LoadConfig<WerewolfDashConfig>();
                }

                ctx.ReplySuccess("[Challenger WerewolfDash] Configuration reloaded.");
                return;
            }
            case "spawn":
            {
                if (!ctx.Sender.HasPermission("boulder.challenger.admin"))
                {
                    ctx.ReplyError("Permission 'boulder.challenger.admin' required.");
                    return;
                }

                if (ctx.Player is null || _context?.Server.World is null)
                {
                    ctx.ReplyError("Run '/wdash spawn' as an in-game player while a world is active.");
                    return;
                }

                int spawnTileX = ctx.Player.TileX + 12;
                int spawnTileY = ctx.Player.TileY - 1;
                _context.Server.RunOnMainThread(() =>
                {
                    int idx = _context.Server.World.SpawnNpc(NPCID.Werewolf, spawnTileX, spawnTileY);
                    ctx.ReplySuccess($"[Challenger WerewolfDash] Spawned Werewolf (slot #{idx}) at ({spawnTileX}, {spawnTileY}).");
                });
                return;
            }
            default:
                ctx.ReplyWarning("Usage: /wdash <status|toggle|reload|spawn>");
                return;
        }
    }

    // ---- Events & Helpers ----

    private void OnNpcSpawned(NpcSpawnEvent evt) => _states.TryRemove(evt.NpcIndex, out _);
    private void OnNpcRemoved(NpcDeathEvent evt) => _states.TryRemove(evt.NpcIndex, out _);
    private void OnNpcDespawned(NpcDespawnEvent evt) => _states.TryRemove(evt.NpcIndex, out _);

    private void OnPlayerHurt(PlayerHurtEvent evt)
    {
        if (!_config.Enabled || evt.SourceNpcIndex < 0)
        {
            return;
        }

        if (_states.TryGetValue(evt.SourceNpcIndex, out WerewolfNpcState? state) &&
            state.Phase == WerewolfDashPhase.Dashing)
        {
            ApplyDashDebuffsToPlayer(evt.Player, state);
        }
    }

    private void CheckDashContactDebuffs(NPC nativeNpc, WerewolfNpcState state)
    {
        if (_context is null || _engine is null)
        {
            return;
        }

        Rectangle npcBox = nativeNpc.Hitbox;
        foreach (IBoulderPlayer player in _context.Server.OnlinePlayers)
        {
            if (player.IsDead || player.Index is < 0 or >= 255)
            {
                continue;
            }

            Player nativePlayer = _engine.Players[player.Index];
            if (nativePlayer is { active: true, dead: false } && npcBox.Intersects(nativePlayer.Hitbox))
            {
                ApplyDashDebuffsToPlayer(player, state);
            }
        }
    }

    private void ApplyDashDebuffsToPlayer(IBoulderPlayer player, WerewolfNpcState state)
    {
        state.DebuffedPlayersThisDash ??= new HashSet<int>();
        if (!state.DebuffedPlayersThisDash.Add(player.Index))
        {
            return; // Already applied during this dash
        }

        if (_config.BleedingDurationTicks > 0)
        {
            player.AddBuff(BuffID.Bleeding, _config.BleedingDurationTicks);
            Interlocked.Increment(ref _totalDashDebuffsApplied);
        }

        if (state.IsFrenzyDash && _config.FeralBiteDurationTicks > 0)
        {
            player.AddBuff(BuffID.Rabies, _config.FeralBiteDurationTicks);
            Interlocked.Increment(ref _totalDashDebuffsApplied);
        }
    }

    private bool TryResolveTarget(NpcAiContext npc, out int targetIndex, out float targetX, out float targetY)
    {
        targetIndex = -1;
        targetX = 0f;
        targetY = 0f;

        if (_context is null)
        {
            return false;
        }

        // 1. Prefer engine's assigned target if valid and alive
        if (npc.TargetPlayerIndex is >= 0 and < 255 &&
            _context.Server.GetPlayer(npc.TargetPlayerIndex) is { IsConnected: true, IsDead: false } current)
        {
            targetIndex = current.Index;
            targetX = current.PositionX;
            targetY = current.PositionY;
            return true;
        }

        // 2. Fallback: find closest living online player
        float bestDistSq = float.MaxValue;
        foreach (IBoulderPlayer player in _context.Server.OnlinePlayers)
        {
            if (!player.IsConnected || player.IsDead)
            {
                continue;
            }

            float dx = player.PositionX - npc.X;
            float dy = player.PositionY - npc.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestDistSq)
            {
                bestDistSq = d2;
                targetIndex = player.Index;
                targetX = player.PositionX;
                targetY = player.PositionY;
            }
        }

        return targetIndex >= 0;
    }

    private bool IsLunarFrenzyActive()
    {
        if (_engine is null)
        {
            return false;
        }

        try
        {
            return (!Main.dayTime && Main.moonPhase == 0) || Main.bloodMoon;
        }
        catch (TypeInitializationException)
        {
            return false;
        }
    }

    private NPC? TryGetNativeNpc(int npcIndex)
    {
        if (_engine is null || npcIndex < 0)
        {
            return null;
        }

        NPC[] npcs = _engine.Npcs;
        return npcIndex < npcs.Length && npcs[npcIndex] is { active: true } n ? n : null;
    }

    private void SyncNpcImmediate(int npcIndex)
    {
        if (_engine is null)
        {
            return;
        }

        NPC? n = TryGetNativeNpc(npcIndex);
        if (n is not null)
        {
            n.netUpdate = true;
            _engine.SendNetMessage(MessageID.SyncNPC, number: npcIndex);
        }
    }

    private void BroadcastCombatText(string text, Color color, float x, float y)
    {
        if (_engine is null || !_config.ShowCombatTextTelegraph)
        {
            return;
        }

        _engine.SendNetMessage(
            MessageID.CombatTextString,
            text: NetworkText.FromLiteral(text),
            number: (int)color.PackedValue,
            number2: x,
            number3: y);
    }
}
