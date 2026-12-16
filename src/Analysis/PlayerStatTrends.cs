namespace League_Data_Recorder;

internal sealed record StatTrendMetric(string Key, string Label, Func<AnalysisPlayerGame, double?> Read, bool Percent = false);
internal sealed record StatTrendPoint(AnalysisPlayerGame Player, double? Value, double? Average, int Samples);

internal static class PlayerStatTrends
{
    internal static readonly StatTrendMetric[] Metrics =
    [
        new("cs", "CS/min", p => Rate(p.Cs, p.Game.Minutes)),
        new("damage", "Damage/min", p => Rate(p.Damage, p.Game.Minutes)),
        new("kp", "Kill participation", p => p.KillParticipation, true),
        new("kda", "KDA", p => GameAnalysis.PerDeath(p.Kills + p.Assists, p.Deaths)),
        new("kills", "Kills", p => p.Kills),
        new("deaths", "Deaths", p => p.Deaths),
        new("assists", "Assists", p => p.Assists),
        new("gold", "Gold/min", p => Rate(p.Gold, p.Game.Minutes)),
        new("vision", "Vision/min", p => Rate(p.Vision, p.Game.Minutes)),
        new("taken", "Damage taken/min", p => Rate(p.DamageTaken, p.Game.Minutes)),
        new("dmgGold", "Damage / gold", p => p.DamagePerGold),
        new("gankDeaths", "Gank / roam deaths", p => p.GankDeaths),
        new("picks", "Picked off", p => p.Picks),
        new("soloDeaths", "Solo deaths", p => p.SoloDeaths),
        new("share15", "Gold share at 15", p => p.Moments.Share15, true),
        new("shareEnd", "Final gold share", p => p.Moments.ShareEnd, true),
        new("bank", "Unspent before death", p => p.Moments.Bank.Value),
        new("pressure", "Team Δ after death", p => p.Moments.Pressure.Value),
        new("wonLane", "Lane Δ · their death", p => p.Moments.LaneWon.Value),
        new("lostLane", "Lane Δ · own death", p => p.Moments.LaneLost.Value),
        .. PlayerMoments.VisitColumns.Select(c => new StatTrendMetric(c.Key, c.Title, p => p.Moments.Visits.GetValueOrDefault(c.Key))),
    ];

    internal static IReadOnlyList<StatTrendPoint> Build(IEnumerable<AnalysisPlayerGame> source, StatTrendMetric metric, int window, int? lastGames = null)
    {
        window = Math.Clamp(window, 1, 100);
        var players = source.DistinctBy(p => p.Game.GameId)
            .OrderBy(p => p.Game.PlayedAt).ThenBy(p => p.Game.GameId, StringComparer.Ordinal).ToArray();
        var values = players.Select(metric.Read).Select(v => v is double n && double.IsFinite(n) ? v : null).ToArray();
        var points = players.Select((p, i) =>
        {
            var measured = values.Skip(Math.Max(0, i - window + 1)).Take(Math.Min(i + 1, window))
                .Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            return new StatTrendPoint(p, values[i], values[i].HasValue && measured.Length > 0 ? measured.Average() : null, measured.Length);
        }).ToArray();
        return lastGames is > 0 ? points.TakeLast(lastGames.Value).ToArray() : points;
    }

    internal static System.Drawing.RectangleF PlotArea(int width, int height, int dpi)
    {
        float scale = Math.Max(1, dpi) / 96f;
        float left = Math.Min(68 * scale, width * .24f);
        float right = Math.Min(18 * scale, width * .06f);
        float top = Math.Min(12 * scale, height * .12f);
        float bottom = Math.Min(34 * scale, height * .26f);
        return new(left, top, Math.Max(1, width - left - right), Math.Max(1, height - top - bottom));
    }

    private static double? Rate(double? value, double? denominator) => value.HasValue && denominator > 0 ? value / denominator : null;
}
