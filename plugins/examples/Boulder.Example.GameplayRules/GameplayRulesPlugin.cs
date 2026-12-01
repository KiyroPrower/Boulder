using Boulder.Sdk;
using Boulder.Sdk.Gameplay;

namespace Boulder.Example.GameplayRules;

public sealed class RulesConfig
{
    public int SpawnProtectionRadius { get; set; } = 30;
    public bool PvpOnlyInHardmode { get; set; } = true;
    public bool BossSummonsOnlyInHardmode { get; set; } = false;
    public int BonusDropItemId { get; set; } = 71; // Copper Coin
    public int BonusDropStack { get; set; } = 5;
}

public sealed class GameplayRulesPlugin : BoulderPluginBase, IWorldInteractionRuleProvider, ILootRuleProvider
{
    private IPluginContext? _context;
    private RulesConfig _config = new();

    public override PluginMetadata Metadata { get; } =
        new("boulder.example.rules", "Example GameplayRules", new Version(1, 0, 0), "Boulder Team");

    int IWorldInteractionRuleProvider.Priority => 0;
    int ILootRuleProvider.Priority => 0;

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _config = context.LoadConfig<RulesConfig>();
        context.GameplayRules?.RegisterWorldInteractionRule(Metadata.Id, this);
        context.GameplayRules?.RegisterLootRule(Metadata.Id, this);
        return ValueTask.CompletedTask;
    }

    public void EvaluateInteraction(WorldInteractionRuleContext context)
    {
        switch (context.RuleKind)
        {
            case "mine" or "build" when context.Player is { } player &&
                    !player.HasPermission("boulder.example.rules.bypass") && NearSpawn(context.TileX, context.TileY):
                Deny(context, "The spawn area is protected.");
                break;
            case "pvp" when _config.PvpOnlyInHardmode && !context.IsHardmode:
                Deny(context, "PvP unlocks in hardmode.");
                break;
            case "progression" when _config.BossSummonsOnlyInHardmode && !context.IsHardmode:
                Deny(context, "Boss summons unlock in hardmode.");
                break;
        }
    }

    public void EvaluateLoot(LootRuleContext context)
    {
        // Loot rules run once per dropped stack, so the bonus is tied to one common drop (coins excluded).
        if (_config.BonusDropItemId > 0 && context.ItemType is < 71 or > 74)
        {
            context.BonusDrops.Add((_config.BonusDropItemId, _config.BonusDropStack, 0));
        }
    }

    private bool NearSpawn(int x, int y)
    {
        if (_context?.Server.GetWorldSummary() is not { } world)
        {
            return false;
        }

        return Math.Abs(x - world.SpawnX) <= _config.SpawnProtectionRadius &&
               Math.Abs(y - world.SpawnY) <= _config.SpawnProtectionRadius;
    }

    private static void Deny(WorldInteractionRuleContext context, string message)
    {
        context.IsDenied = true;
        context.DenyMessage = message;
    }
}
