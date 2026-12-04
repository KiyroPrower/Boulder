namespace Boulder.Challenger.WerewolfDash;

/// <summary>
/// Runtime configuration for the Challenger Mode Werewolf Dash attack.
/// Stored at <c>plugins/data/boulder.challenger.werewolfdash/config.json</c>.
/// </summary>
public sealed class WerewolfDashConfig
{
    /// <summary>Master switch for the Werewolf dash behavior.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Terraria NPC IDs affected (default: 104 = Werewolf).</summary>
    public int[] TargetNpcTypes { get; set; } = { 104 };

    /// <summary>Minimum distance in pixels from target to start a dash (default: 96px = 6 tiles).</summary>
    public float MinTriggerDistancePx { get; set; } = 96f;

    /// <summary>Maximum distance in pixels from target to start a dash (default: 480px = 30 tiles).</summary>
    public float MaxTriggerDistancePx { get; set; } = 480f;

    /// <summary>Maximum vertical delta in pixels allowed to trigger a dash (default: 224px = 14 tiles).</summary>
    public float MaxVerticalDeltaPx { get; set; } = 224f;

    /// <summary>Telegraph windup duration in ticks before launching (default: 24 ticks = 0.40s).</summary>
    public int WindupTicks { get; set; } = 24;

    /// <summary>Windup duration during Full Moon, Blood Moon, or when Werewolf is below EnrageHealthRatio.</summary>
    public int FrenzyWindupTicks { get; set; } = 18;

    /// <summary>Active dash duration in ticks (default: 18 ticks = 0.30s).</summary>
    public int DashDurationTicks { get; set; } = 18;

    /// <summary>Post-dash skid/recovery brake duration in ticks (default: 12 ticks = 0.20s).</summary>
    public int RecoveryTicks { get; set; } = 12;

    /// <summary>Cooldown in ticks between dashes (default: 180 ticks = 3.0s).</summary>
    public int CooldownTicks { get; set; } = 180;

    /// <summary>Initial grace cooldown in ticks right after a Werewolf spawns.</summary>
    public int InitialSpawnCooldownTicks { get; set; } = 45;

    /// <summary>Base dash speed in pixels/tick (vanilla Werewolf walk speed is ~3.0–3.5).</summary>
    public float DashSpeed { get; set; } = 13.5f;

    /// <summary>Boosted dash speed during Lunar Frenzy (Full Moon / Blood Moon / Enraged).</summary>
    public float FrenzyDashSpeed { get; set; } = 15.5f;

    /// <summary>Upward pounce impulse applied on dash launch to clear small terrain steps.</summary>
    public float PounceLiftVelocity { get; set; } = 2.4f;

    /// <summary>Health ratio below which a Werewolf enters Frenzy even outside a Full Moon (default: 0.50).</summary>
    public float EnrageHealthRatio { get; set; } = 0.50f;

    /// <summary>Cooldown multiplier applied during Lunar Frenzy or Enrage (default: 0.70 = 30% faster).</summary>
    public float FrenzyCooldownMultiplier { get; set; } = 0.70f;

    /// <summary>Bonus damage multiplier when a player hits a Werewolf during its Windup telegraph (Counter-Hit).</summary>
    public double WindupCounterMultiplier { get; set; } = 1.25;

    /// <summary>Single-hit damage during Windup required to stagger and cancel the dash (0 disables stagger).</summary>
    public int StaggerDamageThreshold { get; set; } = 60;

    /// <summary>Damage multiplier taken by a Werewolf while mid-dash (poise, default: 0.85).</summary>
    public double MidDashDamageTakenMultiplier { get; set; } = 0.85;

    /// <summary>Duration in ticks of Bleeding (BuffID 30) applied when a dashing Werewolf hits a player.</summary>
    public int BleedingDurationTicks { get; set; } = 240;

    /// <summary>Duration in ticks of Feral Bite (BuffID 148) applied on dash impact during Lunar Frenzy.</summary>
    public int FeralBiteDurationTicks { get; set; } = 300;

    /// <summary>Show vanilla floating CombatText telegraph ("GRRR!" / "STAGGERED!") when engine access is active.</summary>
    public bool ShowCombatTextTelegraph { get; set; } = true;

    /// <summary>Emit shadow afterimage bursts, streak particles, and launch smoke while dashing.</summary>
    public bool EnableAfterimageTrail { get; set; } = true;

    /// <summary>Interval in ticks between dash afterimage trail emissions during Dashing (default: 2 ticks).</summary>
    public int AfterimageTrailIntervalTicks { get; set; } = 2;

    /// <summary>Spawn short-lived, zero-damage BlowupSmoke (ProjectileID 594) trail puffs alongside particles.</summary>
    public bool EnableAfterimageSmokeProjectiles { get; set; } = true;

    /// <summary>Require unobstructed tile line-of-sight before initiating a dash.</summary>
    public bool RequireLineOfSight { get; set; } = true;
}
