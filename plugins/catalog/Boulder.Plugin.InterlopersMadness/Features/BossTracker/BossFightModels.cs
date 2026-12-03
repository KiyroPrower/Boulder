using System.Globalization;

namespace Boulder.Plugin.InterlopersMadness;

public sealed class WeaponStats
{
    public int Hits { get; set; }
    public long Damage { get; set; }
}

public sealed class PlayerFightStats
{
    public const double TicksPerSecond = 60.0;

    public string Name { get; }
    public long Damage { get; private set; }
    public int Hits { get; private set; }
    public int Crits { get; private set; }
    public int Biggest { get; private set; }
    public long FirstHitTick { get; private set; } = -1L;
    public long LastHitTick { get; private set; } = -1L;
    public Dictionary<string, WeaponStats> Weapons { get; } = new();
    public Dictionary<string, long> DamageByClass { get; } = new();
    public long DamageTaken { get; set; }
    public int TimesHit { get; set; }
    public int Deaths { get; set; }
    public long DeadTicks { get; set; }
    public long HealedOthers { get; set; }

    public string Class
    {
        get
        {
            if (Damage <= 0 || DamageByClass.Count == 0)
            {
                return "None";
            }

            KeyValuePair<string, long> top = DamageByClass.OrderByDescending(kv => kv.Value).First();
            return top.Value * 100 < Damage * 60 ? "Mixed" : top.Key;
        }
    }

    public double ActiveSeconds =>
        Hits == 0 ? 0.0 : Math.Max(1.0, (LastHitTick - FirstHitTick) / TicksPerSecond);

    public PlayerFightStats(string name)
    {
        Name = name;
    }

    public void RecordHit(int damage, bool crit, string weapon, string weaponClass, long tick)
    {
        if (damage <= 0)
        {
            return;
        }

        Damage += damage;
        Hits++;
        if (crit)
        {
            Crits++;
        }

        if (damage > Biggest)
        {
            Biggest = damage;
        }

        if (FirstHitTick < 0)
        {
            FirstHitTick = tick;
        }

        LastHitTick = tick;
        if (!Weapons.TryGetValue(weapon, out WeaponStats? stats))
        {
            stats = new WeaponStats();
            Weapons[weapon] = stats;
        }

        stats.Hits++;
        stats.Damage += damage;
        DamageByClass[weaponClass] = DamageByClass.GetValueOrDefault(weaponClass) + damage;
    }
}

public sealed class FightRecord
{
    public List<string> Bosses { get; } = new();
    public long StartTick { get; set; }
    public long EndTick { get; set; }
    public bool Victory { get; set; }
    public DateTime StartedUtc { get; set; }
    public Dictionary<string, PlayerFightStats> Players { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string BossNames => Bosses.Count == 0 ? "?" : string.Join(" + ", Bosses);

    public double Seconds => Math.Max(0L, EndTick - StartTick) / PlayerFightStats.TicksPerSecond;

    public long TotalDamage => Players.Values.Sum(p => p.Damage);

    public PlayerFightStats Player(string name)
    {
        if (!Players.TryGetValue(name, out PlayerFightStats? stats))
        {
            stats = new PlayerFightStats(name);
            Players[name] = stats;
        }

        return stats;
    }

    public Dictionary<string, object> Export() =>
        new()
        {
            ["bosses"] = Bosses,
            ["victory"] = Victory,
            ["startedUtc"] = StartedUtc.ToString("o", CultureInfo.InvariantCulture),
            ["seconds"] = Math.Round(Seconds, 1),
            ["totalDamage"] = TotalDamage,
            ["players"] = Players.Values
                .OrderByDescending(p => p.Damage)
                .Select(p => ExportPlayer(p, Seconds))
                .ToList()
        };

    private static Dictionary<string, object> ExportPlayer(PlayerFightStats p, double fightSeconds) =>
        new()
        {
            ["name"] = p.Name,
            ["class"] = p.Class,
            ["damage"] = p.Damage,
            ["hits"] = p.Hits,
            ["crits"] = p.Crits,
            ["biggestHit"] = p.Biggest,
            ["dps"] = Math.Round(p.Damage / Math.Max(1.0, fightSeconds), 1),
            ["activeDps"] = Math.Round(p.ActiveSeconds > 0.0 ? p.Damage / p.ActiveSeconds : 0.0, 1),
            ["damageByClass"] = p.DamageByClass,
            ["weapons"] = p.Weapons
                .OrderByDescending(w => w.Value.Damage)
                .Select(w => new Dictionary<string, object>
                {
                    ["name"] = w.Key,
                    ["hits"] = w.Value.Hits,
                    ["damage"] = w.Value.Damage
                })
                .ToList(),
            ["damageTaken"] = p.DamageTaken,
            ["timesHit"] = p.TimesHit,
            ["deaths"] = p.Deaths,
            ["secondsDead"] = Math.Round(p.DeadTicks / PlayerFightStats.TicksPerSecond, 1),
            ["healedOthers"] = p.HealedOthers
        };
}
