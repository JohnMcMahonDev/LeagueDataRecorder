namespace League_Data_Recorder;

// Every point carries its own denominator. A one-fight game has less influence
// than a ten-fight game on fight rates, but equal influence on per-game metrics.
internal sealed record DevelopmentGame(AnalysisTeamGame Team, AnalysisPlayerGame? Player = null);
internal sealed record DevelopmentPoint(AnalysisTeamGame Game, Measure Amount, AnalysisPlayerGame? Player = null);
internal sealed record CoachingCue(double Threshold, string Title, string Description, double? HighPriority = null);
internal enum CardKind { High, Medium, Strength }
internal sealed record CoachingCard(CardKind Kind, CoachingCue Cue);

internal sealed record DevelopmentMetric(string Key, string Name, string Format,
    Func<DevelopmentGame, Measure?> Read, CoachingCue? Good, CoachingCue? Concern,
    bool Higher = true, string Unit = "games")
{
    public override string ToString() => Name;
    internal bool Percent => Format == "P1";
    internal string Print(double? n) => n?.ToString(Format) ?? "—";
    internal string Change(double value) => Percent ? (100 * value).ToString("+0.#;-0.#;0") + " pp" :
        value.ToString(Format == "0.00" ? "+0.00;-0.00;0" : "+#,0;-#,0;0");

    internal string Criteria()
    {
        string At(double value, bool higher) => (higher ? "≥ " : "≤ ") + Print(value);
        var hints = new List<string>();
        if (Good != null) hints.Add("Strength " + At(Good.Threshold, Higher));
        if (Concern != null) hints.Add("Review " + At(Concern.Threshold, !Higher));
        if (Concern?.HighPriority is double high) hints.Add("High priority " + At(high, !Higher));
        if (hints.Count == 0) return "Available for custom targets";
        return string.Join("   ·   ", hints);
    }

    internal CoachingCard? Evaluate(double value)
    {
        bool Meets(double threshold, bool higher) => higher ? value >= threshold : value <= threshold;
        if (Good != null && Meets(Good.Threshold, Higher)) return new(CardKind.Strength, Good);
        if (Concern != null && Meets(Concern.Threshold, !Higher))
            return new(Concern.HighPriority is double h && Meets(h, !Higher) ? CardKind.High : CardKind.Medium, Concern);
        return null;
    }
}

internal sealed class DevelopmentTrend
{
    internal const int Window = 10;
    internal DevelopmentMetric Metric { get; }
    internal DevelopmentPoint[] Points { get; }
    internal Measure Current { get; }
    internal Measure Previous { get; }
    internal int Count => Math.Min(Window, Points.Length);
    internal int PreviousCount => Math.Clamp(Points.Length - Window, 0, Window);
    internal CoachingCard? Card => Current.Value is double value ? Metric.Evaluate(value) : null;
    internal static string Games(int count) => count == 1 ? "1 game" : $"{count} games";
    internal string Sample => DescribeSample(Metric, Count, Current);
    internal static string DescribeSample(DevelopmentMetric metric, int count, Measure current)
    {
        if (metric.Unit == "games" || count == 0) return Games(count);
        string unit = current.Weight == 1 ? metric.Unit.TrimEnd('s') : metric.Unit;
        string weight = current.Weight < .1 ? "<0.1" : current.Weight.ToString("0.#");
        return $"{Games(count)} · {weight} {unit}";
    }
    internal string Period => Points.Length == 0 ? "No eligible games" :
        $"{Points[^Count].Game.PlayedAt:MMM d, yyyy} – {Points[^1].Game.PlayedAt:MMM d, yyyy}";
    internal string Comparison => Previous.Value is double old && Current.Value is double now
        ? $"{Metric.Change(now - old)} vs previous {Games(PreviousCount)}" : "No earlier games";

    internal DevelopmentTrend(DevelopmentMetric metric, IEnumerable<DevelopmentGame> games)
    {
        Metric = metric;
        Points = games.Where(x => !x.Team.PartialStats).Select(x => new DevelopmentPoint(x.Team, metric.Read(x) ?? new(), x.Player))
            .Where(x => x.Amount.Value is double n && double.IsFinite(n))
            .OrderBy(x => x.Game.PlayedAt).ThenBy(x => x.Game.GameId, StringComparer.Ordinal).ToArray();
        Current = Rolling(Points.Length);
        Previous = Rolling(Points.Length - Window);
    }

    // 'end' is exclusive. Earlier points grow into a full window.
    internal Measure Rolling(int end)
    {
        int stop = Math.Clamp(end, 0, Points.Length);
        return Measure.Pool(Points[Math.Max(0, stop - Window)..stop].Select(p => p.Amount));
    }
}

internal sealed record DevelopmentTarget(string Team, string Slot, string Metric, double Value, bool AtLeast)
{
    internal bool Met(double value) => AtLeast ? value >= Value : value <= Value;
    internal bool Matches(string team, string slot, string key) => Team == team && Slot == slot && Metric == key;
    internal string Label(DevelopmentMetric metric) => (AtLeast ? "≥ " : "≤ ") + metric.Print(Value);
}

internal static class DevelopmentTargets
{
    private const string FileName = "development-targets.json";
    internal static List<DevelopmentTarget> Load() => PreferenceFiles.Load<List<DevelopmentTarget>>(FileName)
        .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Team) && t.Slot != null &&
            !string.IsNullOrWhiteSpace(t.Metric) && double.IsFinite(t.Value)).ToList();

    internal static void Save(string team, string slot, string key, DevelopmentTarget? replacement)
    {
        var all = Load();
        all.RemoveAll(t => t.Matches(team, slot, key));
        if (replacement != null) all.Add(replacement);
        PreferenceFiles.Save(FileName, all);
    }
}
