namespace League_Data_Recorder;

internal sealed record GameExample(string Path, double? Time, string Hint)
{
    internal static double VideoStart(double gameTime, double? shift) => Math.Max(0, gameTime + (shift ?? 0) - 12);

    internal static GameExample? ForCard(DevelopmentTrend trend, CardKind? kind, DevelopmentPattern? pattern,
        IReadOnlyDictionary<string, DevelopmentTrend> trends, Func<string, bool> hasVideo)
    {
        if (pattern == null) return Find(trend, kind, hasVideo);
        GameExample? fallback = null;
        foreach (var evidence in pattern.Evidence.Where(e => e.Matches))
        {
            var sample = Find(trends[evidence.Metric.Key], kind, hasVideo, pattern.Games, evidence.Test);
            if (sample?.Time != null) return sample;
            fallback ??= sample;
        }
        return fallback;
    }

    private static GameExample? Find(DevelopmentTrend trend, CardKind? kind, Func<string, bool> hasVideo,
        AnalysisTeamGame[]? eligible = null, PatternCondition? test = null)
    {
        bool high = test?.AtLeast ?? (trend.Metric.Higher == (kind == CardKind.Strength));
        var points = trend.Points.Where(p => eligible == null || eligible.Contains(p.Game)).TakeLast(DevelopmentTrend.Window).Reverse()
            .OrderBy(p => (high ? -1 : 1) * p.Amount.Value).ToArray();
        GameExample? fallback = null;
        foreach (var p in points)
        {
            var g = p.Game;
            string path = g.RecordingPath;
            if (!hasVideo(path)) continue;
            string key = trend.Metric.Key;
            string text = $"{g.TeamName} vs {g.OpponentName} · {g.PlayedAt:MMM d} · {trend.Metric.Name}";
            fallback ??= new(path, null, "Open a game contributing to this statistic. " + text);
            // A rare death is not evidence for an avoidance card. An absent
            // call cannot be demonstrated by playing a successful one.
            if (!high && key is "solo" or "picked" or "picks" or "visited" or "visits" or "deaths" or
                "track" or "tracking" or "objective" or "roamCalls" or "enemyTimers" or "timers" or "calls") continue;
            if (test != null && !test.Meets(p.Amount.Value, test.Cutoff)) continue;
            bool outcome = key is "tower" or "dragons" or "convert" or "trade" or "free" or "kp" or "lateKp"
                or "fightPlus" or "fightMinus" or "fightEven" or "epicPlus" or "epicMinus" or "epicEven";
            var moment = (p.Player?.Moments.Examples ?? g.Moments.Examples)
                .Where(e => e.Metric == key && double.IsFinite(e.Seconds) && e.Seconds >= 0
                    && (!outcome || (e.Value > 0) == high))
                .OrderBy(e => high ? -e.Value : e.Value).FirstOrDefault();
            double? time = moment?.Seconds ?? key switch
            {
                "gd10" or "lane10" or "xp10" or "cs10" or "bridge" or "laneBridge" => 600,
                "gd15" or "lane15" or "xp15" or "cs15" or "close" or "recover" or "ahead" or "behind" or "even" => 900,
                _ when key.StartsWith("convert", StringComparison.Ordinal) && key.Length > 7 => 600,
                _ => (double?)null
            };
            if (time is not double seconds || seconds > g.Minutes * 60 + 1) continue;
            return new(path, seconds, $"{text} · game time {(int)seconds / 60}:{(int)seconds % 60:00}. Play from 12 seconds earlier.");
        }
        return fallback;
    }
}
