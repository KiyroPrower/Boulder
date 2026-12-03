using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Plugin.Challenger;

public class CNPC
{
    public ChallengerRuntime Runtime { get; }
    public NPC Npc { get; }
    private readonly int _netId;
    private readonly int _index;

    public float[] Ai { get; }
    public int State { get; set; }
    public int LifeMax { get; }
    public HashSet<string> AccOfObsidian { get; } = new(StringComparer.Ordinal);
    private bool _isActive;

    public bool IsActive
    {
        get => Npc is not null && Npc.netID == _netId && Npc.whoAmI == _index && Npc.active && _isActive;
        set => _isActive = value;
    }

    public CNPC(ChallengerRuntime runtime, NPC? npc)
        : this(runtime, npc, new float[8], 0)
    {
    }

    public CNPC(ChallengerRuntime runtime, NPC? npc, float[] ai, int state)
    {
        Runtime = runtime;
        Ai = ai;
        if (npc is null)
        {
            Npc = null!;
            _netId = 0;
            _index = 0;
            State = 0;
            LifeMax = 0;
            _isActive = false;
        }
        else
        {
            Npc = npc;
            _netId = npc.netID;
            _index = npc.whoAmI;
            State = state;
            LifeMax = npc.life;
            _isActive = npc.active;
        }
    }

    public virtual void NpcAi()
    {
    }

    public virtual int SetState() => 0;

    public virtual void OnHurtPlayers(PlayerHurtContext context)
    {
    }

    public virtual void OnKilled()
    {
        if (AccOfObsidian.Count == 0 || Npc is null)
        {
            return;
        }

        if (Npc.boss || Npc.rarity > 1 || Npc.lifeMax > 7000)
        {
            return;
        }

        try
        {
            Player[] players = Runtime.Engine?.Players ?? Main.player;
            foreach (string playerName in AccOfObsidian)
            {
                DropExtraLootForPlayer(players, playerName);
            }
        }
        catch (Exception ex)
        {
            Runtime.Logger.LogDebug(ex, "[Challenger] Obsidian bonus drop skipped for NPC {NpcType}.", Npc.type);
        }
    }

    private void DropExtraLootForPlayer(Player[] players, string playerName)
    {
        int limit = Math.Min(players.Length, Main.maxPlayers);
        for (int i = 0; i < limit; i++)
        {
            Player? player = players[i];
            if (player is { active: true } && string.Equals(player.name, playerName, StringComparison.Ordinal))
            {
                Npc.NPCLoot_DropItems(player);
            }
        }
    }

    public virtual void WhenHurtByPlayer(NpcStrikeContext context)
    {
    }
}
