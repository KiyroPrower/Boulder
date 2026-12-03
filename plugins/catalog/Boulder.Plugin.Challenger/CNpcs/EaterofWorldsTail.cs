using Terraria;

namespace Boulder.Plugin.Challenger.CNpcs;

public sealed class EaterofWorldsTail : CNPC
{
    public EaterofWorldsTail(ChallengerRuntime runtime, NPC npc)
        : base(runtime, npc)
    {
    }

    public override void OnKilled()
    {
        EaterofWorldsBody.SpawnDeathBurst(Runtime, Npc);
    }
}
