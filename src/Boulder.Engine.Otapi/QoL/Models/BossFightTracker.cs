namespace Boulder.Engine.Otapi.QoL.Models;

public sealed class BossFightTracker
{
    public int NpcType { get; }
    public string BossName { get; }
    public DateTime StartedAtUtc { get; }
    public Dictionary<string, long> DamageByPlayer { get; } = new(StringComparer.OrdinalIgnoreCase);

    public BossFightTracker(int npcType, string bossName)
    {
        NpcType = npcType;
        BossName = bossName;
        StartedAtUtc = DateTime.UtcNow;
    }

    public void RecordDamage(string playerName, int damage)
    {
        if (damage <= 0 || string.IsNullOrWhiteSpace(playerName))
        {
            return;
        }

        DamageByPlayer.TryGetValue(playerName, out long existing);
        DamageByPlayer[playerName] = existing + damage;
    }
}
