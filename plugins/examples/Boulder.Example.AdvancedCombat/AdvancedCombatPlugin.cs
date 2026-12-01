using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Gameplay;

namespace Boulder.Example.AdvancedCombat;

public sealed class CombatConfig
{
    public double PveMultiplier { get; set; } = 1.25;
    public double CriticalMultiplier { get; set; } = 1.5;
    public double PvpMultiplier { get; set; } = 0.5;
    public int PvpDamageCap { get; set; } = 150;
}

/// <summary>
/// NPC damage and PvP damage are server-authoritative, so these formulas apply to them. Damage a vanilla
/// client takes from NPCs is decided by that client; the "player" kind only changes what others see.
/// </summary>
public sealed class AdvancedCombatPlugin : BoulderPluginBase, ICombatRuleProvider
{
    private CombatConfig _config = new();
    private long _evaluated;

    public override PluginMetadata Metadata { get; } =
        new("boulder.example.combat", "Example AdvancedCombat", new Version(1, 0, 0), "Boulder Team");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _config = context.LoadConfig<CombatConfig>();
        context.GameplayRules?.RegisterCombatRule(Metadata.Id, this);
        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    public void EvaluateDamage(CombatDamageContext context)
    {
        _evaluated++;
        switch (context.CombatKind)
        {
            case "pve":
                context.DamageMultiplier *= _config.PveMultiplier;
                if (context.IsCritical)
                {
                    context.DamageMultiplier *= _config.CriticalMultiplier;
                }

                break;
            case "pvp":
                context.FinalDamage = Math.Min(context.FinalDamage, _config.PvpDamageCap);
                context.DamageMultiplier *= _config.PvpMultiplier;
                break;
        }
    }

    [Command("combatstats", Description = "Shows how many hits the combat rule evaluated.", Usage = "/combatstats")]
    public void Stats(CommandContext ctx) => ctx.ReplyInfo($"Combat rule evaluated {_evaluated} hit(s).");
}
