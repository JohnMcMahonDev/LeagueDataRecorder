using System.Text.Json;
using static League_Data_Recorder.MatchGoldHistory;

namespace League_Data_Recorder;

// Only additive quantities are stored here. Filters pool numerators and denominators,
// so a game with one fight never has the weight of a game with ten.
internal sealed class TeamMoments
{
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

internal sealed record TeamMetric(string Name, string Value, string Sample, string Definition);
internal static partial class TeamMetrics
{
    private static IEnumerable<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : [];
    private static JsonDocument? Optional(string path)
    {
        try { return File.Exists(path) ? JsonDocument.Parse(File.ReadAllBytes(path)) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
    private static string Text(JsonElement e, string key) => Get(e, key).ToString().Trim();
    private static int Id(JsonElement e, string key) => int.TryParse(Text(e, key), out int value) ? value : 0;
    private static double? Time(JsonElement e, string key) => Get(e, key) is { ValueKind: JsonValueKind.Number } time &&
        time.TryGetDouble(out var value) && double.IsFinite(value) && value >= 0 ? value : null;

    internal static void Populate(string path, JsonElement post, JsonElement live, List<AnalysisTeamGame> games)
    {
        if (games.Count != 2 || !games.Select(g => g.TeamId).Order().SequenceEqual([100, 200])) return;
        using var detailsDoc = Optional(MatchTimelineStore.DetailsPath(path));
        using var historyDoc = Optional(MatchTimelineStore.TimelinePath(path));
        var details = detailsDoc?.RootElement ?? default;
        var history = Unwrap(historyDoc?.RootElement ?? Get(post, "timeline"));
        var frames = Items(history.ValueKind == JsonValueKind.Array ? history : Get(history, "frames")).ToArray();
        var gold = MatchGoldHistory.Build(history, details, post, 0, 100);
        if (gold.Samples.Count == 0) gold = MatchGoldHistory.Build(Get(post, "timeline"), details, post, 0, 100);
        if (gold.Samples.Count == 0) gold = VideoGoldTimeline.Build(live, 0, 100);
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
            var helpers = Items(assists).Select(lookup).OfType<AnalysisPlayerGame>()
                .Where(p => p.Game != victim.Game && p != killer).Distinct().ToArray();
            bool? solo = killer is null ? null : assists.ValueKind == JsonValueKind.Array ?
                assists.GetArrayLength() == 0 : timeline ? true : null;
            return new(time, victim, killer, helpers, solo, assists.ValueKind == JsonValueKind.Array ? assists.GetArrayLength() : 0);
        }
        var objectives = ObjectivePreparation.Captures(live, post, history).Where(o => o.Kind != "nexus").ToList();
        foreach (var e in liveEvents.Where(e => Text(e, "EventName") == "ChampionKill"))
        {
            if (Time(e, "EventTime") is not double time || Resolve(Text(e, "VictimName")) is not { } victim) continue;
            var killer = Resolve(Text(e, "KillerName"));
            var assists = Get(e, "Assisters");
            deaths.Add(Kill(time, victim, killer, assists, a => Resolve(a.ToString().Trim()), false));
        }
        foreach (var e in frames.SelectMany(f => Items(Get(f, "events"))))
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
                    var helpers = kill.Assists.Union(liveKill.Assists).ToArray();
                    deaths[index] = kill with { Killer = kill.Killer ?? liveKill.Killer, Assists = helpers,
                        AssistCount = Math.Max(kill.AssistCount, liveKill.AssistCount),
                        Solo = helpers.Length > 0 || liveKill.Solo == false ? false : kill.Solo ?? liveKill.Solo };
                }
            }
            if (Text(e, "type") != "BUILDING_KILL" || Id(e, "teamId") is not (100 or 200)) continue;
            string kind = Text(e, "buildingType") switch { "TOWER_BUILDING" => "tower", "INHIBITOR_BUILDING" => "inhibitor", _ => "" };
            int owner = 300 - Id(e, "teamId");
            if (kind.Length == 0) continue;
            int previous = objectives.FindIndex(o => o.Kind == kind && (o.TeamId is null || o.TeamId == owner) && Math.Abs(o.GameTime - time) < 2);
            if (previous >= 0)
            {
                if (!objectives[previous].TeamId.HasValue)
                    objectives[previous] = objectives[previous] with { TeamId = owner };
                continue;
            }
            objectives.Add(new("building|" + ms, time, time, kind, kind, "unknown", owner, "", Text(e, "laneType")));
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
        bool deathsKnown = people.All(p => p.Deaths.HasValue ? p.Deaths == deaths.Count(d => d.Victim == p) : complete);
        bool killsKnown = deathsKnown && games.All(g => g.Players.Any(p => p.Kills is null) ? complete :
            g.Players.Sum(p => p.Kills) == deaths.Count(d => d.KillerTeam == g.TeamId));
        var fights = new List<CommsFightWindow>();
        try { fights = CommsAnalysis.FindRecordedFights(live, post); }
        catch (InvalidDataException) { /* A saved roster is required. */ }
        var captures = new List<VideoObjectiveTakenCue>();
        foreach (var o in objectives.OrderBy(o => o.GameTime))
        {
            if (o.Kind == "grubs" && captures.Any(c => c.Kind == "grubs" && c.TeamId == o.TeamId && o.GameTime - c.GameTime <= 120)) continue;
            captures.Add(o);
        }
        var tower = captures.FirstOrDefault(c => c.Kind == "tower");
        var epics = captures.Where(c => c.Kind is not ("tower" or "inhibitor")).ToArray();
        var at15 = gold.Samples.Where(s => Math.Abs(s.GameTime - 900) <= 2).MinBy(s => Math.Abs(s.GameTime - 900));
        foreach (var game in games)
        {
            int own = game.TeamId, enemy = 300 - own, sign = own == 100 ? 1 : -1;
            var stats = game.Moments;
            stats.Gold15 = sign * at15?.Advantage;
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
                if (stats.FirstTower == (side == own))
                    stats.GoldBeforeFirstTower = sign * gold.Samples.LastOrDefault(s => s.GameTime < tower.GameTime && tower.GameTime - s.GameTime <= 75)?.Advantage;
            }
            var isolated = killsKnown ? deaths.Where(d => d.Victim.Game == game && d.KillerTeam == enemy &&
                d.Time != 900 && !deaths.Any(other => (other.Victim.Game == game || other.KillerTeam == own) &&
                    SameFight(d, other)) && !HasNearbyAlly(d, frames)).ToArray() : [];
            var picks = isolated.Where(d => d.Time > 900).ToArray();
            foreach (var player in game.Players)
            {
                var lost = deaths.Where(d => d.Victim == player).ToArray();
                if (player.Deaths.HasValue ? lost.Length != player.Deaths : !complete) continue;
                if (lost.All(d => d.Solo.HasValue || d.KillerTeam is null && killsKnown))
                    player.SoloDeaths = lost.Count(d => d.Solo == true);
                if (killsKnown)
                {
                    var early = isolated.Where(d => d.Victim == player && d.Time < 900).Select(IsGank).ToArray();
                    player.GankDeaths = early.Any(value => value is null) ? null : early.Count(value => value == true);
                    player.Picks = picks.Count(d => d.Victim == player);
                }
            }
            foreach (var baron in captures.Where(c => c.TeamId == own && c.Kind == "baron"))
            {
                var start = GoldAt(gold, baron.GameTime);
                var end = GoldAt(gold, baron.GameTime + 180);
                if (start is null || end is null || game.Minutes * 60 < baron.GameTime + 180) continue;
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
                if (allied.Any(c => c.GameTime >= lastKill && c.GameTime <= lastKill + 60)) stats.Converted++;
            }
            foreach (var lost in captures.Where(c => c.TeamId == enemy))
            {
                if (!KnownAround(lost.GameTime - 60, lost.GameTime + 60)) continue;
                bool trade = allied.Any(c => Math.Abs(c.GameTime - lost.GameTime) <= 60);
                if (lost.GameTime >= 900)
                {
                    stats.EnemyAfter15++;
                    if (trade) stats.Trades++;
                }
                if (lost.GameTime < 900 || !killsKnown) continue;
                stats.EnemyObjectives++;
                if (!trade && !deaths.Any(d => d.KillerTeam == own && Math.Abs(d.Time - lost.GameTime) <= 60)) stats.Unanswered++;
            }
        }
    }

    private static VideoGoldCue? GoldAt(VideoGoldTimeline gold, double seconds)
    {
        var a = gold.Samples.LastOrDefault(s => s.GameTime <= seconds);
        var b = gold.Samples.FirstOrDefault(s => s.GameTime >= seconds);
        if (a == null || b == null || b.GameTime - a.GameTime > gold.MaxSampleGapSeconds) return null;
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
        void Rate(string label, int n, int d, string note) =>
            rows.Add(new(label, d > 0 ? ((double)n / d).ToString("P1") : "—", $"{n} / {d}", note));
        void Mean(string label, double n, int d, string note, string format = "N0") =>
            rows.Add(new(label, d > 0 ? (n / d).ToString(format) : "—", d.ToString(), note));
        foreach (int sign in new[] { 1, -1 })
        foreach (int threshold in new[] { 2000, 5000 })
        {
            var pool = games.Where(g => g.Won.HasValue && sign * g.Moments.Gold15 >= threshold).ToList();
            Rate($"Win rate · {(sign > 0 ? "ahead" : "behind")} ≥{threshold / 1000}k at 15", pool.Count(g => g.Won == true), pool.Count,
                "Wins / games meeting the threshold at 15:00 (±2s). The 2k group includes 5k games.");
        }
        Rate("Won fights → objective", m.Sum(x => x.Converted), m.Sum(x => x.FightWins), "A tower, inhibitor or epic taken within 60s after the last kill of a won fight (3+ participants per side).");
        Mean("Picks before objectives", m.Sum(x => x.PicksBefore), m.Sum(x => x.ObjectiveWindows), "Isolated deaths after 15:00 without a return kill, 30–60s before either side takes an epic. Per capture from 15:30. Grubs count once per camp.", "0.00");
        Mean("Baron · gold swing", m.Sum(x => x.BaronSwing), m.Sum(x => x.BaronWindows), "Change in team gold lead over the 180s after taking Baron. Incomplete windows excluded.", "+#,0;-#,0;0");
        Rate("Cross-map trades · 15+", m.Sum(x => x.Trades), m.Sum(x => x.EnemyAfter15), "Enemy objectives at 15:00 or later with an allied tower, inhibitor or epic within ±60s. Timing proxy, map location unverified.");
        Rate("Given for free · 15+", m.Sum(x => x.Unanswered), m.Sum(x => x.EnemyObjectives), "Enemy towers, inhibitors and epics from 15:00 with no allied objective or champion kill within ±60s.");
        Rate("First tower", m.Count(x => x.FirstTower == true), m.Count(x => x.FirstTower.HasValue), "Games taking first tower / games with a known first tower result.");
        var first = m.Where(x => x.FirstTower == true && x.GoldBeforeFirstTower.HasValue).ToList();
        Rate("First tower while ahead", first.Count(x => x.GoldBeforeFirstTower > 0), first.Count, "Of first towers taken, share with a positive lead at the last sample before the tower (up to 75s earlier).");
        Mean("Gold lead before first tower", first.Sum(x => x.GoldBeforeFirstTower!.Value), first.Count, "Average team gold difference immediately before our first towers, using the last available sample.", "+#,0;-#,0;0");
        return rows;
    }
}
