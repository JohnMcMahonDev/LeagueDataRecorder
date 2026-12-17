using System.Text.Json;
using static League_Data_Recorder.MatchGoldHistory;

namespace League_Data_Recorder;

// Preserve weights through filtering, especially when games have different fight counts.
internal sealed class Measure
{
    public double Sum { get; set; }
    public double Weight { get; set; }
    internal double? Value => Weight > 0 ? Sum / Weight : null;
    internal void Add(double? amount, double weight = 1)
    {
        if (amount is not double n || !double.IsFinite(n) || weight <= 0) return;
        Sum += n;
        Weight += weight;
    }
    internal static Measure Pool(IEnumerable<Measure?> items)
    {
        var result = new Measure();
        foreach (var m in items) if (m != null) result.Add(m.Sum, m.Weight);
        return result;
    }
}

internal sealed record FightResult(double? Lead, double? UnspentGap, bool? Won, double? Swing);
internal sealed record ObjectiveResult(int Band, bool Taken, bool Epic);
internal sealed record PlayerColumn(string Key, string Title, string Format, string Help);

internal sealed record CoachingMoment(string Metric, double Seconds, double Value = 1);

internal sealed class PlayerMoments
{
    public List<CoachingMoment> Examples { get; set; } = [];
    public double? KillParticipationAfter15 { get; set; }
    public double? Share15 { get; set; }
    public double? ShareEnd { get; set; }
    public Measure Bank { get; set; } = new();
    public Measure Pressure { get; set; } = new();
    public Measure LaneWon { get; set; } = new();
    public Measure LaneLost { get; set; } = new();
    public Dictionary<string, int?> Visits { get; set; } = new();

    internal const int PersonalLead = 500;
    internal static int GoldBand(double lead) => lead >= PersonalLead ? 1 : lead <= -PersonalLead ? -1 : 0;

    private const string Window = " From death to +30s, whoever got the kill. Estimated between recorded frames. Incomplete windows excluded.";
    private const string Share = "Share of assigned player speech while this player is in this gold range against the opposing role. Coach and unassigned speech excluded.";
    internal static readonly PlayerColumn[] VisitColumns = LaneMatchups.Roles.SelectMany(role =>
    {
        string source = role == "ADC" ? role : role.ToLowerInvariant();
        string kind = role == "Jungle" ? "ganks" : "roams";
        return new PlayerColumn[]
        {
            new("Ally" + role, "Ally " + source + " " + kind, "0.00",
                $"Kills in your lane where you and a visiting allied {role} both participated, per eligible game. " + TeamMetrics.GankRule),
            new("Enemy" + role, "Enemy " + source + " " + kind, "0.00",
                $"Your deaths involving a visiting enemy {role}, per eligible game. " + TeamMetrics.GankRule)
        };
    }).Concat(new PlayerColumn[]
    {
        new("Made", "Visits made", "0.00", "Kills you participated in as a visitor, per eligible game. " + TeamMetrics.GankRule),
        new("ToTop", "To top", "0.00", "Top lane kills you participated in while visiting, per game. " + TeamMetrics.GankRule),
        new("ToMid", "To mid", "0.00", "Mid lane kills you participated in while visiting, per game. " + TeamMetrics.GankRule),
        new("ToRiver", "In river", "0.00", "River kills you participated in as the jungler, per game. " + TeamMetrics.GankRule),
        new("ToBot", "To bot", "0.00", "Bot lane kills you participated in while visiting, per game. " + TeamMetrics.GankRule)
    }).ToArray();
    internal const string Delta = "+#,0;-#,0;0";
    internal static readonly PlayerColumn[] Columns =
    [
        new("Share15", "Gold share at 15", "P1", "Share of team gold at 15:00, averaged across complete team samples."),
        new("ShareEnd", "Final gold share", "P1", "Share of final team gold. Partial scores excluded."),
        new("AheadWinRate", "Win % · up 500+", "P1", "Wins with ≥500 gold over the opposing role at 15:00."),
        new("EvenWinRate", "Win % · within 500", "P1", "Wins with an absolute role difference below 500 gold at 15:00."),
        new("BehindWinRate", "Win % · down 500+", "P1", "Wins trailing the opposing role by ≥500 at 15:00."),
        new("Team15", "Team gold lead at 15 when player led by 500+ at 10", Delta, "Team gold difference at 15:00 when this player led their role by ≥500 at 10:00."),
        new("Bank", "Unspent 15s before death", "N0", "Wallet 15s before death. Last prior reading, up to 65s earlier on sparse timelines. No later kill gold included."),
        new("Pressure", "Team swing after death", Delta, "Change in team gold lead after this player dies." + Window),
        new("LaneWon", "Lane swing after enemy death", Delta, "Change in this player's gold lead over the opposing role after that opponent dies." + Window),
        new("LaneLost", "Lane swing after own death", Delta, "Change in this player's gold lead over the opposing role after this player dies." + Window),
        .. VisitColumns,
        new("VoiceAhead", "Ahead by 500+", "P1", Share),
        new("VoiceEven", "Within 500", "P1", Share + " Absolute difference below 500."),
        new("VoiceBehind", "Behind by 500+", "P1", Share)
    ];

    internal static Dictionary<string, Measure> Summarize(List<AnalysisPlayerGame> players)
    {
        var result = Columns.ToDictionary(c => c.Key, _ => new Measure());
        foreach (var p in players)
        {
            var m = p.Moments;
            result["Share15"].Add(m.Share15);
            result["ShareEnd"].Add(m.ShareEnd);
            if (p.LaneAt10?.Gold >= PersonalLead) result["Team15"].Add(p.Game.Moments.Gold15);
            if (p.Game.Won is bool won && p.LaneAt15?.Gold is double lead)
                result[GoldBand(lead) switch { 1 => "AheadWinRate", -1 => "BehindWinRate", _ => "EvenWinRate" }].Add(won ? 1 : 0);
            void Include(string key, Measure? sample)
            {
                if (sample != null) result[key].Add(sample.Sum, sample.Weight);
            }
            Include("Bank", m.Bank);
            Include("Pressure", m.Pressure);
            Include("LaneWon", m.LaneWon);
            Include("LaneLost", m.LaneLost);
            foreach (var (key, count) in m.Visits) result[key].Add(count);
            Include("VoiceAhead", p.Comms?.ByGold.GetValueOrDefault(1));
            Include("VoiceEven", p.Comms?.ByGold.GetValueOrDefault(0));
            Include("VoiceBehind", p.Comms?.ByGold.GetValueOrDefault(-1));
        }
        return result;
    }

}

internal static partial class TeamMetrics
{
    internal const int AfterFightSeconds = 90;
    internal static int Band(double lead) => lead >= 2000 ? 1 : lead <= -2000 ? -1 : 0;

    internal static bool HasLiveGold(JsonElement live)
    {
        var frames = Get(live, "teamGold");
        return frames.ValueKind != JsonValueKind.Array || frames.GetArrayLength() > 0;
    }

    internal static VideoGoldTimeline SelectHistory(VideoGoldTimeline match, VideoGoldTimeline live)
    {
        if (match.Samples.Count == 0) return live;
        // Prefer the finer feed when its coverage is comparable.
        if (live.Samples.Count > match.Samples.Count && live.Samples[0].GameTime <= match.Samples[0].GameTime + 60 &&
            live.Samples[^1].GameTime >= match.Samples[^1].GameTime - 15) return live;
        return match;
    }

    internal static IEnumerable<(double Start, double End, double Change, int State)> Intervals(VideoGoldTimeline source, int sign)
    {
        for (int i = 1; i < source.Samples.Count; i++)
        {
            var a = source.Samples[i - 1];
            var b = source.Samples[i];
            if (b.GameTime <= a.GameTime || b.GameTime - a.GameTime > Math.Min(75, source.MaxSampleGapSeconds)) continue;
            yield return (a.GameTime, b.GameTime, sign * (b.Advantage - a.Advantage), Band(sign * a.Advantage));
        }
    }

    private sealed class Wallet
    {
        internal readonly List<(double At, double Value)> Total = [], Cash = [];
        internal double? At10 => AtMinute(600);
        internal double? At15 => AtMinute(900);
        private double? AtMinute(double t) => Total.Where(x => Math.Abs(x.At - t) <= 2).OrderBy(x => Math.Abs(x.At - t))
            .Select(x => (double?)x.Value).FirstOrDefault();

        internal static (double At, double Value)? Before(List<(double At, double Value)> samples, double time)
        {
            int i = UpperBound(samples, time) - 1;
            return i >= 0 && time - samples[i].At <= 65 ? samples[i] : null;
        }

        private static int UpperBound(List<(double At, double Value)> samples, double time)
        {
            int lo = 0, hi = samples.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (samples[mid].At <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        private double? Earned(double time)
        {
            int i = UpperBound(Total, time);
            if (i == 0) return null;
            var a = Total[i - 1];
            if (a.At == time) return a.Value;
            if (i == Total.Count) return null;
            var b = Total[i];
            if (b.At - a.At > 75 || b.Value < a.Value) return null;
            return a.Value + (b.Value - a.Value) * ((time - a.At) / (b.At - a.At));
        }

        internal double? Gain(double time) => Earned(time + 30) - Earned(time);
        internal void Add(double at, double? total, double? cash)
        {
            if (total is double t) Total.Add((at, t));
            if (cash is double c) Cash.Add((at, c));
        }
    }

    private static Dictionary<AnalysisPlayerGame, Wallet> ReadGold(AnalysisPlayerGame[] people,
        JsonElement[] frames, JsonElement live, Func<string, AnalysisPlayerGame?> resolve, JsonElement post)
    {
        var money = people.ToDictionary(p => p, _ => new Wallet());
        var byId = people.Where(p => p.ParticipantId is > 0).GroupBy(p => p.ParticipantId!.Value)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        foreach (var frame in frames)
        {
            if (Time(frame, "timestamp") is not double ms) continue;
            var group = Get(frame, "participantFrames");
            var samples = group.ValueKind == JsonValueKind.Object ? group.EnumerateObject().Select(x => x.Value) : Items(group);
            foreach (var sample in samples)
            {
                if (!byId.TryGetValue(Id(sample, "participantId"), out var p) ||
                    Id(sample, "teamId") is > 0 and var side && side != p.Game.TeamId) continue;
                money[p].Add(ms / 1000, Time(sample, "totalGold"), Time(sample, "currentGold"));
            }
        }
        foreach (var row in Items(Get(live, "players")))
        {
            if (resolve(Text(row, "riotId")) is not { } player) continue;
            int? team = Text(row, "team").ToUpperInvariant() switch
            { "ORDER" or "BLUE" or "100" => 100, "CHAOS" or "RED" or "200" => 200, _ => null };
            if (team != null && team != player.Game.TeamId) continue;
            var w = money[player];
            foreach (var point in Items(Get(row, "timeline")))
            {
                var total = Time(point, "totalGold");
                var cash = Time(point, "currentGold");
                if ((total != null || cash != null) && Time(point, "time") is double at) w.Add(at, total, cash);
            }
        }
        var local = Get(post, "localPlayer");
        var active = resolve(Text(local, "riotId"));
        if (active == null && Text(local, "puuid") is { Length: > 0 } puuid)
            active = people.FirstOrDefault(p => p.Identity.Equals("puuid:" + puuid, StringComparison.OrdinalIgnoreCase));
        if (active != null)
            foreach (var point in Items(Get(live, "activePlayerGold")))
                if (Time(point, "time") is double at && Time(point, "gold") is double cash)
                    money[active].Cash.Add((at, cash));
        foreach (var w in money.Values)
            foreach (var list in new[] { w.Total, w.Cash }) list.Sort((a, b) => a.At.CompareTo(b.At));
        return money;
    }

    private static void MeasureGame(AnalysisTeamGame game, AnalysisTeamGame enemy, VideoGoldTimeline gold,
        Dictionary<AnalysisPlayerGame, Wallet> wallets, List<CommsFightWindow> fights, List<Death> deaths,
        List<VideoObjectiveTakenCue> captures, bool covered)
    {
        var stats = game.Moments;
        int sign = game.TeamId == 100 ? 1 : -1;
        stats.FightCoverage = covered && !game.PartialStats;
        double? Prior(double t)
        {
            var sample = gold.Samples.LastOrDefault(s => s.GameTime < t);
            return sample != null && t - sample.GameTime <= Math.Min(65, gold.MaxSampleGapSeconds) ? sign * sample.Advantage : null;
        }
        double? Swing(double t, int seconds)
        {
            if (game.Minutes * 60 < t + seconds) return null;
            return sign * (GoldAt(gold, t + seconds)?.Advantage - GoldAt(gold, t)?.Advantage);
        }
        foreach (var interval in Intervals(gold, sign))
        {
            if (interval.State == 0) continue;
            var rate = interval.State == 1 ? stats.Ahead : stats.Behind;
            if (interval.End > interval.Start)
                stats.Examples.Add(new(interval.State == 1 ? "aheadPace" : "behindPace", interval.Start, interval.Change * 60 / (interval.End - interval.Start)));
            rate.Add(interval.Change, (interval.End - interval.Start) / 60);
        }
        foreach (var c in captures)
            if (c.TeamId is 100 or 200 && Prior(c.GameTime) is double lead)
            {
                bool epic = c.Kind is not ("tower" or "inhibitor");
                stats.Control.Add(new(Band(lead), c.TeamId == game.TeamId, epic));
                if (epic) stats.Examples.Add(new("epic" + Bracket(lead), c.GameTime, c.TeamId == game.TeamId ? 1 : 0));
                if (c.Kind == "dragon") stats.Examples.Add(new("dragons", c.GameTime, c.TeamId == game.TeamId ? 1 : 0));
            }
        static string Bracket(double gap) => Band(gap) switch { 1 => "Plus", -1 => "Minus", _ => "Even" };
        foreach (var fight in fights)
        {
            int diff = fight.KillsByTeam.GetValueOrDefault(game.TeamId) - fight.KillsByTeam.GetValueOrDefault(enemy.TeamId);
            bool? won = diff == 0 || fight.UnresolvedKills > 0 ? null : diff > 0;
            double? UnspentGap()
            {
                if (game.Players.Count != 5 || enemy.Players.Count != 5) return null;
                double cutoff = fight.Start - 15;
                // Total lead minus spent lead equals the difference between team wallets.
                // Step back to the latest common frame if a player is absent from a reading.
                double t = cutoff;
                while (cutoff - t <= 65)
                {
                    double next = t, difference = 0;
                    foreach (var (p, wallet) in wallets)
                    {
                        if (Wallet.Before(wallet.Cash, t) is not { } sample) return null;
                        next = Math.Min(next, sample.At);
                        difference += p.Game == game ? sample.Value : -sample.Value;
                    }
                    if (next == t) return difference;
                    t = next;
                }
                return null;
            }
            var sample = new FightResult(Prior(fight.Start), UnspentGap(), won, Swing(fight.End - 6, AfterFightSeconds));
            stats.Fights.Add(sample);
            if (sample.UnspentGap is double cash) stats.Examples.Add(new("cash", fight.Start - 15, cash));
            if (won.HasValue && sample.Swing is double swing)
                stats.Examples.Add(new(won.Value ? "winSwing" : "lossSwing", fight.Start, swing));
            if (won.HasValue && sample.Lead is double gap)
                stats.Examples.Add(new("fight" + Bracket(gap), fight.Start, won.Value ? 1 : 0));
        }
        double? Sum(Func<AnalysisPlayerGame, double?> get)
        {
            if (game.Players.Count != 5) return null;
            double? sum = 0;
            foreach (var p in game.Players) sum += get(p);
            return sum;
        }
        var at15 = game.Players.ToDictionary(p => p, p => wallets[p].At15);
        var team15 = Sum(p => at15[p]);
        foreach (var p in game.Players)
        {
            var m = p.Moments;
            if (team15 > 0) m.Share15 = at15[p] / team15;
            var lost = deaths.Where(d => d.Victim == p).ToArray();
            foreach (var d in lost)
            {
                if (Wallet.Before(wallets[p].Cash, d.Time - 15)?.Value is double bank)
                {
                    m.Bank.Add(bank);
                    m.Examples.Add(new("cash", d.Time - 15, bank));
                }
                if (Swing(d.Time, 30) is double delta)
                {
                    m.Pressure.Add(delta);
                    m.Examples.Add(new("pressure", d.Time, delta));
                }
            }
            if (!LaneMatchups.Roles.Contains(p.Role) || game.Players.Count(q => q.Role == p.Role) != 1 ||
                enemy.Players.Count(q => q.Role == p.Role) != 1) continue;
            var other = enemy.Players.Single(q => q.Role == p.Role);
            // Some spectator feeds have cumulative gold but no lane frames.
            if (p.LaneAt10?.Gold == null && wallets[p].At10 - wallets[other].At10 is double delta10)
                p.LaneAt10 = new(600, 600, delta10, p.LaneAt10?.Cs, p.LaneAt10?.Xp);
            if (p.LaneAt15?.Gold == null && at15[p] - wallets[other].At15 is double delta15)
                p.LaneAt15 = new(900, 900, delta15, p.LaneAt15?.Cs, p.LaneAt15?.Xp);
            var taken = deaths.Where(d => d.Victim == other).ToArray();
            foreach (var d in taken.Concat(lost))
            {
                if (game.Minutes * 60 < d.Time + 30) continue;
                var change = wallets[p].Gain(d.Time) - wallets[other].Gain(d.Time);
                (d.Victim == other ? m.LaneWon : m.LaneLost).Add(change);
                if (change is double delta) m.Examples.Add(new(d.Victim == other ? "punish" : "return", d.Time, delta));
            }
        }
    }

    private static void AddContext(List<TeamMetric> rows, List<AnalysisTeamGame> games)
    {
        const string combat = "Fights & comms", economy = "Gold & control";
        const string signed = PlayerMoments.Delta;
        const string prior = " Uses the last sample before the event, up to 65s earlier.";
        var fights = games.SelectMany(g => g.Moments.Fights).ToArray();
        string heading = "Fight pace, spending and voice";
        void Show(string group, string label, Measure amount, string format, string unit, string note) =>
            rows.Add(new(label, amount.Value?.ToString(format) ?? "—", amount.Weight.ToString(unit is "min" or "s" ? "0.0" : "N0") + " " + unit, note, group, heading));
        void Mean(string group, string label, IEnumerable<double?> values, string format, string unit, string note)
        {
            var amount = new Measure();
            foreach (var v in values) amount.Add(v);
            Show(group, label, amount, format, unit, note);
        }
        void Rate(string group, string label, IEnumerable<bool> outcomes, string note)
        {
            int total = 0, wins = 0;
            foreach (bool yes in outcomes) { total++; if (yes) wins++; }
            rows.Add(new(label, total == 0 ? "—" : ((double)wins / total).ToString("P1"), $"{wins} / {total}", note, group, heading));
        }
        var pace = new Measure();
        foreach (var g in games.Where(g => g.Moments.FightCoverage && g.Minutes > 0))
            pace.Add(g.Moments.Fights.Count * 10, g.Minutes!.Value);
        Show(combat, "Fights per 10 min", pace, "0.00", "min", "Kill clusters with at least three identified participants per team. Only games with complete death coverage.");
        heading = "Fight win rate by team gold difference at the start";
        foreach (int sign in new[] { 1, -1 })
        foreach (int threshold in new[] { 2000, 5000 })
            Rate(combat, $"Fight win % · {(sign > 0 ? "ahead" : "behind")} ≥{threshold / 1000}k",
                fights.Where(f => f.Won.HasValue && f.Lead * sign >= threshold).Select(f => f.Won!.Value),
                "More kills wins. Tied and unresolved fights excluded. The 2k group includes 5k. Fight start is 8s before the first kill." + prior);
        heading = "Fight pace, spending and voice";
        Mean(combat, "Unspent gold gap · 15s before fight", fights.Select(f => f.UnspentGap), signed, "fights",
            "Total lead minus spent lead. Positive means we held more unspent gold than the enemy. Uses the last common reading for all ten players up to 65s before the cutoff.");
        heading = "The 90 seconds after a fight";
        foreach (bool won in new[] { true, false })
        {
            string label = won ? "wins" : "losses";
            Mean(combat, "Gold swing · 90s after " + label, fights.Where(f => f.Won == won).Select(f => f.Swing), signed, "fights",
                "Change in team lead from the last fight kill to 90s later. Estimated between recorded frames. Incomplete windows excluded.");
            MeanVoice(won, label);
        }
        void MeanVoice(bool won, string label)
        {
            var voice = Measure.Pool(games.Select(g => won ? g.Voice?.AfterWin : g.Voice?.AfterLoss));
            Show(combat, "Comms density · 90s after " + label, voice, "P1", "s", "Share of the 90s after the last kill with any timed speech. Requires aligned audio and a decided recorded fight. Overlap counts once.");
        }
        heading = "Fight pace, spending and voice";
        Show(combat, "Overlapping comms", Measure.Pool(games.Select(g => g.Voice?.Overlap)), "P1", "s",
            "Share of timed speech flagged as overlapping or covered by multiple distinct speakers. Includes all recorded voices. Sample is speaking seconds.");
        heading = "Change in team gold lead per minute";
        const string paceHelp = "Change in gold lead per minute, weighted by time. Intervals use their starting lead. Positive means gaining ground, negative means losing ground.";
        Show(economy, "Gold/min · ahead ≥2k", Measure.Pool(games.Select(g => g.Moments.Ahead)), signed, "min", paceHelp);
        Show(economy, "Gold/min · behind ≥2k", Measure.Pool(games.Select(g => g.Moments.Behind)), signed, "min", paceHelp);
        var control = games.SelectMany(g => g.Moments.Control).ToList();
        foreach (bool epic in new[] { false, true })
        {
            heading = epic ? "Epic monster control" : "Objective control including towers and inhibitors";
            foreach (var (band, name) in new[] { (1, "ahead ≥2k"), (0, "within 2k"), (-1, "behind ≥2k") })
                Rate(economy, (epic ? "Epics" : "All objectives") + " · " + name,
                    control.Where(o => o.Band == band && (!epic || o.Epic)).Select(o => o.Taken),
                    "Our captures / both teams' captures with known ownership. " + (epic ? "Epic monsters only." : "Epic monsters, towers and inhibitors.") +
                    " Each grub counts separately. Within 2k excludes exactly ±2,000." + prior);
        }
    }
}
