namespace League_Data_Recorder;

internal sealed record DraftLane(string Role, string Ally, string Enemy, AnalysisPlayerGame? AllyPlayer, PublicPlayer? EnemyPlayer,
    PublicLane? AllyGlobal, PublicLane? EnemyGlobal, PublicPlayer? AllyPublic = null);
internal enum DraftFactor { Scrims, Synergies, Champions, Matchups, SoloQueue }
internal sealed record DraftEvidence(DraftFactor Group, string Factor, string Sample, double Effect);
internal sealed record DraftLaneStats(DraftWinRate? Player, DraftWinRate? Pick, DraftWinRate? Matchup);
internal sealed record DraftSynergy(string First, string Second, DraftWinRate Record);
internal sealed record DraftEstimate(double? Chance, int MeasuredLanes, IReadOnlyList<DraftEvidence> Evidence,
    IReadOnlyList<DraftLaneStats> LaneStats, IReadOnlyList<DraftSynergy> Synergies);

internal static class DraftWinEstimate
{
    internal static bool IsScrim(AnalysisTeamGame game) => game.IsPlayerTeam == true &&
        game.GameType.Contains("scrim", StringComparison.OrdinalIgnoreCase);

    internal static DraftWinRate? Record(IEnumerable<AnalysisPlayerGame> players)
    {
        var games = players.Select(p => p.Game).Where(IsScrim).Where(g => g.Won.HasValue).DistinctBy(g => g.GameId).ToArray();
        return DraftWinRate.From(games.Count(g => g.Won == true), games.Length);
    }

    internal static DraftEstimate Calculate(IReadOnlyList<DraftLane> lanes, AnalysisPlayerGame[] scrims, Func<string, string> championName)
    {
        var evidence = new List<DraftEvidence>();
        var laneStats = new List<DraftLaneStats>(lanes.Count);
        var synergies = new List<DraftSynergy>();
        double change = 0;
        void Add(DraftFactor group, string factor, string sample, double effect)
        {
            evidence.Add(new(group, factor, sample, effect));
            change += effect;
        }
        var championKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Key(string name)
        {
            if (!championKeys.TryGetValue(name, out string? key))
                championKeys[name] = key = OpGg.Slug(championName(name));
            return key;
        }
        bool Same(string a, string b) => Key(a) is { Length: > 0 } key && key == Key(b);
        string SourceRecord(DraftWinRate? record) => record?.ToString() ?? "—";
        string PublicRecord(DraftWinRate? record) => record is { } r ? $"{r.Rate:P1} · {r.Games:N0} games" : "—";
        var baseline = Record(scrims);
        double teamRate = baseline?.Shrink(.5, 12) ?? .5;
        if (baseline is { } team) Add(DraftFactor.Scrims, "Team scrim record", team.ToString(), .23 * (teamRate - .5));

        int measured = 0;
        var activePicks = new List<(string Name, double Prior)>();
        foreach (var lane in lanes)
        {
            var allRole = scrims.Where(p => p.Role == lane.Role).ToArray();
            var roster = lane.AllyPlayer == null ? allRole : allRole.Where(p => p.Identity == lane.AllyPlayer.Identity).ToArray();
            var playerRecord = lane.AllyPlayer is { } player ? Record(scrims.Where(p => p.Identity == player.Identity)) : null;
            double playerRate = playerRecord?.Shrink(teamRate, 12) ?? teamRate;
            if (playerRecord.HasValue)
                Add(DraftFactor.Scrims, $"{lane.Role} · {lane.AllyPlayer!.Name} in scrims", SourceRecord(playerRecord), .10 / 5 * (playerRate - teamRate));

            var pick = Record(roster.Where(p => Same(p.Champion, lane.Ally)));
            double pickRate = pick?.Shrink(playerRate, 10) ?? playerRate;
            if (pick.HasValue)
                Add(DraftFactor.Scrims, $"{lane.Role} · {lane.Ally} in scrims", SourceRecord(pick), .10 / 5 * (pickRate - playerRate));
            if (Key(lane.Ally).Length > 0)
            {
                var champ = Record(scrims.Where(p => Same(p.Champion, lane.Ally)));
                activePicks.Add((lane.Ally, champ?.Shrink(teamRate, 10) ?? teamRate));
            }
            var laneScrims = allRole.Where(p => Same(p.Champion, lane.Ally) && Same(p.OpponentChampion, lane.Enemy)).ToArray();
            var scrimMatch = Record(laneScrims);
            laneStats.Add(new(playerRecord, pick, scrimMatch));
            if (scrimMatch is { } h2h)
            {
                double? at15 = GameAnalysis.Average(laneScrims.Select(p => p.LaneAt15?.Gold));
                string lead = at15 is double g ? $" · {g:+#,0;-#,0;0} gold at 15" : "";
                Add(DraftFactor.Scrims, $"{lane.Role} · scrim matchup", $"{lane.Ally} into {lane.Enemy} · {h2h}{lead}",
                    .12 / 5 * (h2h.Shrink(pickRate, 10) - pickRate));
            }

            var ourGlobal = lane.AllyGlobal?.Champion;
            var theirGlobal = lane.EnemyGlobal?.Champion;
            var globalMatch = lane.AllyGlobal?.Matchup;
            if (ourGlobal.HasValue || theirGlobal.HasValue || globalMatch.HasValue) measured++;
            if (ourGlobal.HasValue || theirGlobal.HasValue)
            {
                string patch = lane.AllyGlobal?.Patch is { Length: > 0 } a ? $" · patch {a}" :
                    lane.EnemyGlobal?.Patch is { Length: > 0 } b ? $" · patch {b}" : "";
                Add(DraftFactor.Champions, $"{lane.Role} · global champions (OP.GG)", $"{lane.Ally} {PublicRecord(ourGlobal)} / {lane.Enemy} {PublicRecord(theirGlobal)}{patch}",
                    .16 / 5 * ((ourGlobal?.Shrink(.5, 150) ?? .5) - (theirGlobal?.Shrink(.5, 150) ?? .5)));
            }
            if (globalMatch is { } matchup)
            {
                double matchupBaseline = ourGlobal?.Shrink(.5, 150) ?? .5;
                Add(DraftFactor.Matchups, $"{lane.Role} · global matchup (OP.GG)", $"{lane.Ally} into {lane.Enemy} · {matchup}",
                    .28 / 5 * (matchup.Shrink(matchupBaseline, 80) - matchupBaseline));
            }
            if (lane.AllyPublic is { Solo: { } allySolo } ally)
                Add(DraftFactor.SoloQueue, $"{lane.Role} · {ally.Account} solo queue (OP.GG)", allySolo.ToString(),
                    .08 / 5 * (allySolo.Shrink(.5, 50) - .5));
            if (lane.EnemyPlayer is { Solo: { } enemySolo } enemy)
                Add(DraftFactor.SoloQueue, $"{lane.Role} · {enemy.Account} solo queue (OP.GG)", enemySolo.ToString(),
                    -.08 / 5 * (enemySolo.Shrink(.5, 50) - .5));
        }

        var scrimTeams = activePicks.Count < 2 ? [] : scrims.GroupBy(p => p.Game.GameId)
            .Select(g => (Player: g.First(), Picks: g.Select(p => Key(p.Champion)).ToHashSet())).ToArray();
        for (int i = 0; i < activePicks.Count; i++)
        for (int j = i + 1; j < activePicks.Count; j++)
        {
            var left = activePicks[i]; var right = activePicks[j];
            string leftKey = Key(left.Name), rightKey = Key(right.Name);
            var together = scrimTeams.Where(g => g.Picks.Contains(leftKey) && g.Picks.Contains(rightKey))
                .Select(g => g.Player);
            var pair = Record(together);
            if (pair is not { } record) continue;
            synergies.Add(new(left.Name, right.Name, record));
            double expectation = (left.Prior + right.Prior) / 2;
            Add(DraftFactor.Synergies, $"Scrim synergy · {left.Name} + {right.Name}", record.ToString(),
                .16 / 10 * (record.Shrink(expectation, 12) - expectation));
        }

        return new(evidence.Count == 0 ? null : Math.Clamp(.5 + change, .2, .8), measured, evidence, laneStats, synergies);
    }
}
