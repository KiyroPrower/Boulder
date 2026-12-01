using Boulder.Sdk;
using Boulder.Sdk.Gameplay;

namespace Boulder.Example.CustomNpcAi;

public sealed class BerserkConfig
{
    public int[] NpcTypes { get; set; } = { 3 }; // Zombie
    public float HealthThreshold { get; set; } = 0.5f;
    public float Speed { get; set; } = 3.5f;
}

public sealed class CustomNpcAiPlugin : BoulderPluginBase, INpcAiProvider
{
    private IPluginContext? _context;
    private BerserkConfig _config = new();

    public override PluginMetadata Metadata { get; } =
        new("boulder.example.npcai", "Example CustomNpcAi", new Version(1, 0, 0), "Boulder Team");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _config = context.LoadConfig<BerserkConfig>();
        context.GameplayRules?.RegisterNpcAiProvider(Metadata.Id, this);
        return ValueTask.CompletedTask;
    }

    public bool AppliesTo(int npcType, int aiStyle) => Array.IndexOf(_config.NpcTypes, npcType) >= 0;

    public void UpdateAi(NpcAiContext npc)
    {
        if (npc.Life >= npc.LifeMax * _config.HealthThreshold ||
            _context?.Server.GetPlayer(npc.TargetPlayerIndex) is not { IsDead: false } target)
        {
            return; // Healthy or no target: vanilla AI runs untouched.
        }

        npc.VelocityX = target.PositionX > npc.X ? _config.Speed : -_config.Speed;
        npc.ApplyMutations = true; // Vanilla AI still runs; these values are applied after it.
    }
}
