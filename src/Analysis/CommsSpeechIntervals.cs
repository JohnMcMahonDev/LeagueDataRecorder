using System.Text.Json;

namespace League_Data_Recorder;

// Overlap speaker lists identify simultaneous activity, not which speaker said a word.
// Split recovered word time equally; preserve unresolved shares in the overlap bucket.
internal static class CommsSpeechIntervals
{
    internal static bool IsTimedWord(WordResult w) => w is not null && !string.IsNullOrWhiteSpace(w.Word) &&
        w.SpeakerSource != "asr_gap" && double.IsFinite(w.Start) && double.IsFinite(w.End) && w.Start >= 0 && w.End > w.Start;

    internal static string AssignedRole(string? speaker, IReadOnlyDictionary<string, string>? roles)
    {
        string assigned = speaker is not null && roles is not null && roles.TryGetValue(speaker, out var role) ? role : "";
        return assigned.EndsWith('?') ? "unknown" : VideoCommsTimeline.NormalizeRole(assigned);
    }

    internal static IEnumerable<(string Role, double Weight)> Allocate(WordResult word, IReadOnlyDictionary<string, string>? roles)
    {
        if (!word.OverlappingSpeech) { yield return (AssignedRole(word.Speaker, roles), 1); yield break; }
        var speakers = (word.OverlappingSpeakers ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToArray();
        if (speakers.Length == 0)
        {
            string role = AssignedRole(word.Speaker, roles);
            yield return (role == "unknown" ? "overlap" : role, 1);
            yield break;
        }
        foreach (var group in speakers.GroupBy(s => AssignedRole(s, roles)))
            yield return (group.Key == "unknown" ? "overlap" : group.Key, (double)group.Count() / speakers.Length);
    }

    // Maximum active weight unions duplicate/overlapping words without counting them twice.
    internal static double Seconds(IEnumerable<(double Start, double End, double Weight)> spans)
        => Union(spans).Sum(s => (s.End - s.Start) * s.Weight);

    internal static IEnumerable<(double Start, double End, double Weight)> Union(
        IEnumerable<(double Start, double End, double Weight)> spans)
    {
        var events = spans.Where(s => s.End > s.Start && s.Weight > 0)
            .SelectMany(s => new[] { (Time: s.Start, s.Weight, Delta: 1), (Time: s.End, s.Weight, Delta: -1) })
            .OrderBy(e => e.Time).ToArray();
        var active = new SortedDictionary<double, int>();
        double previous = 0;
        foreach (var e in events)
        {
            if (active.Count > 0 && e.Time > previous) yield return (previous, e.Time, Math.Min(1, active.Last().Key));
            int count = active.GetValueOrDefault(e.Weight) + e.Delta;
            if (count == 0) active.Remove(e.Weight); else active[e.Weight] = count;
            previous = e.Time;
        }
    }
}

internal sealed class VoiceMoments
{
    public int? ConflictingCalls { get; set; }
    public Measure Overlap { get; set; } = new();
    public Measure AfterWin { get; set; } = new();
    public Measure AfterLoss { get; set; } = new();
}

internal static partial class CommsAnalysis
{
    internal static void MeasureVoice(string path, CommsAnalysisReport report, JsonElement post, JsonElement live,
        List<WordResult> words, Dictionary<string, List<(double Start, double End, double Weight)>> spans,
        double audioLength, double? gameLength)
    {
        double shift = report.AudioToGameSeconds ?? 0;
        double limit = report.AudioToGameSeconds.HasValue && gameLength > 0 ? gameLength.Value : double.MaxValue;
        double end = Math.Min(limit, (audioLength > 0 ? audioLength : words.Max(w => w.End)) + shift);
        var speech = new List<(double Start, double End, double Weight)>();
        var boundaries = new List<(double Time, string Speaker, bool Overlap, int Delta)>(words.Count * 2);
        bool identified = false;
        foreach (var word in words)
        {
            double a = Math.Max(0, word.Start + shift), b = Math.Min(end, word.End + shift);
            if (b <= a) continue;
            string who = TranscriptPostProcessor.Unknown(word.Speaker) ? "" : word.Speaker!;
            identified |= who.Length > 0 || word.OverlappingSpeech;
            boundaries.Add((a, who, word.OverlappingSpeech, 1));
            boundaries.Add((b, who, word.OverlappingSpeech, -1));
        }
        boundaries.Sort((a, b) => a.Time.CompareTo(b.Time));
        var active = new Dictionary<string, int>();
        int voiced = 0, flagged = 0;
        double last = 0;
        foreach (var e in boundaries)
        {
            if (voiced > 0 && last < e.Time)
            {
                if (identified) report.Voice.Overlap.Add(flagged > 0 || active.Count > 1 ? e.Time - last : 0, e.Time - last);
                if (speech.Count > 0 && speech[^1].End == last) speech[^1] = (speech[^1].Start, e.Time, 1);
                else speech.Add((last, e.Time, 1));
            }
            voiced += e.Delta;
            if (e.Overlap) flagged += e.Delta;
            if (e.Speaker.Length > 0)
            {
                int count = active.GetValueOrDefault(e.Speaker) + e.Delta;
                if (count == 0) active.Remove(e.Speaker);
                else active[e.Speaker] = count;
            }
            last = e.Time;
        }
        if (!report.AudioToGameSeconds.HasValue || RecordingTeamOwnership.Find(path, post) is not int team) return;
        const int window = TeamMetrics.AfterFightSeconds;
        foreach (var fight in report.Fights)
        {
            int diff = fight.KillsByTeam.GetValueOrDefault(team) - fight.KillsByTeam.GetValueOrDefault(300 - team);
            double start = fight.End - 6;
            if (fight.UnresolvedKills != 0 || diff == 0 || start < shift || start + window > end) continue;
            double seconds = speech.Where(s => s.Start < start + window && s.End > start)
                .Sum(s => Math.Min(start + window, s.End) - Math.Max(start, s.Start));
            (diff > 0 ? report.Voice.AfterWin : report.Voice.AfterLoss).Add(seconds, window);
        }
        var assigned = report.Players.Where(p => p.HasSpeakerAssignment && Roles.Take(5).Contains(p.Role)).ToArray();
        if (assigned.Length == 0) return;
        using var timeline = ReadOptional(MatchTimelineStore.TimelinePath(path), report);
        using var details = ReadOptional(MatchTimelineStore.DetailsPath(path), report);
        LaneTimeline Lanes(JsonElement json) => LaneMatchups.Build(json, details?.RootElement ?? default, post, team);
        var lanes = Lanes(timeline?.RootElement ?? Get(post, "timeline"));
        var inline = new Lazy<LaneTimeline>(() => Lanes(Get(post, "timeline")));
        var livePlayers = Items(Get(live, "players")).ToArray();

        var timedSpeech = assigned.ToDictionary(p => p, p => CommsSpeechIntervals.Union(spans[p.Role]).ToArray());

        // Every player's denominator includes all identified teammates during that
        // player's own matchup state, even when their teammates are in other bands.
        foreach (var player in assigned)
        {
            var lane = lanes.Matchups.FirstOrDefault(m => m.Role.Equals(player.Role, StringComparison.OrdinalIgnoreCase));
            if (timeline != null && lane?.Samples.Any(s => s.Gold.HasValue) != true)
                lane = inline.Value.Matchups.FirstOrDefault(m => m.Role.Equals(player.Role, StringComparison.OrdinalIgnoreCase)) ?? lane;
            var samples = PersonalGold(lane, player.Role, livePlayers, team);
            var slices = new List<(double Start, double End, int Band)>();
            for (int i = 1; i < samples.Length; i++)
            {
                var previous = samples[i - 1];
                double stop = Math.Min(end, samples[i].Time);
                if (stop <= previous.Time || samples[i].Time - previous.Time > 75) continue;
                int band = PlayerMoments.GoldBand(previous.Gold);
                if (slices.Count > 0 && slices[^1].End == previous.Time && slices[^1].Band == band)
                    slices[^1] = (slices[^1].Start, stop, band);
                else slices.Add((previous.Time, stop, band));
            }
            if (slices.Count == 0) continue;
            var totals = new Measure[] { new(), new(), new() };
            foreach (var speaker in assigned)
            {
                int i = 0;
                foreach (var word in timedSpeech[speaker])
                {
                    double a = word.Start + shift, b = word.End + shift;
                    while (i < slices.Count && slices[i].End <= a) i++;
                    for (int j = i; j < slices.Count && slices[j].Start < b; j++)
                    {
                        var frame = slices[j];
                        double seconds = (Math.Min(b, frame.End) - Math.Max(a, frame.Start)) * word.Weight;
                        totals[frame.Band + 1].Add(player == speaker ? seconds : 0, seconds);
                    }
                }
            }
            for (int j = 0; j < totals.Length; j++)
                if (totals[j].Weight > 0) player.ByGold[j - 1] = totals[j];
        }
    }

    private static (double Time, double Gold)[] PersonalGold(LaneMatchup? lane, string role, JsonElement[] live, int side)
    {
        var samples = lane?.Samples.Where(s => s.Gold.HasValue).ToDictionary(s => s.GameTime, s => s.Gold!.Value) ?? [];
        static int Side(JsonElement p) => Text(p, "team").ToUpperInvariant() switch
        { "ORDER" or "BLUE" or "100" => 100, "CHAOS" or "RED" or "200" => 200, _ => 0 };
        Dictionary<double, double> Read(string? account, int team)
        {
            var matches = live.Where(p => Side(p) == team && (string.IsNullOrEmpty(account)
                ? LaneMatchups.Role(Text(p, "position")).Equals(role, StringComparison.OrdinalIgnoreCase)
                : Text(p, "riotId").Equals(account, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (matches.Length != 1) return [];
            var readings = new Dictionary<double, double>();
            foreach (var frame in Items(Get(matches[0], "timeline")))
                if (Number(frame, "time") is >= 0 and double time && Number(frame, "totalGold") is >= 0 and double total)
                    readings[time] = total;
            return readings;
        }
        var ally = Read(lane?.Player, side);
        if (ally.Count > 0)
        {
            var opponent = Read(lane?.Opponent, 300 - side);
            foreach (var (time, total) in ally)
                if (opponent.TryGetValue(time, out double enemy)) samples.TryAdd(time, total - enemy);
        }
        return samples.OrderBy(s => s.Key).Select(s => (s.Key, s.Value)).ToArray();
    }
}
