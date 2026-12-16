namespace League_Data_Recorder;

internal sealed record DraftLane(string Role, string Ally, string Enemy, AnalysisPlayerGame? AllyPlayer, PublicPlayer? EnemyPlayer,
    PublicLane? AllyGlobal, PublicLane? EnemyGlobal, PublicPlayer? AllyPublic = null);
internal enum DraftFactor { Scrims, Synergies, Champions, Matchups, SoloQueue, Composition }
internal sealed record DraftEvidence(DraftFactor Group, string Factor, string Sample, double Effect, bool PublicDuo = false);
internal sealed record DraftLaneStats(DraftWinRate? Player, DraftWinRate? Pick, DraftWinRate? Matchup);
internal sealed record DraftSynergy(string First, string Second, DraftWinRate Record);
internal sealed record DraftEstimate(double? Chance, double? DraftOnly, int MeasuredLanes, IReadOnlyList<DraftEvidence> Evidence,
    IReadOnlyList<DraftLaneStats> LaneStats, IReadOnlyList<DraftSynergy> Synergies, int ScrimCount,
    int AllyProfiles, int EnemyProfiles, int GlobalPicks, DraftShape? AllyShape, DraftShape? EnemyShape)
{
    internal string Coverage => $"OP.GG matchups {MeasuredLanes}/5   ·   Role stats {GlobalPicks}/10   ·   Solo queue {AllyProfiles}/5 vs {EnemyProfiles}/5   ·   {ScrimCount} scrims";
}

internal static class DraftWinEstimate
{
    internal static bool IsScrim(AnalysisTeamGame game) => game.IsPlayerTeam == true && !game.PartialStats &&
        game.GameType.Contains("scrim", StringComparison.OrdinalIgnoreCase);

    internal static DraftWinRate? Record(IEnumerable<AnalysisPlayerGame> players)
    {
        var games = players.Select(p => p.Game).Where(IsScrim).Where(g => g.Won.HasValue).DistinctBy(g => g.GameId).ToArray();
        return DraftWinRate.From(games.Count(g => g.Won == true), games.Length);
    }

    internal static PublicChampion? OnPick(PublicPlayer? player, string name)
    {
        string key = OpGg.Slug(name);
        return key.Length == 0 ? null : player?.Champions.FirstOrDefault(p => OpGg.Slug(p.Name) == key);
    }

    // Global champion strength and a head-to-head result describe overlapping games.
    // The latter contributes only its departure from the two role baselines.
    private static double Global(DraftWinRate? record) => record?.Shrink(.5, 500) ?? .5;
    internal static DraftEstimate Calculate(IReadOnlyList<DraftLane> lanes, AnalysisPlayerGame[] scrims, Func<string, string> championName)
    {
        var evidence = new List<DraftEvidence>();
        var stats = new List<DraftLaneStats>();
        var synergies = new List<DraftSynergy>();
        void Add(DraftFactor group, string name, string sample, double effect) => evidence.Add(new(group, name, sample, effect));
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Key(string name)
        {
            if (!keys.TryGetValue(name, out string? key)) keys[name] = key = OpGg.Slug(championName(name));
            return key;
        }
        var history = scrims.Where(p => IsScrim(p.Game) && p.Game.Won.HasValue).ToArray();
        var team = Record(history);
        double baseline = team?.Shrink(.5, 20) ?? .5;
        if (team.HasValue) Add(DraftFactor.Scrims, "Team record", team.Value.ToString(), .29 * (baseline - .5));

        int measured = 0, picks = 0;
        var active = new List<(DraftLane Lane, AnalysisPlayerGame[] Games, double Expected)>();
        foreach (var lane in lanes)
        {
            string a = Key(lane.Ally), b = Key(lane.Enemy);
            var role = history.Where(p => p.Role == lane.Role).ToArray();
            var selected = lane.AllyPlayer;
            var personal = selected == null ? role : role.Where(p =>
                p.Identity.Equals(selected.Identity, StringComparison.OrdinalIgnoreCase)).ToArray();
            // A player imported without a scrim identity has no personal scrim record.
            var player = selected == null ? null : Record(personal);
            // Nested samples are compared with the observed parent record.
            // If the same five people played every game together, those games
            // cannot independently prove five player edges and ten duo edges.
            double teamObserved = team?.Rate ?? .5;
            double prior = player?.Rate ?? teamObserved;
            if (player is { } p)
                Add(DraftFactor.Scrims, $"{lane.Role} · {selected!.Name}", p.ToString(), .095 * (p.Shrink(teamObserved, 12) - teamObserved));
            var pickGames = personal.Where(p => a.Length > 0 && Key(p.Champion) == a).ToArray();
            var pick = Record(pickGames);
            double expected = pick?.Rate ?? prior;
            if (pick is { } played)
                Add(DraftFactor.Scrims, $"{lane.Role} · {lane.Ally}", played.ToString(), .17 * (played.Shrink(prior, 9) - prior));
            if (pickGames.Length > 0) active.Add((lane, pickGames, expected));

            var versus = pickGames.Where(p => b.Length > 0 && Key(p.OpponentChampion) == b).ToArray();
            var local = Record(versus);
            stats.Add(new(player, pick, local));
            if (local is { } match)
            {
                var gold = GameAnalysis.Average(versus.Select(p => p.LaneAt15?.Gold));
                string detail = gold.HasValue ? $" · {gold:+#,0;-#,0;0} gold at 15" : "";
                Add(DraftFactor.Scrims, $"{lane.Role} · {lane.Ally} vs {lane.Enemy}", match + detail,
                    .115 * (match.Shrink(expected, 9) - expected));
            }

            var ours = a.Length > 0 ? lane.AllyGlobal?.Champion : null;
            var theirs = b.Length > 0 ? lane.EnemyGlobal?.Champion : null;
            double edge = Global(ours) - Global(theirs);
            string patch = lane.AllyGlobal?.Patch is { Length: > 0 } version ? $" · {version}" : "";
            string Rate(DraftWinRate? rate) => rate is { } r ? $"{r.Rate:P1} ({r.Games:N0})" : "—";
            if (ours.HasValue || theirs.HasValue)
            {
                picks += (ours.HasValue ? 1 : 0) + (theirs.HasValue ? 1 : 0);
                Add(DraftFactor.Champions, $"{lane.Role} · role win rates",
                    $"{lane.Ally} {Rate(ours)} vs {lane.Enemy} {Rate(theirs)}{patch}", .60 * edge);
            }
            if (a.Length > 0 && b.Length > 0 && lane.AllyGlobal?.Matchup is { } publicMatch)
            {
                measured++;
                double reference = Math.Clamp(.5 + edge, .25, .75);
                Add(DraftFactor.Matchups, $"{lane.Role} · {lane.Ally} vs {lane.Enemy}",
                    $"{Rate(publicMatch)} · expected {reference:P1}{patch}",
                    .60 * (publicMatch.Shrink(reference, 150) - reference));
            }

            void Solo(PublicPlayer? profile, string champion, double sign)
            {
                if (profile == null) return;
                string who = $"{(sign > 0 ? "Ally" : "Enemy")} {lane.Role} · {profile.Account}";
                double solo = profile.Solo?.Shrink(.5, 50) ?? .5;
                if (profile.Solo is { } record)
                    Add(DraftFactor.SoloQueue, who, $"{profile.Rank} · {record}", sign * .18 * (solo - .5));
                if (OnPick(profile, champion) is { } main)
                {
                    // Ranked champion records are a subset of overall experience.
                    Add(DraftFactor.SoloQueue, who + " · " + champion, main.Record.ToString(),
                        sign * .15 * (main.Record.Shrink(solo, 25) - solo));
                }
            }
            Solo(lane.AllyPublic, lane.Ally, 1);
            Solo(lane.EnemyPlayer, lane.Enemy, -1);
        }

        // Join exact champion, role and selected player by game. A pair is
        // compared with its individual picks so a strong roster is not counted ten times.
        for (int i = 0; i < active.Count; i++)
        for (int j = i + 1; j < active.Count; j++)
        {
            var first = active[i];
            var second = active[j];
            var ids = first.Games.Select(p => p.Game.GameId).ToHashSet();
            var pair = Record(second.Games.Where(p => ids.Contains(p.Game.GameId)));
            if (pair is not { } record) continue;
            synergies.Add(new(first.Lane.Ally, second.Lane.Ally, record));
            double prior = (first.Expected + second.Expected) / 2;
            Add(DraftFactor.Synergies, $"Scrims · {first.Lane.Ally} + {second.Lane.Ally}", record.ToString(),
                .085 * (record.Shrink(prior, 14) - prior));
        }

        var adc = lanes.FirstOrDefault(l => l.Role == "ADC");
        var support = lanes.FirstOrDefault(l => l.Role == "Support");
        if (adc != null && support != null)
        {
            void Bottom(PublicLane? carry, PublicLane? partner, string names, double sign)
            {
                if (carry?.Duo is not { } duo) return;
                double prior = Math.Clamp(Global(carry.Champion) + Global(partner?.Champion) - .5, .25, .75);
                evidence.Add(new(DraftFactor.Synergies, "OP.GG · " + names, duo.ToString(),
                    sign * .4 * (duo.Shrink(prior, 250) - prior), PublicDuo: true));
            }
            Bottom(adc.AllyGlobal, support.AllyGlobal, $"{adc.Ally} + {support.Ally}", 1);
            Bottom(adc.EnemyGlobal, support.EnemyGlobal, $"{adc.Enemy} + {support.Enemy}", -1);
        }

        var ally = DraftComposition.Shape(lanes, false);
        var enemy = DraftComposition.Shape(lanes, true);
        if (ally != null && enemy != null)
        {
            evidence.AddRange(DraftComposition.Assess(ally, enemy, false));
            evidence.AddRange(DraftComposition.Assess(enemy, ally, true));
            if (!evidence.Any(e => e.Group == DraftFactor.Composition))
                Add(DraftFactor.Composition, "Both lineups", "No clear structural disadvantage detected.", 0);
        }

        // Recalculate the draft in isolation before capping. Removing player
        // effects after the nonlinear transform would distort this comparison.
        var publicDraft = evidence.Where(e => e.PublicDuo ||
            e.Group is DraftFactor.Champions or DraftFactor.Matchups or DraftFactor.Composition).ToArray();
        bool complete = lanes.Count == 5 && lanes.All(l => Key(l.Ally).Length > 0 && Key(l.Enemy).Length > 0);
        var draftOnly = complete ? Combine(publicDraft).Chance : null;
        var (chance, final) = Combine(evidence);
        return new(chance, draftOnly, measured, final, stats, synergies, team?.Games ?? 0,
            lanes.Count(l => l.AllyPublic?.Solo != null), lanes.Count(l => l.EnemyPlayer?.Solo != null), picks, ally, enemy);
    }

    // Bound correlated groups and soften extreme totals. Apply the same
    // transformation to the visible contributions so they reconcile to the odds.
    private static (double? Chance, DraftEvidence[] Final) Combine(IReadOnlyList<DraftEvidence> evidence)
    {
        if (evidence.Count == 0) return (null, []);
        double Limit(DraftFactor factor) => factor switch
        {
            DraftFactor.Scrims => .135, DraftFactor.Synergies => .085, DraftFactor.SoloQueue => .125,
            DraftFactor.Champions => .14, DraftFactor.Matchups => .19, _ => .17
        };
        var scales = evidence.GroupBy(e => e.Group).ToDictionary(g => g.Key,
            g => Math.Min(1, Limit(g.Key) / Math.Max(.000001, Math.Abs(g.Sum(e => e.Effect)))));
        double total = evidence.Sum(e => e.Effect * scales[e.Group]);
        double move = .40 * Math.Tanh(total / .40);
        double scale = total == 0 ? 1 : move / total;
        var final = evidence.Select(e => e with { Effect = e.Effect * scales[e.Group] * scale }).ToArray();
        return (.5 + move, final);
    }
}
