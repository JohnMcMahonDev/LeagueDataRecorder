using System.Text.Json;

namespace League_Data_Recorder;

internal sealed record VideoGoldCue(double Start, double GameTime, double Advantage, double AllyGold, double EnemyGold);
internal sealed record VideoGoldTimeline(IReadOnlyList<VideoGoldCue> Samples, string Status, double MaxSampleGapSeconds = 15, bool Interpolate = false)
{
    internal static VideoGoldTimeline Read(string gamePath)
    {
        using var files = new ReviewTimelineFiles(gamePath);
        return Read(files);
    }

    internal static VideoGoldTimeline Read(ReviewTimelineFiles files)
    {
        if (files.Shift is not double shift) return new([], files.Note);
        try
        {
            VideoGoldTimeline WithTiming(VideoGoldTimeline result) => files.Note.Length == 0 || result.Samples.Count == 0
                ? result : result with { Status = result.Status + " " + files.Note };
            int? ally = files.Ally;
            var history = MatchGoldHistory.Build(files.Timeline, files.Details, files.Post, shift, ally);
            if (history.Samples.Count > 0) return WithTiming(history);
            var embedded = MatchGoldHistory.Get(files.Post, "timeline");
            if (embedded.ValueKind != JsonValueKind.Undefined && !embedded.Equals(files.Timeline))
            {
                history = MatchGoldHistory.Build(embedded, files.Details, files.Post, shift, ally);
                if (history.Samples.Count > 0) return WithTiming(history);
            }
            var raw = files.Open(files.Path + "_PostGameData.json");
            try
            {
                using var expanded = MatchGoldHistory.Get(raw, "postGameData") is { ValueKind: JsonValueKind.String } payload
                    ? JsonDocument.Parse(payload.GetString()!) : null;
                var source = expanded?.RootElement ?? raw;
                embedded = MatchGoldHistory.Get(source, "timeline");
                if (embedded.ValueKind == JsonValueKind.Undefined) embedded = source;
                history = MatchGoldHistory.Build(embedded, files.Details, source, shift, ally);
                if (history.Samples.Count > 0) return WithTiming(history);
            }
            catch (JsonException) { /* Live samples may still be available. */ }
            return WithTiming(Build(files.Live, shift, ally));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        { return new([], "Team gold history could not be read from the saved game data."); }
    }

    internal static VideoGoldTimeline Build(JsonElement live, double shift, int? allyTeam)
    {
        var samples = new SortedDictionary<double, VideoGoldCue>();
        if (allyTeam is not (100 or 200)) return new([], "The allied team is unknown; gold advantage cannot be attributed safely.");
        if (!double.IsFinite(shift)) return new([], "Gold positions need valid capture timing.");
        if (Get(live, "teamGold") is var frames && frames.ValueKind == JsonValueKind.Array)
            foreach (var frame in frames.EnumerateArray())
            {
                double? time = Number(frame, "time"), blue = Number(frame, "blueGold"), red = Number(frame, "redGold");
                if (time is not double at || at < 0 || blue is not double b || red is not double r || b < 0 || r < 0 || !double.IsFinite(at + shift)) continue;
                double own = allyTeam == 100 ? b : r, enemy = allyTeam == 100 ? r : b;
                samples[at] = new(at + shift, at, own - enemy, own, enemy);
            }
        // Some saved datasets contain cumulative per-player gold in snapshots.
        // Only exact, complete frames for both rosters are valid; no inventory,
        // current-wallet, CS, or final-game gold is used to invent a history.
        if (samples.Count == 0 && Get(live, "players") is var players && players.ValueKind == JsonValueKind.Array)
        {
            var roster = players.EnumerateArray().Where(p => Team(Get(p, "team")) is 100 or 200).ToArray();
            var blue = roster.Where(p => Team(Get(p, "team")) == 100).ToArray();
            var red = roster.Where(p => Team(Get(p, "team")) == 200).ToArray();
            if (blue.Length > 0 && blue.Length == red.Length)
            {
                var framesByPlayer = roster.Select(p => Items(Get(p, "timeline")).Where(t => Number(t, "time") is >= 0 && Number(t, "totalGold") is >= 0)
                    .GroupBy(t => Number(t, "time")!.Value).ToDictionary(g => g.Key, g => Number(g.Last(), "totalGold")!.Value)).ToArray();
                foreach (double at in framesByPlayer[0].Keys.Where(t => framesByPlayer.All(p => p.ContainsKey(t))).Order())
                {
                    double b = roster.Select((p, i) => Team(Get(p, "team")) == 100 ? framesByPlayer[i][at] : 0).Sum();
                    double r = roster.Select((p, i) => Team(Get(p, "team")) == 200 ? framesByPlayer[i][at] : 0).Sum();
                    double own = allyTeam == 100 ? b : r, enemy = allyTeam == 100 ? r : b;
                    if (double.IsFinite(at + shift) && double.IsFinite(own - enemy)) samples[at] = new(at + shift, at, own - enemy, own, enemy);
                }
            }
        }
        return new(samples.Values.ToArray(), samples.Count == 0
            ? "Team gold advantage unavailable: this recording has no complete cumulative gold totals for both teams. Local unspent gold cannot determine team advantage."
            : "Allied cumulative gold minus enemy cumulative gold. Green: allied lead; red: enemy lead. Missing team frames are not estimated.");
    }
    private static JsonElement Get(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) ? p : default;
    private static double? Number(JsonElement e, string name) => Get(e, name) is var v && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d) ? d : null;
    private static int? Team(JsonElement e) => e.ToString().ToUpperInvariant() switch { "ORDER" or "BLUE" or "100" => 100, "CHAOS" or "RED" or "200" => 200, _ => null };
    private static IEnumerable<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : Enumerable.Empty<JsonElement>();
}
