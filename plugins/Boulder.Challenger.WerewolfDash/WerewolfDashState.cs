namespace Boulder.Challenger.WerewolfDash;

/// <summary>Phases of a Werewolf's Challenger Mode dash cycle.</summary>
public enum WerewolfDashPhase
{
    Cooldown = 0,
    Windup = 1,
    Dashing = 2,
    Recovery = 3
}

/// <summary>Telemetry snapshot exposed via <see cref="IWerewolfDashService"/> and <c>/wdash status</c>.</summary>
public sealed record WerewolfDashStats(
    bool Enabled,
    int ActiveTrackedWerewolves,
    int CurrentlyWindingUp,
    int CurrentlyDashing,
    long TotalDashesStarted,
    long TotalCounterStaggers,
    long TotalDashDebuffsApplied,
    long TotalAfterimageTrailsEmitted = 0);

/// <summary>Cross-plugin service contract exposed in Boulder's <c>IServiceRegistry</c>.</summary>
public interface IWerewolfDashService
{
    bool IsEnabled { get; set; }
    WerewolfDashPhase GetNpcPhase(int npcIndex);
    WerewolfDashStats GetStats();
}

/// <summary>Per-NPC mutable state tracked in the Werewolf dash state machine.</summary>
public sealed class WerewolfNpcState
{
    public int NpcType { get; init; }
    public int Generation { get; init; }
    public WerewolfDashPhase Phase { get; set; } = WerewolfDashPhase.Cooldown;
    public int PhaseTicksRemaining { get; set; }
    public int DashElapsedTicks { get; set; }
    public bool HasPreviousTrailPosition { get; set; }
    public float LastTrailX { get; set; }
    public float LastTrailY { get; set; }
    public int TargetPlayerIndex { get; set; } = -1;
    public int Facing { get; set; } = 1;
    public float LockedDashVx { get; set; }
    public float LockedDashVy { get; set; }
    public bool IsFrenzyDash { get; set; }
    public HashSet<int>? DebuffedPlayersThisDash { get; set; }
}

/// <summary>Transition feedback returned by <see cref="WerewolfDashStateMachine.Step"/> for engine/network side effects.</summary>
public readonly record struct WerewolfStepTransition(
    WerewolfDashPhase PreviousPhase,
    WerewolfDashPhase NewPhase,
    bool StartedWindup,
    bool LaunchedDash,
    bool EndedDash,
    bool IsFrenzy,
    int Facing,
    bool EmitAfterimage = false);

/// <summary>
/// Pure, deterministic state machine for the Werewolf Dash attack.
/// Separated from Terraria static globals so both real-engine AI ticks and unit tests exercise the exact same logic.
/// </summary>
public static class WerewolfDashStateMachine
{
    /// <summary>
    /// Advances a Werewolf's dash state by one server tick and mutates <paramref name="velocityX"/> / <paramref name="velocityY"/>
    /// when overriding vanilla AI.
    /// </summary>
    public static WerewolfStepTransition Step(
        WerewolfNpcState state,
        WerewolfDashConfig config,
        float npcX,
        float npcY,
        int npcLife,
        int npcLifeMax,
        bool collidedHorizontally,
        bool lunarEventActive,
        bool hasTarget,
        int targetPlayerIndex,
        float targetX,
        float targetY,
        bool hasLineOfSight,
        ref float velocityX,
        ref float velocityY,
        out bool skipVanillaAi,
        out bool applyMutations)
    {
        WerewolfDashPhase prev = state.Phase;
        skipVanillaAi = false;
        applyMutations = false;

        if (!config.Enabled)
        {
            if (state.Phase != WerewolfDashPhase.Cooldown)
            {
                state.Phase = WerewolfDashPhase.Cooldown;
                state.PhaseTicksRemaining = Math.Max(15, config.InitialSpawnCooldownTicks);
                state.DashElapsedTicks = 0;
                state.HasPreviousTrailPosition = false;
            }

            return new WerewolfStepTransition(prev, state.Phase, false, false, false, false, state.Facing);
        }

        bool isEnraged = npcLifeMax > 0 && npcLife < npcLifeMax * config.EnrageHealthRatio;
        bool isFrenzy = lunarEventActive || isEnraged;

        switch (state.Phase)
        {
            case WerewolfDashPhase.Cooldown:
                state.DashElapsedTicks = 0;
                state.HasPreviousTrailPosition = false;
                if (state.PhaseTicksRemaining > 0)
                {
                    state.PhaseTicksRemaining--;
                    return new WerewolfStepTransition(prev, state.Phase, false, false, false, isFrenzy, state.Facing);
                }

                if (!hasTarget || (config.RequireLineOfSight && !hasLineOfSight))
                {
                    return new WerewolfStepTransition(prev, state.Phase, false, false, false, isFrenzy, state.Facing);
                }

                float dx = targetX - npcX;
                float dy = targetY - npcY;
                float distSq = dx * dx + dy * dy;
                float minSq = config.MinTriggerDistancePx * config.MinTriggerDistancePx;
                float maxSq = config.MaxTriggerDistancePx * config.MaxTriggerDistancePx;

                if (distSq < minSq || distSq > maxSq || MathF.Abs(dy) > config.MaxVerticalDeltaPx)
                {
                    return new WerewolfStepTransition(prev, state.Phase, false, false, false, isFrenzy, state.Facing);
                }

                // Enter Windup telegraph
                state.Phase = WerewolfDashPhase.Windup;
                state.PhaseTicksRemaining = Math.Max(6, isFrenzy ? config.FrenzyWindupTicks : config.WindupTicks);
                state.DashElapsedTicks = 0;
                state.HasPreviousTrailPosition = false;
                state.TargetPlayerIndex = targetPlayerIndex;
                state.Facing = dx >= 0f ? 1 : -1;
                state.IsFrenzyDash = isFrenzy;
                ComputeDashVector(dx, dy, isFrenzy ? config.FrenzyDashSpeed : config.DashSpeed, config.PounceLiftVelocity,
                    out float initVx, out float initVy);
                state.LockedDashVx = initVx;
                state.LockedDashVy = initVy;

                velocityX *= 0.25f;
                skipVanillaAi = true;
                applyMutations = true;
                return new WerewolfStepTransition(prev, state.Phase, StartedWindup: true, LaunchedDash: false, EndedDash: false, isFrenzy, state.Facing);

            case WerewolfDashPhase.Windup:
                skipVanillaAi = true;
                applyMutations = true;

                // Track target during the early part of windup; lock aim in the final 10 ticks so players can dodge!
                if (hasTarget && state.PhaseTicksRemaining > 10)
                {
                    float adx = targetX - npcX;
                    float ady = targetY - npcY;
                    state.Facing = adx >= 0f ? 1 : -1;
                    float speed = state.IsFrenzyDash ? config.FrenzyDashSpeed : config.DashSpeed;
                    ComputeDashVector(adx, ady, speed, config.PounceLiftVelocity, out float vx, out float vy);
                    state.LockedDashVx = vx;
                    state.LockedDashVy = vy;
                }

                // Crouch/halt horizontally while keeping natural gravity
                velocityX *= 0.78f;
                velocityY = MathF.Min(velocityY + 0.30f, 10f);

                state.PhaseTicksRemaining--;
                if (state.PhaseTicksRemaining <= 0)
                {
                    state.Phase = WerewolfDashPhase.Dashing;
                    state.PhaseTicksRemaining = Math.Max(4, config.DashDurationTicks);
                    state.DashElapsedTicks = 0;
                    state.HasPreviousTrailPosition = false;
                    state.DebuffedPlayersThisDash?.Clear();
                    velocityX = state.LockedDashVx;
                    velocityY = state.LockedDashVy;
                    return new WerewolfStepTransition(
                        prev, state.Phase, false, true, false, state.IsFrenzyDash, state.Facing, config.EnableAfterimageTrail);
                }

                return new WerewolfStepTransition(prev, state.Phase, false, false, false, state.IsFrenzyDash, state.Facing);

            case WerewolfDashPhase.Dashing:
                skipVanillaAi = true;
                applyMutations = true;
                return StepDashing(state, config, collidedHorizontally, ref velocityX, ref velocityY);

            case WerewolfDashPhase.Recovery:
                state.DashElapsedTicks = 0;
                state.HasPreviousTrailPosition = false;
                skipVanillaAi = true;
                applyMutations = true;
                velocityX *= 0.80f;
                velocityY = MathF.Min(velocityY + 0.30f, 10f);

                state.PhaseTicksRemaining--;
                if (state.PhaseTicksRemaining <= 0)
                {
                    state.Phase = WerewolfDashPhase.Cooldown;
                    float cooldownMult = isFrenzy ? Math.Clamp(config.FrenzyCooldownMultiplier, 0.25f, 1f) : 1f;
                    state.PhaseTicksRemaining = Math.Max(30, (int)MathF.Round(config.CooldownTicks * cooldownMult));
                }

                return new WerewolfStepTransition(prev, state.Phase, false, false, false, isFrenzy, state.Facing);

            default:
                state.Phase = WerewolfDashPhase.Cooldown;
                return new WerewolfStepTransition(prev, state.Phase, false, false, false, isFrenzy, state.Facing);
        }
    }

    /// <summary>Staggers a Werewolf out of its Windup telegraph into Cooldown.</summary>
    public static bool TryStaggerWindup(WerewolfNpcState state, WerewolfDashConfig config)
    {
        if (state.Phase != WerewolfDashPhase.Windup)
        {
            return false;
        }

        state.Phase = WerewolfDashPhase.Cooldown;
        state.PhaseTicksRemaining = Math.Max(45, config.CooldownTicks);
        return true;
    }

    private static WerewolfStepTransition StepDashing(
        WerewolfNpcState state,
        WerewolfDashConfig config,
        bool collidedHorizontally,
        ref float velocityX,
        ref float velocityY)
    {
        state.PhaseTicksRemaining--;
        if (collidedHorizontally || state.PhaseTicksRemaining <= 0)
        {
            state.Phase = WerewolfDashPhase.Recovery;
            state.PhaseTicksRemaining = Math.Max(4, config.RecoveryTicks);
            state.DashElapsedTicks = 0;
            velocityX *= 0.45f;
            return new WerewolfStepTransition(
                WerewolfDashPhase.Dashing, state.Phase, false, false, true, state.IsFrenzyDash, state.Facing, config.EnableAfterimageTrail);
        }

        // Sustain lunge horizontal speed with light gravity arc
        state.DashElapsedTicks++;
        int interval = Math.Max(1, config.AfterimageTrailIntervalTicks);
        bool emitAfterimage = config.EnableAfterimageTrail && state.DashElapsedTicks % interval == 0;
        velocityX = state.LockedDashVx;
        velocityY = MathF.Min(velocityY + 0.25f, 10f);
        return new WerewolfStepTransition(
            WerewolfDashPhase.Dashing, state.Phase, false, false, false, state.IsFrenzyDash, state.Facing, emitAfterimage);
    }

    private static void ComputeDashVector(float dx, float dy, float speed, float lift, out float vx, out float vy)
    {
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 1f)
        {
            vx = speed;
            vy = -lift;
            return;
        }

        float nx = dx / dist;
        float ny = dy / dist;

        // Bias strongly toward horizontal lunge so the Werewolf pounces cleanly across terrain
        float rawVx = nx * speed;
        float minHorizontal = speed * 0.72f;
        if (MathF.Abs(rawVx) < minHorizontal)
        {
            rawVx = (dx >= 0f ? 1f : -1f) * minHorizontal;
        }

        vx = rawVx;
        vy = Math.Clamp(ny * speed * 0.55f - lift, -6.5f, 4.0f);
    }
}
