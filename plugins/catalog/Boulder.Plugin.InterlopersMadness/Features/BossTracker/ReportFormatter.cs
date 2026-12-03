using System.Globalization;

namespace Boulder.Plugin.InterlopersMadness;

public static class ReportFormatter
{
    public static string FormatTime(double seconds)
    {
        int totalSeconds = (int)Math.Round(seconds);
        return $"{totalSeconds / 60}:{totalSeconds % 60:00}";
    }

    public static string Number(long n) =>
        n.ToString("N0", CultureInfo.InvariantCulture);

    public static string Fill(string template, params (string Key, string Value)[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            (string key, string value) = values[i];
            template = template.Replace("{" + key + "}", value);
        }

        return template;
    }

    private static string Percent(long part, long total) =>
        total > 0
            ? (part * 100.0 / total).ToString("0.#", CultureInfo.InvariantCulture)
            : "0";

    private static string Dps(double damage, double seconds) =>
        seconds <= 0.0 ? "0" : Number((long)Math.Round(damage / seconds));

    public static string Header(FightRecord fight, BossTrackerConfig config) =>
        Fill(
            config.HeaderMessage,
            ("boss", fight.BossNames),
            ("result", fight.Victory ? config.ResultVictory : config.ResultFailed),
            ("time", FormatTime(fight.Seconds)));

    public static IReadOnlyList<string> PlayerLines(FightRecord fight, BossTrackerConfig config)
    {
        long totalDamage = fight.TotalDamage;
        double seconds = Math.Max(1.0, fight.Seconds);
        List<string> lines = new();
        int rank = 0;

        IEnumerable<PlayerFightStats> topPlayers = fight.Players.Values
            .Where(p => p.Damage > 0)
            .OrderByDescending(p => p.Damage)
            .Take(config.TopPlayersInSummary);

        foreach (PlayerFightStats player in topPlayers)
        {
            rank++;
            lines.Add(Fill(
                config.PlayerLineMessage,
                ("rank", rank.ToString(CultureInfo.InvariantCulture)),
                ("player", player.Name),
                ("damage", Number(player.Damage)),
                ("percent", Percent(player.Damage, totalDamage)),
                ("dps", Dps(player.Damage, seconds)),
                ("hits", player.Hits.ToString(CultureInfo.InvariantCulture)),
                ("class", player.Class)));
        }

        return lines;
    }

    public static string Footer(FightRecord fight, BossTrackerConfig config)
    {
        PlayerFightStats? tank = fight.Players.Values
            .OrderByDescending(p => p.DamageTaken)
            .FirstOrDefault(p => p.DamageTaken > 0);
        int damageDealers = fight.Players.Values.Count(p => p.Damage > 0);
        int totalDeaths = fight.Players.Values.Sum(p => p.Deaths);

        return Fill(
            config.FooterMessage,
            ("total", Number(fight.TotalDamage)),
            ("count", damageDealers.ToString(CultureInfo.InvariantCulture)),
            ("tank", tank?.Name ?? "-"),
            ("tankDamage", Number(tank?.DamageTaken ?? 0)),
            ("deaths", totalDeaths.ToString(CultureInfo.InvariantCulture)));
    }

    public static IReadOnlyList<string> Detail(FightRecord fight, PlayerFightStats player, BossTrackerConfig config)
    {
        double seconds = Math.Max(1.0, fight.Seconds);
        long fightTicks = Math.Max(1L, fight.EndTick - fight.StartTick);
        string weapons = player.Weapons.Count == 0
            ? "-"
            : string.Join(
                ", ",
                player.Weapons
                    .OrderByDescending(w => w.Value.Damage)
                    .Take(3)
                    .Select(w => $"{w.Key} ({Number(w.Value.Damage)})"));

        (string Key, string Value)[] values =
        [
            ("boss", fight.BossNames),
            ("time", FormatTime(fight.Seconds)),
            ("player", player.Name),
            ("class", player.Class),
            ("damage", Number(player.Damage)),
            ("percent", Percent(player.Damage, fight.TotalDamage)),
            ("dps", Dps(player.Damage, seconds)),
            ("activeDps", Dps(player.Damage, player.ActiveSeconds)),
            ("hits", player.Hits.ToString(CultureInfo.InvariantCulture)),
            ("crits", player.Crits.ToString(CultureInfo.InvariantCulture)),
            ("critRate", Percent(player.Crits, player.Hits)),
            ("biggest", Number(player.Biggest)),
            ("average", player.Hits == 0 ? "0" : Number(player.Damage / player.Hits)),
            ("weapons", weapons),
            ("taken", Number(player.DamageTaken)),
            ("deaths", player.Deaths.ToString(CultureInfo.InvariantCulture)),
            ("alive", Percent(fightTicks - Math.Min(player.DeadTicks, fightTicks), fightTicks)),
            ("healed", Number(player.HealedOthers))
        ];

        return config.DetailLines.Select(line => Fill(line, values)).ToList();
    }
}
