using System.Text.Json;
using static League_Data_Recorder.MatchGoldHistory;

namespace League_Data_Recorder;

// Only additive quantities are stored here. Filters pool numerators and denominators,
// so a game with one fight never has the weight of a game with ten.
internal sealed class TeamMoments
{
    public List<CoachingMoment> Examples { get; set; } = [];
    public List<FightResult> Fights { get; set; } = [];
    public List<ObjectiveResult> Control { get; set; } = [];
    public bool FightCoverage { get; set; }
    public Measure Ahead { get; set; } = new();
    public Measure Behind { get; set; } = new();
    public double? Gold10 { get; set; }
    public double? Gold15 { get; set; }
    public bool? FirstTower { get; set; }
    public double? GoldBeforeFirstTower { get; set; }
    public int FightWins { get; set; }
    public int Converted { get; set; }
    public int ObjectiveWindows { get; set; }
    public int PicksBefore { get; set; }
    public int BaronWindows { get; set; }
    public double BaronSwing { get; set; }
    public int EnemyAfter15 { get; set; }
    public int Trades { get; set; }
    public int EnemyObjectives { get; set; }
    public int Unanswered { get; set; }
}

internal sealed record TeamMetric(string Name, string Value, string Sample, string Definition, string Section = "Overview", string Group = "");
internal static partial class TeamMetrics
{
    private static IEnumerable<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : [];
    private static string Text(JsonElement e, string key) => Get(e, key).ToString().Trim();
    private static int Id(JsonElement e, string key) => int.TryParse(Text(e, key), out int value) ? value : 0;
    private static double? Time(JsonElement e, string key) => Get(e, key) is { ValueKind: JsonValueKind.Number } time &&
        time.TryGetDouble(out var value) && double.IsFinite(value) && value >= 0 ? value : null;

    internal static void Populate(JsonElement post, JsonElement live, JsonElement details, JsonElement timeline, List<AnalysisTeamGame> games)
    {
        foreach (var game in games)
        {
            if (game.PartialStats || game.Players.Count != 5 || game.Players.Any(p => !p.Gold.HasValue)) continue;
            var total = game.Players.Sum(p => p.Gold);
            if (total > 0)
                foreach (var p in game.Players) p.Moments.ShareEnd = p.Gold / total;
        }
        if (games.Count != 2 || !games.Select(g => g.TeamId).Order().SequenceEqual([100, 200])) return;
        var history = Unwrap(timeline.ValueKind == JsonValueKind.Undefined ? Get(post, "timeline") : timeline);
        static JsonElement[] Frames(JsonElement source) =>
            Items(source.ValueKind == JsonValueKind.Array ? source : Get(source, "frames")).ToArray();
        var frames = Frames(history);
        var embedded = timeline.ValueKind == JsonValueKind.Undefined ? [] : Frames(Unwrap(Get(post, "timeline")));
        if (frames.Length == 0 && embedded.Length > 0)
        {
            frames = embedded;
            embedded = [];
            history = Unwrap(Get(post, "timeline"));
        }
        var timelineGold = MatchGoldHistory.Build(history, details, post, 0, 100);
        var inlineGold = new Lazy<VideoGoldTimeline>(() => timeline.ValueKind == JsonValueKind.Undefined ? timelineGold :
            MatchGoldHistory.Build(Get(post, "timeline"), details, post, 0, 100));
        var liveGold = new Lazy<VideoGoldTimeline>(() => VideoGoldTimeline.Build(live, 0, 100));
        var bestMatch = timelineGold.Samples.Count > 0 ? timelineGold : inlineGold.Value;
        var gold = HasLiveGold(live) || bestMatch.Samples.Count == 0 ? SelectHistory(bestMatch, liveGold.Value) : bestMatch;
        double? MinuteGold(double seconds)
        {
            double? At(VideoGoldTimeline source) => source.Samples
                .Where(s => Math.Abs(s.GameTime - seconds) <= 2)
                .MinBy(s => Math.Abs(s.GameTime - seconds))?.Advantage;
            return At(timelineGold) ?? At(inlineGold.Value) ?? At(liveGold.Value);
        }
        var liveEvents = Items(Get(live, "events")).DistinctBy(e => Text(e, "EventID") is { Length: > 0 } id ? id : e.GetRawText()).ToArray();
        var people = games.SelectMany(g => g.Players).ToArray();
        AnalysisPlayerGame? Resolve(string name)
        {
            if (name.Length == 0) return null;
            var exact = people.Where(p => p.Account.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (exact.Length == 1) return exact[0];
            var matches = people.Where(p => p.Account.Split('#')[0].Equals(name.Split('#')[0], StringComparison.OrdinalIgnoreCase)).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
        AnalysisPlayerGame? Participant(int id) => id > 0 && people.Count(p => p.ParticipantId == id) == 1
            ? people.First(p => p.ParticipantId == id) : null;
        var deaths = new List<Death>();
        Death Kill(double time, AnalysisPlayerGame victim, AnalysisPlayerGame? killer,
            JsonElement assists, Func<JsonElement, AnalysisPlayerGame?> lookup, bool timeline)
        {
            if (killer?.Game == victim.Game) killer = null;
            var listed = Items(assists).DistinctBy(a => a.ToString(), StringComparer.OrdinalIgnoreCase).Select(lookup).ToArray();
            var helpers = listed.OfType<AnalysisPlayerGame>()
                .Where(p => p.Game != victim.Game && p != killer).Distinct().ToArray();
            int assistCount = helpers.Length + listed.Count(p => p == null);
            bool? solo = killer is null ? null : assists.ValueKind == JsonValueKind.Array ?
                assistCount == 0 : timeline ? true : null;
            return new(time, victim, killer, helpers, solo, assistCount);
        }
        var objectives = ObjectiveCaptures.Merge(live, post, history).Where(o => o.Kind != "nexus").ToList();
        foreach (var e in liveEvents.Where(e => Text(e, "EventName") == "ChampionKill"))
        {
            if (Time(e, "EventTime") is not double time || Resolve(Text(e, "VictimName")) is not { } victim) continue;
            var killer = Resolve(Text(e, "KillerName"));
            var assists = Get(e, "Assisters");
            deaths.Add(Kill(time, victim, killer, assists, a => Resolve(a.ToString().Trim()), false) with { Position = Location(e) });
        }
        // Also use the embedded feed when a separate match file lacks a kill
        // or coordinates. Merge by victim and event time, preferring match IDs.
        foreach (var e in embedded.Concat(frames).SelectMany(f => Items(Get(f, "events"))))
        {
            if (Time(e, "timestamp") is not double ms) continue;
            double time = ms / 1000;
            if (Text(e, "type") == "CHAMPION_KILL" && Participant(Id(e, "victimId")) is { } victim)
            {
                var killer = Participant(Id(e, "killerId"));
                var kill = Kill(time, victim, killer, Get(e, "assistingParticipantIds"),
                    a => int.TryParse(a.ToString(), out int id) ? Participant(id) : null, true);
                int index = deaths.FindIndex(d => d.Victim == victim && Math.Abs(d.Time - time) <= 3);
                kill = kill with { Position = Location(e) };
                if (index < 0) deaths.Add(kill);
                else
                {
                    // Keep participant IDs, location and any assisters only seen in live data.
                    var liveKill = deaths[index];
                    var credited = kill.Killer ?? liveKill.Killer;
                    var helpers = kill.Assists.Union(liveKill.Assists).Where(p => p != credited).ToArray();
                    deaths[index] = kill with { Killer = credited, Assists = helpers,
                        Position = kill.Position ?? liveKill.Position,
                        AssistCount = Math.Max(kill.AssistCount, liveKill.AssistCount),
                        Solo = helpers.Length > 0 || liveKill.Solo == false ? false : kill.Solo ?? liveKill.Solo };
                }
            }

        }
        bool started = liveEvents.Any(e => Text(e, "EventName") == "GameStart");
        double? finalFrame = Time(Get(live, "gameInfo"), "duration");
        double? covered = started ? liveEvents.Any(e => Text(e, "EventName") == "GameEnd") ? double.MaxValue :
            Math.Max(finalFrame ?? 0, liveEvents.Select(e => Time(e, "EventTime") ?? 0).DefaultIfEmpty().Max()) : null;
        if (frames.Length >= 2 && Time(frames[0], "timestamp") <= 90000 &&
            frames.Any(f => Get(f, "events").ValueKind == JsonValueKind.Array) &&
            Time(frames[^1], "timestamp") is double lastTime)
            covered = Math.Max(covered ?? 0, lastTime / 1000);
        bool complete = covered == double.MaxValue || games[0].Minutes > 0 && covered >= games[0].Minutes * 60 - 5;
        ObjectiveCaptures.ApplyTallies(games, post, details, objectives, complete);
        bool deathsKnown = people.All(p => p.Deaths.HasValue ? p.Deaths == deaths.Count(d => d.Victim == p) : complete);
        bool killsKnown = deathsKnown && games.All(g => g.Players.Any(p => p.Kills is null) ? complete :
            g.Players.Sum(p => p.Kills) == deaths.Count(d => d.KillerTeam == g.TeamId));
        var fights = CommsAnalysis.MatchFights(deaths.Select(d => (d.Time, d.Victim, d.Killer, d.Assists)));
        if (!deathsKnown)
        {
            try
            {
                var liveFights = CommsAnalysis.FindRecordedFights(live, post);
                if (liveFights.Count > fights.Count) fights = liveFights;
            }
            catch (InvalidDataException) { }
        }
        if (killsKnown || covered >= 900 && deaths.Any(d => d.Time < 900 && d.Killer != null))
            MeasureVisits(people, deaths, frames.Concat(embedded), live, Resolve);
        var wallets = ReadGold(people, frames, live, Resolve, post);
        var captures = new List<VideoObjectiveTakenCue>();
        foreach (var o in objectives.OrderBy(o => o.GameTime))
        {
            if (o.Kind == "grubs" && captures.Any(c => c.Kind == "grubs" && c.TeamId == o.TeamId && o.GameTime - c.GameTime <= 120)) continue;
            captures.Add(o);
        }
        var tower = captures.FirstOrDefault(c => c.Kind == "tower");
        var epics = captures.Where(c => c.Kind is not ("tower" or "inhibitor")).ToArray();
        double? at10 = MinuteGold(600), at15 = MinuteGold(900);
        foreach (var game in games)
        {
            int own = game.TeamId, enemy = 300 - own, sign = own == 100 ? 1 : -1;
            var stats = game.Moments;
            stats.Gold10 = sign * at10;
            stats.Gold15 = sign * at15;
            MeasureGame(game, games.Single(g => g != game), gold, wallets, fights, deaths, objectives,
                deathsKnown && (complete || people.All(p => p.Deaths.HasValue)));
            var postSide = Items(Get(post, "teams")).FirstOrDefault(t => Id(t, "teamId") == own);
            var detailSide = Items(Get(Unwrap(details), "teams")).FirstOrDefault(t => Id(t, "teamId") == own);
            foreach (var flag in new[] { Get(Get(Get(detailSide, "objectives"), "tower"), "first"), Get(detailSide, "firstTower"),
                Get(Get(postSide, "stats"), "firstTower"), Get(Get(postSide, "stats"), "FIRST_TOWER") })
            {
                if (flag.ToString().ToLowerInvariant() is "true" or "1") { stats.FirstTower = true; break; }
                if (flag.ToString().ToLowerInvariant() is "false" or "0") { stats.FirstTower = false; break; }
            }
            if (tower?.TeamId is int side && (complete || covered >= tower.GameTime))
            {
                stats.FirstTower ??= side == own;
                stats.Examples.Add(new("tower", tower.GameTime, side == own ? 1 : 0));
                if (stats.FirstTower == (side == own))
                    stats.GoldBeforeFirstTower = sign * gold.Samples.LastOrDefault(s => s.GameTime < tower.GameTime && tower.GameTime - s.GameTime <= 75)?.Advantage;
            }
            var picks = killsKnown ? deaths.Where(d => d.Victim.Game == game && d.KillerTeam == enemy &&
                d.Time > 900 && !deaths.Any(other => (other.Victim.Game == game || other.KillerTeam == own) &&
                    SameFight(d, other)) && !ConflictingPositions(d, frames)).ToArray() : [];

            // An incomplete assist list must not look like low map involvement.
            // Reconcile the timeline with the scorecard before splitting at 15:00.
            var teamKills = killsKnown && game.Players.Count == 5 && game.Players.All(p => p.Kills.HasValue)
                ? deaths.Where(d => d.KillerTeam == own).ToArray() : [];
            var lateKills = teamKills.Where(d => d.Time >= 900).ToArray();
            foreach (var player in game.Players)
            {
                if (lateKills.Length > 0 && player.Kills == teamKills.Count(d => d.Killer == player) &&
                    player.Assists == teamKills.Count(d => d.Assists.Contains(player)))
                    player.Moments.KillParticipationAfter15 =
                        (double)lateKills.Count(d => d.Killer == player || d.Assists.Contains(player)) / lateKills.Length;
                var lost = deaths.Where(d => d.Victim == player).ToArray();
                foreach (var d in lost)
                {
                    player.Moments.Examples.Add(new("deaths", d.Time));
                    if (d.Solo == true) player.Moments.Examples.Add(new("solo", d.Time));
                }
                foreach (var d in picks.Where(d => d.Victim == player))
                    player.Moments.Examples.Add(new("picked", d.Time));
                foreach (var d in teamKills)
                {
                    bool joined = d.Killer == player || d.Assists.Contains(player);
                    player.Moments.Examples.Add(new("kp", d.Time, joined ? 1 : 0));
                    if (d.Time >= 900) player.Moments.Examples.Add(new("lateKp", d.Time, joined ? 1 : 0));
                }
                if (player.Deaths.HasValue ? lost.Length != player.Deaths : !complete) continue;
                if (lost.All(d => d.Solo.HasValue || d.KillerTeam is null && killsKnown))
                    player.SoloDeaths = lost.Count(d => d.Solo == true);
                if (killsKnown) player.Picks = picks.Count(d => d.Victim == player);
            }
            foreach (var baron in captures.Where(c => c.TeamId == own && c.Kind == "baron"))
            {
                var start = GoldAt(gold, baron.GameTime);
                var end = GoldAt(gold, baron.GameTime + 180);
                if (start is null || end is null || game.Minutes * 60 < baron.GameTime + 180) continue;
                stats.Examples.Add(new("baron", baron.GameTime, sign * (end.Advantage - start.Advantage)));
                stats.BaronWindows++;
                stats.BaronSwing += sign * (end.Advantage - start.Advantage);
            }
            if (killsKnown)
            {
                double last = -1000;
                foreach (var objective in epics)
                {
                    if (objective.Kind == "grubs" && objective.GameTime - last <= 120) continue;
                    if (objective.Kind == "grubs") last = objective.GameTime;
                    if (objective.GameTime < 930) continue; // No possible post-15 pick at least 30s before this capture.
                    foreach (var d in picks.Where(d => objective.GameTime - d.Time is >= 30 and <= 60))
                        stats.Examples.Add(new("picks", d.Time));
                    stats.ObjectiveWindows++;
                    stats.PicksBefore += picks.Count(d => objective.GameTime - d.Time is >= 30 and <= 60);
                }
            }
            bool KnownAround(double start, double end) => (complete || covered >= end) && !captures.Any(o => !o.TeamId.HasValue && o.GameTime >= start && o.GameTime <= end);
            var allied = captures.Where(c => c.TeamId == own).ToArray();
            foreach (var f in fights.Where(f => f.UnresolvedKills == 0 && f.KillsByTeam.GetValueOrDefault(own) > f.KillsByTeam.GetValueOrDefault(enemy)))
            {
                double lastKill = f.End - 6;
                if (!KnownAround(lastKill, lastKill + 60)) continue;
                stats.FightWins++;
                bool converted = allied.Any(c => c.GameTime >= lastKill && c.GameTime <= lastKill + 60);
                stats.Examples.Add(new("convert", f.Start, converted ? 1 : 0));
                if (converted) stats.Converted++;
            }
            foreach (var lost in captures.Where(c => c.TeamId == enemy))
            {
                if (!KnownAround(lost.GameTime - 60, lost.GameTime + 60)) continue;
                bool trade = allied.Any(c => Math.Abs(c.GameTime - lost.GameTime) <= 60);
                if (lost.GameTime >= 900)
                {
                    stats.Examples.Add(new("trade", lost.GameTime, trade ? 1 : 0));
                    stats.EnemyAfter15++;
                    if (trade) stats.Trades++;
                }
                if (lost.GameTime < 900 || !killsKnown) continue;
                stats.EnemyObjectives++;
                bool free = !trade && !deaths.Any(d => d.KillerTeam == own && Math.Abs(d.Time - lost.GameTime) <= 60);
                stats.Examples.Add(new("free", lost.GameTime, free ? 1 : 0));
                if (free) stats.Unanswered++;
            }
        }
    }

    private static VideoGoldCue? GoldAt(VideoGoldTimeline gold, double seconds)
    {
        var a = gold.Samples.LastOrDefault(s => s.GameTime <= seconds);
        var b = gold.Samples.FirstOrDefault(s => s.GameTime >= seconds);
        if (a == null || b == null || b.GameTime - a.GameTime > Math.Min(75, gold.MaxSampleGapSeconds)) return null;
        if (a.GameTime == b.GameTime) return a;
        double t = (seconds - a.GameTime) / (b.GameTime - a.GameTime);
        return new(seconds, seconds, a.Advantage + (b.Advantage - a.Advantage) * t,
            a.AllyGold + (b.AllyGold - a.AllyGold) * t, a.EnemyGold + (b.EnemyGold - a.EnemyGold) * t);
    }

    internal static List<TeamMetric> Summarize(IEnumerable<AnalysisTeamGame> source)
    {
        var games = source.ToList();
        var m = games.Select(g => g.Moments).ToList();
        var rows = new List<TeamMetric>();
        string group = "Win rate by team gold difference at 15:00";
        void Rate(string label, int n, int d, string note) =>
            rows.Add(new(label, d > 0 ? ((double)n / d).ToString("P1") : "—", $"{n} / {d}", note, Group: group));
        void Mean(string label, double n, int d, string note, string format = "N0") =>
            rows.Add(new(label, d > 0 ? (n / d).ToString(format) : "—", d.ToString(), note, Group: group));
        foreach (int sign in new[] { 1, -1 })
        foreach (int threshold in new[] { 2000, 5000 })
        {
            var pool = games.Where(g => g.Won.HasValue && sign * g.Moments.Gold15 >= threshold).ToList();
            Rate($"Win rate · {(sign > 0 ? "ahead" : "behind")} ≥{threshold / 1000}k at 15", pool.Count(g => g.Won == true), pool.Count,
                "Wins / games meeting the threshold at 15:00 (±2s). The 2k group includes 5k games.");
        }
        group = "Fights and objectives";
        Rate("Won fights → objective", m.Sum(x => x.Converted), m.Sum(x => x.FightWins), "A tower, inhibitor or epic taken within 60s after the last kill of a won fight (3+ participants per side).");
        Mean("Picks before objectives", m.Sum(x => x.PicksBefore), m.Sum(x => x.ObjectiveWindows), "Isolated deaths after 15:00 without a return kill, 30–60s before either side takes an epic. Per capture from 15:30. Grubs count once per camp.", "0.00");
        Mean("Baron · gold swing", m.Sum(x => x.BaronSwing), m.Sum(x => x.BaronWindows), "Change in team gold lead over the 180s after taking Baron. Incomplete windows excluded.", "+#,0;-#,0;0");
        Rate("Cross-map trades · 15+", m.Sum(x => x.Trades), m.Sum(x => x.EnemyAfter15), "Enemy objectives at 15:00 or later with an allied tower, inhibitor or epic within ±60s. Timing proxy, map location unverified.");
        group = "Unanswered objectives and first tower";
        Rate("Given for free · 15+", m.Sum(x => x.Unanswered), m.Sum(x => x.EnemyObjectives), "Enemy towers, inhibitors and epics from 15:00 with no allied objective or champion kill within ±60s.");
        Rate("First tower", m.Count(x => x.FirstTower == true), m.Count(x => x.FirstTower.HasValue), "Games taking first tower / games with a known first tower result.");
        var first = m.Where(x => x.FirstTower == true && x.GoldBeforeFirstTower.HasValue).ToList();
        Rate("First tower while ahead", first.Count(x => x.GoldBeforeFirstTower > 0), first.Count, "Of first towers taken, share with a positive lead at the last sample before the tower (up to 75s earlier).");
        Mean("Gold lead before first tower", first.Sum(x => x.GoldBeforeFirstTower!.Value), first.Count, "Average team gold difference immediately before our first towers, using the last available sample.", "+#,0;-#,0;0");
        AddContext(rows, games);
        return rows;
    }

    internal const string GankRule = "Before 15:00, kills and assists in another lane, plus river for junglers. ADC and support share bot. Uses kill position, then nearby snapshots, then matching lane participants on both sides. Includes trades and multiple visitors. Incomplete data can undercount visits.";
    internal const string PickRule = "After 15:00, an isolated death to an enemy champion. No other allied death or allied kill in the same fight.";
    internal const string FightRule = "Checks kills and assists up to 12 seconds before and after each death. Positions help separate simultaneous fights when available. Unrecorded participation can be missed.";

    private sealed record Death(double Time, AnalysisPlayerGame Victim, AnalysisPlayerGame? Killer,
        AnalysisPlayerGame[] Assists, bool? Solo, int AssistCount, (int X, int Y)? Position = null)
    {
        internal int? KillerTeam => Killer?.Game.TeamId;
        internal IEnumerable<AnalysisPlayerGame> Attackers => Killer is null ? Assists : Assists.Prepend(Killer);
    }

    // Use the same interval between kills as the comms fight timeline. A player's own
    // kill/assist always links the events, even if the damage came from across the map.
    private static bool SameFight(Death a, Death b)
    {
        if (ReferenceEquals(a, b) || Math.Abs(a.Time - b.Time) > 12) return false;
        if (a.Attackers.Contains(b.Victim) || b.Attackers.Contains(a.Victim) ||
            a.Attackers.Intersect(b.Attackers).Any()) return true;
        if (a.Position is not { } p || b.Position is not { } q) return true;
        double dx = p.X - (double)q.X, dy = p.Y - (double)q.Y;
        return dx * dx + dy * dy <= 2500 * 2500;
    }

    // Minute-spaced snapshots usually say nothing about a fight. Only use an ally's
    // position if measured just before the kill, never extrapolate across a minute.
    private static bool ConflictingPositions(Death death, IEnumerable<JsonElement> frames)
    {
        if (death.Position is not { } at) return false;
        foreach (var frame in frames)
        {
            if (Time(frame, "timestamp") is not double ms || death.Time - ms / 1000 is < 0 or > 3) continue;
            var people = MatchGoldHistory.Get(frame, "participantFrames");
            var samples = people.ValueKind == JsonValueKind.Object
                ? people.EnumerateObject().Select(pair => pair.Value) : Items(people);
            foreach (var sample in samples)
            {
                int id = Id(sample, "participantId");
                var ally = death.Victim.Game.Players.FirstOrDefault(p => id > 0 && p.ParticipantId == id);
                if (ally is null || ally == death.Victim) continue;
                if (Location(sample) is not { } pos) continue;
                double dx = pos.X - (double)at.X, dy = pos.Y - (double)at.Y;
                if (dx * dx + dy * dy <= 1300 * 1300) return true;
            }
        }
        return false;
    }

    private static (int X, int Y)? Location(JsonElement e)
    {
        var p = Get(e, "position");
        if (p.ValueKind != JsonValueKind.Object) p = Get(e, "Position");
        if (p.ValueKind != JsonValueKind.Object) return null;
        int Coordinate(string key)
        {
            var field = Get(p, key);
            if (field.ValueKind == JsonValueKind.Undefined) field = Get(p, key.ToUpperInvariant());
            return double.TryParse(field.ToString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double value) && value is > 0 and <= 15000
                ? (int)Math.Round(value) : 0;
        }
        int x = Coordinate("x"), y = Coordinate("y");
        return x > 0 && y > 0 ? (x, y) : null;
    }

    // Conservative lane corridors on Summoner's Rift. Keep the river separate and exclude both bases.
    internal static string? KillLane(int x, int y)
    {
        if (x <= 0 || y <= 0 || x > 15000 || y > 15000) return null;
        if (x <= 2300 && y >= 3400 || y >= 12700 && x <= 11600) return "Top";
        if (y <= 2300 && x >= 3400 || x >= 12700 && y <= 11600) return "Bot";
        if (Math.Abs(x - y) <= 1250 && x + y is >= 6600 and <= 23400) return "Mid";
        if (x is > 2300 and < 12700 && y is > 2300 and < 12700 &&
            Math.Abs(x + y - 15000) <= 1550) return "River";
        if (x is > 2300 and < 12700 && y is > 2300 and < 12700 && Math.Abs(x - y) > 1700 &&
            Math.Abs(x + y - 15000) > 2200 && x + y is >= 7600 and <= 22400) return "Jungle";
        return null;
    }

    // Restrict location evidence to the last three seconds. A later point can show
    // a respawn and a typical minute-old frame can put a roamer back in lane.
    private static void MeasureVisits(AnalysisPlayerGame[] players, List<Death> deaths, IEnumerable<JsonElement> frames,
        JsonElement live, Func<string, AnalysisPlayerGame?> resolve)
    {
        static string Home(string role) => role is "Support" or "ADC" ? "Bot" : role;
        static bool Lane(string? place) => place is "Top" or "Mid" or "Bot";
        static bool Visitor(AnalysisPlayerGame p, string? place) =>
            p.Role == "Jungle" ? Lane(place) || place == "River" :
            Lane(Home(p.Role)) && Lane(place) && Home(p.Role) != place;

        var byId = players.Where(p => p.ParticipantId > 0).GroupBy(p => p.ParticipantId!.Value)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var positions = players.ToDictionary(p => p, _ => new List<(double Time, (int X, int Y) Point)>());
        void Add(JsonElement sample, double t, int fallbackId)
        {
            int id = Id(sample, "participantId");
            if (id == 0) id = fallbackId;
            if (byId.TryGetValue(id, out var p) && (Id(sample, "teamId") is 0 || Id(sample, "teamId") == p.Game.TeamId) &&
                Location(sample) is { } at) positions[p].Add((t, at));
        }
        foreach (var f in frames)
        {
            if (Time(f, "timestamp") is not double ms || ms >= 900000) continue;
            var group = Get(f, "participantFrames");
            if (group.ValueKind == JsonValueKind.Object)
                foreach (var item in group.EnumerateObject())
                    Add(item.Value, ms / 1000, int.TryParse(item.Name, out int id) ? id : 0);
            else foreach (var item in Items(group)) Add(item, ms / 1000, 0);
        }
        foreach (var row in Items(Get(live, "players")))
        {
            if (resolve(Text(row, "riotId")) is not { } p) continue;
            foreach (var point in Items(Get(row, "timeline")))
                if (Time(point, "time") is double t && t < 900 && Location(point) is { } at)
                    positions[p].Add((t, at));
        }
        (int X, int Y)? Recent(AnalysisPlayerGame p, double time) => positions[p]
            .Where(q => time - q.Time is >= 0 and <= 3).OrderByDescending(q => q.Time)
            .Select(q => ((int X, int Y)?)q.Point).FirstOrDefault();

        var known = players.Where(p => LaneMatchups.Roles.Contains(p.Role)).ToHashSet();
        var early = deaths.Where(d => d.Time < 900 && d.Killer != null).ToArray();
        // An unlocated kill need not erase a different, confirmed visit. Leave
        // unobserved zeroes blank only for players the missing evidence can affect.
        var uncertain = new HashSet<(AnalysisPlayerGame Player, string Key)>();
        foreach (var p in known)
        {
            var counts = p.Moments.Visits;
            counts["Made"] = 0;
            foreach (var lane in new[] { "Top", "Mid", "Bot", "River" })
                if (Visitor(p, lane)) counts["To" + lane] = 0;
            p.GankDeaths = 0;
            foreach (string role in LaneMatchups.Roles)
            {
                if (p.Role != "Jungle" && Home(p.Role) != Home(role)) counts["Ally" + role] = 0;
                // A victim may have swapped lanes or be roaming too.
                counts["Enemy" + role] = 0;
            }
        }
        foreach (var d in early)
        {
            var victim = d.Victim;
            var attackers = d.Attackers.Distinct().ToArray();
            var at = d.Position ?? Recent(victim, d.Time);
            string? place = at is { } point ? KillLane(point.X, point.Y) : null;
            if (at == null)
            {
                var nearby = attackers.Select(a => Recent(a, d.Time)).Where(q => q.HasValue)
                    .Select(q => KillLane(q!.Value.X, q.Value.Y)).Distinct().ToArray();
                if (nearby.Length == 1) place = nearby[0];
                // With no coordinates, require evidence from both sides of the lane.
                else if (nearby.Length == 0 && Lane(Home(victim.Role)) &&
                    attackers.Any(a => Home(a.Role) == Home(victim.Role))) place = Home(victim.Role);
                if (place == null)
                {
                    foreach (var p in attackers.Where(known.Contains))
                    {
                        foreach (string key in p.Moments.Visits.Keys.Where(k => k == "Made" || k.StartsWith("To")))
                            uncertain.Add((p, key));
                        uncertain.Add((victim, "Enemy" + p.Role));
                        foreach (var ally in attackers.Where(a => a != p)) uncertain.Add((ally, "Ally" + p.Role));
                    }
                    uncertain.Add((victim, "Deaths"));
                    continue;
                }
            }
            if (!Lane(place) && place != "River") continue;
            bool Local(AnalysisPlayerGame a)
            {
                if (at is not { } target || Recent(a, d.Time) is not { } source) return true;
                double dx = source.X - target.X, dy = source.Y - target.Y;
                return dx * dx + dy * dy <= 3500 * 3500;
            }
            var local = attackers.Where(a => known.Contains(a) && Local(a)).ToArray();
            var visitors = local.Where(a => Visitor(a, place)).ToArray();
            if (d.AssistCount > d.Assists.Length || d.Solo == null)
            {
                foreach (var possible in known.Where(a => a.Game != victim.Game && !attackers.Contains(a) && Visitor(a, place)))
                {
                    uncertain.Add((possible, "Made"));
                    uncertain.Add((possible, "To" + place));
                    uncertain.Add((victim, "Enemy" + possible.Role));
                    uncertain.Add((victim, "Deaths"));
                    foreach (var ally in local.Where(a => Home(a.Role) == place))
                        uncertain.Add((ally, "Ally" + possible.Role));
                }
            }
            if (visitors.Length == 0) continue;
            if (known.Contains(victim))
            {
                victim.GankDeaths++;
                victim.Moments.Examples.Add(new("visited", d.Time));
            }
            foreach (var visitor in visitors)
            {
                visitor.Moments.Examples.Add(new("visits", d.Time));
                visitor.Moments.Visits["Made"]++;
                visitor.Moments.Visits["To" + place]++;
                if (known.Contains(victim)) victim.Moments.Visits["Enemy" + visitor.Role]++;
                foreach (var resident in local.Where(a => Home(a.Role) == place))
                    resident.Moments.Visits["Ally" + visitor.Role]++;
            }
        }
        foreach (var (p, key) in uncertain)
        {
            if (key == "Deaths" && p.GankDeaths == 0) p.GankDeaths = null;
            else if (p.Moments.Visits.GetValueOrDefault(key) == 0) p.Moments.Visits[key] = null;
        }
    }
}
