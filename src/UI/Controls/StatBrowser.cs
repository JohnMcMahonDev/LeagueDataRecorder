namespace League_Data_Recorder;

internal static class StatBrowser
{
    internal static readonly (string Label, string[] Columns)[] Groups =
    [
        ("Overview", ["WinRate", "Kda", "KillParticipation", "CsPerMinute", "DamagePerMinute"]),
        ("Combat", ["Kills", "Deaths", "Assists", "Kda", "KillParticipation"]),
        ("Damage", ["DamagePerMinute", "TakenPerMinute", "DamagePerGold", "DamagePerMinutePerDeath"]),
        ("Laning", ["GoldDiff10", "CsDiff10", "XpDiff10", "GoldDiff15", "CsDiff15", "XpDiff15"]),
        ("Gold & results", ["Share15", "ShareEnd", "Team15"]),
        ("Wins by gold at 15", ["AheadWinRate", "EvenWinRate", "BehindWinRate"]),
        ("Death types", ["Deaths", "GankDeaths", "Picks", "SoloDeaths"]),
        ("Death impact", ["Bank", "Pressure", "LaneWon", "LaneLost"]),
        ("Ganks & roams", PlayerMoments.VisitColumns.Select(c => c.Key).ToArray()),
        ("Economy & vision", ["CsPerMinute", "GoldPerMinute", "VisionPerMinute"]),
        ("Comms", ["CommsShare", "FightCommsShare", "Tracking", "RoamCalls", "ObjectiveCalls"]),
        ("Comms by gold", ["VoiceAhead", "VoiceEven", "VoiceBehind"]),
        ("Spell calls", ["Callouts", "SummonerCallouts", "UltimateCallouts", "EnemyCallouts", "EnemySummonerCallouts", "EnemyUltimateCallouts"])
    ];
    internal static readonly (string Heading, string[] Topics)[] PlayerTopics =
    [
        ("Performance", ["Overview", "Combat", "Damage", "Economy & vision"]),
        ("Lane & map", ["Laning", "Gold & results", "Wins by gold at 15", "Ganks & roams"]),
        ("Deaths", ["Death types", "Death impact"]),
        ("Communication", ["Comms", "Comms by gold", "Spell calls"])
    ];
    internal static readonly (string Heading, string[] Topics)[] TeamTopics =
    [
        ("Team play", ["Overview", "Fights & comms", "Gold & control"]),
        ("Breakdowns", ["Gold by role", "Objectives"])
    ];

    internal static readonly string[] ComparisonGroups = ["All metrics", "Combat & damage", "Laning & economy", "Deaths & visits", "Communication"];
    internal static int ComparisonGroup(string metric)
    {
        if (metric is "Outlook" || new[] { "Comms", "Tracking", "calls", "callouts" }.Any(s =>
            metric.Contains(s,StringComparison.OrdinalIgnoreCase))) return 4;
        if (metric is "Deaths" or "Solo deaths" or "Picked off" || new[] { "death", "visits", "ganks", "roams" }
            .Any(s => metric.Contains(s,StringComparison.OrdinalIgnoreCase))) return 3;
        if (metric is "Damage / gold" or "KP %" or "Kills" or "Assists" or "KDA" or "Damage/min" or "Taken/min") return 1;
        return 2;
    }

    internal static int Perspective(string key) => key.StartsWith("Ally", StringComparison.Ordinal) ? 0 :
        key.StartsWith("Enemy", StringComparison.Ordinal) ? 1 : 2;

    internal static bool Matches(string content, string query)
    {
        var terms = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return terms.All(t => content.Contains(t, StringComparison.OrdinalIgnoreCase));
    }
    internal static int FindNext(int count, int start, int step, Func<int, bool> match)
    {
        for (int i=1; i<=count; i++)
        {
            int next = (start + i * step + count) % count;
            if (match(next)) return next;
        }
        return -1;
    }
    internal static string Alias(string key) => key switch
    {
        "Kda" => "kill death assist ratio", "KillParticipation" => "kill participation KP",
        "DamagePerMinute" => "dpm", "CsPerMinute" => "farm creep score", "VisionPerMinute" => "ward vision score",
        "CommsShare" or "FightCommsShare" => "voice communication talk",
        "Bank" => "unspent wallet gold", "Team15" => "convert lead",
        "GoldDiff10" or "GoldDiff15" or "CsDiff10" or "CsDiff15" or "XpDiff10" or "XpDiff15" => "difference lane advantage",
        _ => ""
    };

    internal static string Label(string text)
    {
        string concise = text.Replace("Win rate · ", "").Replace(" at 15", "")
            .Replace("Fight win % · ", "").Replace(" · 90s after ", " after ")
            .Replace("Gold/min · ", "").Replace("All objectives · ", "").Replace("Epics · ", "")
            .Replace("Unspent gold gap · 15s before fight", "Unspent gold gap before fights");
        return char.ToUpperInvariant(concise[0]) + concise[1..];
    }

    internal static bool ShowTopics(int width, int dpi, bool focus) => !focus && width * 96 >= 1190 * dpi;
    internal static int PercentPixels(double value, int width) =>
        double.IsFinite(value) ? (int)Math.Round(Math.Clamp(value, 0, 1) * Math.Max(0,width)) : 0;
}

internal sealed record StatsSnapshot(int Count, int Players, int Wins, int Losses, string Duration, string Detail,
    string Outlook, string Recent)
{
    internal double? Rate => Wins + Losses == 0 ? null : (double)Wins / (Wins + Losses);
    internal static StatsSnapshot For(IReadOnlyList<AnalysisTeamGame> games)
    {
        string Time(IEnumerable<AnalysisTeamGame> sample)
        {
            if (GameAnalysis.Average(sample.Select(g => g.Minutes)) is not double minutes) return "—";
            int seconds = (int)Math.Round(minutes*60);
            return $"{seconds/60}:{seconds%60:00}";
        }
        int wins = games.Count(g => g.Won == true), losses = games.Count(g => g.Won == false);
        int players = games.SelectMany(g => g.Players).Select(p => p.Identity).Distinct().Count();
        string recent = new(games.Where(g => g.PlayedAt != null).OrderBy(g => g.PlayedAt).TakeLast(10)
            .Select(g => g.Won == true ? 'W' : g.Won == false ? 'L' : '?').ToArray());
        string detail = $"{wins} wins   ·   {losses} losses   ·   {games.Count - wins - losses} unknown results\n" +
            $"Average duration in wins   {Time(games.Where(g => g.Won == true))}    ·    Losses   {Time(games.Where(g => g.Won == false))}\n" +
            "Recent games run from oldest to newest by recorded date. A question mark means the result is missing.\n" +
            "Team outlook averages games with comms analysis.";
        string outlook = GameAnalysis.Average(games.Select(g => g.Outlook)) is double score ?
            (Math.Clamp(score,0,1)*100).ToString("0.0")+"/100" : "—";
        return new(games.Count, players, wins, losses, Time(games), detail, outlook, recent);
    }
}
