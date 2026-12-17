namespace League_Data_Recorder;

// Each condition uses a real stat with its own units. Only the pattern asks for
// a joint sample. A saved target still tracks the underlying stat independently.
internal sealed record PatternCondition(string Key, string Label, double Cutoff, bool AtLeast = false, double? High = null)
{
    internal bool Meets(double? value, double limit) => value is double v &&
        (AtLeast ? v >= limit - 1e-10 : v <= limit + 1e-10);
    internal string Limit(DevelopmentMetric metric, double limit) => (AtLeast ? "≥ " : "≤ ") + metric.Print(limit);
}

internal sealed record PatternEvidence(PatternCondition Test, DevelopmentMetric Metric, Measure Amount, int Count)
{
    internal bool Matches => Test.Meets(Amount.Value, Test.Cutoff);
    internal bool Severe => Test.High is double high && Test.Meets(Amount.Value, high);
    internal string Value => Metric.Print(Amount.Value);
    internal string Cutoff => Test.Limit(Metric, Test.Cutoff);
    internal string Sample => Count == 0 ? "No reading" : DevelopmentTrend.DescribeSample(Metric, Count, Amount);
    internal string Detail => $"{Metric.Name}   {Value}   ·   {Sample}   ·   Cutoff {Cutoff}" +
        (Matches ? "   ·   Matches" : "");
}

internal sealed record DevelopmentPattern(string Title, string Description, string Criteria, CardKind? Kind,
    PatternEvidence[] Evidence, int Count, string Period, AnalysisTeamGame[] Games)
{
    internal string Detail => string.Join("\n", new[] { Title, Period, Criteria }
        .Concat(Evidence.Select(e => e.Detail)).Append(Kind.HasValue ? Description : ""));
}

internal static class DevelopmentPatterns
{
    private enum Match { All, AnyTwo, FirstAndOne }

    internal static DevelopmentPattern[] Build(DevelopmentTrend[] trends, string? role)
    {
        if (trends.Length == 0) return [];
        var byKey = trends.ToDictionary(t => t.Metric.Key);
        var results = new List<DevelopmentPattern>();
        void Add(string title, Func<PatternEvidence[], string> describe, PatternCondition[] tests,
            Match match = Match.All, bool strength = false)
        {
            bool Enough(Func<int, bool> present) => match switch
            {
                Match.AnyTwo => Enumerable.Range(0, tests.Length).Count(present) >= 2,
                Match.FirstAndOne => present(0) && (present(1) || present(2)),
                _ => Enumerable.Range(0, tests.Length).All(present)
            };

            // Join by the exact game object from the filtered roster, before
            // applying the rolling window. Missing stats never become zeroes.
            var sources = tests.Select(test => byKey[test.Key]).ToArray();
            var readings = sources.Select(source => source.Points.ToDictionary(p => p.Game, p => p.Amount)).ToArray();
            var games = readings.SelectMany(r => r.Keys).Distinct()
                .Where(g => Enough(i => readings[i].ContainsKey(g)))
                .OrderBy(g => g.PlayedAt).ThenBy(g => g.GameId, StringComparer.Ordinal)
                .TakeLast(DevelopmentTrend.Window).ToArray();
            var evidence = tests.Select((test, i) =>
            {
                var points = games.Where(readings[i].ContainsKey).Select(g => readings[i][g]).ToArray();
                return new PatternEvidence(test, sources[i].Metric, Measure.Pool(points), points.Length);
            }).ToArray();

            // Two weak stats from entirely separate games cannot confirm each other.
            bool found = games.Any(g => Enough(i => evidence[i].Matches && readings[i].ContainsKey(g)));
            bool high = match == Match.All ? evidence.Any(e => e.Severe) :
                evidence.All(e => e.Matches) && games.Any(g => readings.All(r => r.ContainsKey(g)));
            CardKind? kind = !found ? null : strength ? CardKind.Strength : high ? CardKind.High : CardKind.Medium;
            string criteria = match switch
            {
                Match.AnyTwo => "While up 2,000+ gold · Any two cutoffs · High priority for all three together",
                Match.FirstAndOne => "Overall share plus fight share or callouts · High priority for all three together",
                _ => tests.Length == 2 ? "Both cutoffs required" : "All three cutoffs required"
            };
            if (evidence.FirstOrDefault(e => e.Test.High.HasValue) is { } severe)
                criteria += $" · High priority when {severe.Test.Label.ToLowerInvariant()} is {severe.Test.Limit(severe.Metric, severe.Test.High!.Value)}";
            if (tests.Any(t => t.Key == "ahead")) criteria = "Up 500+ gold at 15 · " + criteria;
            string Date(AnalysisTeamGame game) => game.PlayedAt?.ToString("MMM d, yyyy") ?? "Undated";
            string period = games.Length switch
            {
                0 => "No eligible games",
                1 => Date(games[0]),
                _ => $"{Date(games[0])} – {Date(games[^1])}"
            };
            results.Add(new(title, found ? describe(evidence) : "", criteria, kind, evidence, games.Length, period, games));
        }

        if (role == null)
        {
            Add("Leads slipping away", e => (e[0].Matches, e[1].Matches, e[2].Matches) switch
                {
                    (true, true, true) => "The team wins at most half of its fights and takes at most half of the epic monsters while ahead. Its gold lead also shrinks.",
                    (true, true, _) => "Despite a large gold lead, the team wins at most half of its fights and takes at most half of the epic monsters.",
                    (true, _, _) => "The team wins at most half of its fights while ahead, and its gold lead shrinks.",
                    _ => "The team takes at most half of the epic monsters while ahead, and its gold lead shrinks."
                },
                [new("fightPlus", "Fight win rate", .50), new("epicPlus", "Epic control", .50),
                 new("aheadPace", "Lead change per minute", -60)], Match.AnyTwo);
            Add("Fight wins with little payoff", _ =>
                "Most fight wins pass without an objective in the next minute. The team also gains little or no ground in gold over the next 90 seconds.",
                [new("convert", "Objective within 60s", .40, High: .25), new("winSwing", "Gold swing after 90s", 100)]);
            Add("Picks and unanswered objectives", _ =>
                "After 15 minutes, players often die in isolation shortly before epic captures. At least half of enemy captures go unanswered by a kill or objective.",
                [new("picks", "Picks per epic", .20, true), new("free", "Unanswered captures", .50, true, .70)]);
            Add("Fight wins that open the map", _ =>
                "Most fight wins are followed by an objective within a minute, and the team extends its gold advantage or cuts its deficit over the next 90 seconds.",
                [new("convert", "Objective within 60s", .68, true), new("winSwing", "Gold swing after 90s", 750, true)], strength: true);
        }
        else
        {
            Add("Quiet in comms", e => (e[1].Matches, e[2].Matches) switch
                {
                    (true, true) => "The player has a small share of team speech both overall and during fights. The transcript also contains few callouts from this player.",
                    (true, _) => "The player accounts for little of the team’s speech both overall and during fights.",
                    _ => "The player has a small share of team speech and makes few detected callouts."
                },
                [new("voiceShare", "Overall speech share", .12), new("fightVoice", "Fight speech share", .12),
                 new("calls", "Callouts per game", 2)], Match.FirstAndOne);
            if (LaneMatchups.Roles.Contains(role))
            {
                // 'ahead' already requires +500 at 15 and a known result. Use
                // the same phase for every game, even on older recordings.
                var kpGames = byKey["kp"].Points.Select(p => p.Game).ToHashSet();
                var leads = byKey["ahead"].Points.Where(p => kpGames.Contains(p.Game))
                    .TakeLast(DevelopmentTrend.Window).ToArray();
                var measured = byKey["lateKp"].Points.Select(p => p.Game).ToHashSet();
                bool late = leads.Length > 0 && leads.All(p => measured.Contains(p.Game));
                string key = late ? "lateKp" : "kp";
                string label = late ? "Kill participation from 15:00" : "Full-game kill participation";
                double low = role switch { "Top" => .40, "Jungle" or "Support" => .60, _ => .50 };
                double strong = byKey["kp"].Metric.Good!.Threshold;
                Add("Struggling to convert personal leads", _ =>
                    "The player leads their counterpart at 15 but participates in relatively few team kills for their role. The team wins at most half of these games.",
                    [new("lane15", "Gold difference at 15", 600, true), new("ahead", "Win rate", .50, High: .25),
                     new(key, label, low)]);
                Add("Converting a lead into team wins", _ =>
                    "When ahead of their counterpart at 15, the player participates in a large share of team kills and the team wins most of those games.",
                    [new("lane15", "Gold difference at 15", 600, true), new("ahead", "Win rate", .75, true),
                     new(key, label, strong, true)], strength: true);
            }
            Add("Frequent deaths with a high team cost", _ =>
                "The player dies often, and the team loses substantial ground in gold in the 30 seconds after those deaths.",
                [new("deaths", "Deaths per game", 5, true), new("pressure", "Team gold swing after 30s", -480, High: -800)]);
        }
        return results.ToArray();
    }
}
