using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;

namespace League_Data_Recorder;

internal sealed record ObjectiveMention(string Kind, double GameTime, string Text);
internal sealed record ObjectivePreparationWindow(string Id, string Kind, string Label, double Start,
    double End, double? Spawn, string Side, double? LeadSeconds, string Evidence, bool IsSoul = false);
internal sealed record ObjectivePreparationReport(IReadOnlyList<ObjectivePreparationWindow> Windows, string Status);

internal static class ObjectivePreparation
{
    internal const string Method = "First epic-objective mention through its recorded capture by either team. Informational mentions count; instructions to avoid an objective are excluded. One window per grub camp. Preparation lead = spawn minus first mention; negative means mentioned after spawn. Missing mentions or spawn times are excluded. Timing is approximate.";
    private static readonly Regex Mention = new(@"\b(?:elder(?:\s+(?:dragon|drake))?|dragon|drake|soul|baron(?:\s+nashor)?|nashor|nash|rift\s+herald|herald|shelly|void\s*grubs?|grubs?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static List<ObjectiveMention> Mentions(IEnumerable<WordResult> words, double offset)
    {
        var result = new List<ObjectiveMention>();
        // Preserve word positions so a phrase's timestamp is its first word, never its sentence end.
        foreach (var speaker in words.Where(w => !string.IsNullOrWhiteSpace(w.Word) && double.IsFinite(w.Start) && double.IsFinite(w.End) && w.End > w.Start)
            .GroupBy(w => w.Speaker ?? ""))
        {
            var group = new List<WordResult>();
            foreach (var w in speaker.OrderBy(w => w.Start))
            {
                if (group.Count > 0 && (w.Start - group[^1].End > 1.5 || w.End - group[0].Start > 15)) Flush();
                group.Add(w);
            }
            Flush();
            void Flush()
            {
                if (group.Count == 0) return;
                string text = string.Join(" ", group.Select(w => w.Word.Trim()));
                var starts = new List<int>(); int position = 0;
                foreach (var w in group) { starts.Add(position); position += w.Word.Trim().Length + 1; }
                foreach (Match m in Mention.Matches(text))
                {
                    if (CommsAnalysis.NegatedObjectiveMention(text, m.Index, m.Length)) continue;
                    int index = starts.FindLastIndex(s => s <= m.Index);
                    double at = group[Math.Max(0, index)].Start + offset;
                    if (double.IsFinite(at) && at >= 0) result.Add(new(Kind(m.Value), at, text));
                }
                group.Clear();
            }
        }
        return result.OrderBy(m => m.GameTime).DistinctBy(m => (m.Kind, m.GameTime)).ToList();
    }

    internal static ObjectivePreparationReport Analyze(string path, TranscriptionResult transcript, double? offset)
    {
        if (offset is not double shift) return new([], "Preparation needs timed words and saved audio/game timing.");
        using var post = Open(path + "_ParsedPostGameData.json");
        using var live = Open(path + "_ParsedGameData.json");
        using var details = Open(MatchTimelineStore.DetailsPath(path));
        using var timeline = Open(MatchTimelineStore.TimelinePath(path));
        using var raw = Open(path + "_PostGameData.json");
        using var payload = PostPayload(raw?.RootElement ?? default);
        using var draft = Open(path + "_DraftData.json");
        var p = post?.RootElement ?? default;
        var original = payload?.RootElement ?? raw?.RootElement ?? default;
        var captures = Captures(live?.RootElement ?? default, p, timeline?.RootElement ?? Get(p, "timeline"));
        var d = MatchGoldHistory.Unwrap(details?.RootElement ?? default);
        var patch = GamePatch.FromJson(d) ?? GamePatch.FromJson(p) ?? GamePatch.FromJson(original) ??
            GamePatch.FromJson(live?.RootElement ?? default);
        string version = patch?.Label ?? "";
        double? Positive(double? n) => n > 0 ? n : null;
        double? map = Positive(Number(d, "mapId")) ?? Positive(Number(Get(p, "gameInfo"), "mapId"))
            ?? Positive(Number(Get(live?.RootElement ?? default, "gameInfo"), "mapNumber")) ?? Positive(Number(original, "mapId"));
        if (map is null && Get(Get(live?.RootElement ?? default, "gameInfo"), "mapName").ToString()
                is "Map11" or "SummonersRift" or "Summoner's Rift") map = 11;
        var info = Get(p, "gameInfo");
        var sources = new[] { info, Get(live?.RootElement ?? default, "gameInfo"), d, original };
        string mode = sources.Select(e => Get(e, "gameMode").ToString()).FirstOrDefault(v => v.Length > 0) ?? "";
        double? queue = sources.Select(e => Number(e, "queueId")).FirstOrDefault(q => q.HasValue);
        // Custom scrims can carry queue/mutator metadata even on standard CLASSIC Rift.
        // Explicit map + mode take precedence over the incomplete list of queue IDs.
        bool classic = mode.Equals("CLASSIC", StringComparison.OrdinalIgnoreCase);
        bool nonstandard = mode.Length > 0 && !classic ||
            !classic && (queue.HasValue && queue is not (-1 or 0 or 400 or 410 or 420 or 430 or 440 or 700 or 830 or 840 or 850) ||
            sources.Any(e => Get(e, "gameMutators") is { ValueKind: JsonValueKind.Array } m && m.GetArrayLength() > 0));
        // Epic-monster records identify the Rift when older saves omit map metadata.
        bool recoveredMap = map is null && !nonstandard && captures.Any(c => c.Kind is "dragon" or "baron" or "herald" or "grubs");
        if (recoveredMap) map = 11;
        if (nonstandard) map = null;
        var t = MatchGoldHistory.Unwrap(timeline?.RootElement ?? Get(p, "timeline"));
        var frames = Items(t.ValueKind == JsonValueKind.Array ? t : Get(t, "frames"));
        // Objective history need only begin before the first possible epic
        // spawn. LCU histories often start with a one-minute frame, not time zero.
        bool fromStart = frames.Any(f => Number(f, "timestamp") is >= 0 and < 300000) ||
            Items(Get(live?.RootElement ?? default, "events")).Any(e => Get(e, "EventName").ToString() == "GameStart") ||
            Items(Get(live?.RootElement ?? default, "players")).Any(player =>
                Items(Get(player, "timeline")).Any(frame => Number(frame, "time") is >= 0 and < 300));
        var playedAt = MatchDate(d, Get(p, "gameInfo"), original, draft?.RootElement ?? default);
        var result = Build(Mentions(transcript.Words ?? [], shift), captures, version, map, fromStart, playedAt);
        return recoveredMap && map == 11 ? result with { Status = result.Status +
            " Summoner's Rift was recovered from recorded epic-monster events because map metadata was missing." } : result;
    }

    internal static ObjectivePreparationReport Build(IEnumerable<ObjectiveMention> mentions,
        IReadOnlyList<VideoObjectiveTakenCue> captures, string version, double? mapId = 11, bool historyFromStart = true,
        DateTimeOffset? playedAt = null)
    {
        var windows = new List<ObjectivePreparationWindow>();
        // EOG can save "Version 16.23..." while match history saves "16.23...".
        var patch = GamePatch.Parse(version);
        int major = patch?.Major ?? 0, minor = patch?.Minor ?? 0;
        // Riot's gameVersion uses 16.x for the 26.x season. Unknown versions retain windows,
        // but do not receive guessed spawn times. 2025's late-season rules start at 15.9.
        bool season2026 = major == 16, season2025 = major == 15 && minor >= 9;
        // Older EOG saves can omit the patch entirely. Use an actual saved match
        // date to identify the supported season; a file's modification time is not match evidence.
        bool datedRules = major == 0 && playedAt.HasValue;
        if (datedRules)
        {
            var date = playedAt!.Value;
            season2026 = date >= new DateTimeOffset(2026, 1, 8, 0, 0, 0, TimeSpan.Zero) && date.Year == 2026;
            season2025 = date >= new DateTimeOffset(2025, 5, 1, 0, 0, 0, TimeSpan.Zero) &&
                date < new DateTimeOffset(2026, 1, 7, 0, 0, 0, TimeSpan.Zero);
        }
        bool spawnRules = mapId == 11 && (season2026 || season2025);
        double? soul = null;
        var dragonCounts = new Dictionary<int, int>();
        var firstDragon = captures.Where(e => e.Kind == "dragon").OrderBy(e => e.GameTime).FirstOrDefault();
        bool dragonHistoryKnown = historyFromStart || mapId == 11 && firstDragon is not null &&
            firstDragon.GameTime is >= 300 and < 600;
        foreach (var e in captures.Where(e => e.Kind == "dragon").OrderBy(e => e.GameTime))
        {
            if (e.TeamId is not int team) { dragonHistoryKnown = false; continue; }
            dragonCounts[team] = dragonCounts.GetValueOrDefault(team) + 1;
            if (dragonHistoryKnown && dragonCounts[team] == 4 && soul is null) soul = e.GameTime;
        }
        foreach (string kind in new[] { "dragon", "baron", "herald", "grubs", "elder" })
        {
            var kills = captures.Where(e => e.Kind == kind).OrderBy(e => e.GameTime).ToArray();
            var cycles = new List<List<VideoObjectiveTakenCue>>();
            foreach (var kill in kills)
            {
                if (kind == "grubs" && cycles.Count > 0 && kill.GameTime - cycles[^1][0].GameTime <= 120)
                    cycles[^1].Add(kill);
                else cycles.Add([kill]);
            }
            double previous = 0;
            for (int i = 0; i < cycles.Count; i++)
            {
                var cycle = cycles[i]; var taken = cycle[^1];
                var first = mentions.Where(m => m.Kind == kind && m.GameTime >= previous && m.GameTime < cycle[0].GameTime)
                    .OrderBy(m => m.GameTime).FirstOrDefault();
                // Respawn intervals and the first elemental drake do not need a
                // patch-specific initial Baron/Herald/grub schedule.
                double? spawn = mapId != 11 ? null : kind switch
                {
                    "dragon" => i == 0 ? 300 : previous - .001 + 300,
                    "baron" => i > 0 ? previous - .001 + 360 : spawnRules ? season2026 ? 1200 : 1500 : null,
                    "herald" => spawnRules && i == 0 ? 900 : null,
                    "grubs" => spawnRules && i == 0 ? 480 : null,
                    "elder" => i == 0 ? soul + 360 : previous - .001 + 360,
                    _ => null
                };
                if (i == 0 && !historyFromStart && kind is "dragon" or "baron" && spawn is double initial &&
                    cycle[0].GameTime >= initial + (kind == "dragon" ? 300 : 360)) spawn = null;
                if (spawn > cycle[0].GameTime) spawn = null;
                if (first is not null)
                    windows.Add(new(taken.Id, kind, kind == "grubs" ? "Void grub camp" : taken.Label,
                        first.GameTime, taken.GameTime, spawn, cycle.Select(c => c.Side).Distinct().Count() == 1 ? taken.Side : "unknown",
                        spawn - first.GameTime, first.Text, kind == "dragon" && soul == taken.GameTime));
                previous = taken.GameTime + .001;
            }
        }
        return new(windows.OrderBy(w => w.Start).ToArray(), Method + (spawnRules
            ? datedRules ? " Initial spawn times use the season identified by the saved match date." : " Spawn times use the saved patch's Summoner's Rift rules."
            : $" Patch-specific initial spawn times are unavailable for saved patch '{version}' / map '{mapId}'. Known drake and respawn intervals remain usable on Summoner's Rift.") +
            (windows.Count > 0 && windows.All(w => !w.LeadSeconds.HasValue)
                ? " The measured window is available in Stats. A lead before spawn cannot be established." : "") +
            (windows.Count == 0 ? " No timed objective mention could be paired with a recorded capture." : ""));
    }

    internal static IReadOnlyList<VideoObjectiveTakenCue> Captures(JsonElement live, JsonElement post, JsonElement timeline)
    {
        var result = VideoObjectiveEventsTimeline.Build(live, post, 0).Events.ToList();
        int? ally = VideoFightTimeline.FindAllyTeam(post);
        var root = MatchGoldHistory.Unwrap(timeline);
        foreach (var frame in Items(root.ValueKind == JsonValueKind.Array ? root : Get(root, "frames")))
            foreach (var e in Items(Get(frame, "events")))
            {
                if (Get(e, "type").ToString() != "ELITE_MONSTER_KILL" || Number(e, "timestamp") is not double ms) continue;
                string monster = Get(e, "monsterType").ToString(), sub = Get(e, "monsterSubType").ToString();
                string kind = monster switch
                { "DRAGON" => sub == "ELDER_DRAGON" ? "elder" : "dragon", "BARON_NASHOR" => "baron",
                    "RIFTHERALD" => "herald", "HORDE" or "VOID_GRUB" => "grubs", _ => "" };
                if (kind.Length == 0 || ms < 0) continue;
                double time = ms / 1000;
                int? team = (int?)Number(e, "killerTeamId");
                if (team is not (100 or 200)) team = null;
                string side = team.HasValue && ally.HasValue ? team == ally ? "ally" : "enemy" : "unknown";
                int previous = result.FindIndex(c => c.Kind == kind && Math.Abs(c.GameTime - time) <= 2 &&
                    (team is null || c.TeamId is null || c.TeamId == team));
                if (previous >= 0)
                {
                    if (result[previous].TeamId is null && team.HasValue)
                        result[previous] = result[previous] with { TeamId = team, Side = side };
                    continue;
                }
                result.Add(new("match|" + kind + "|" + ms, time, time, kind,
                    char.ToUpperInvariant(kind[0]) + kind[1..], side, team, "", ""));
            }
        return result.OrderBy(c => c.GameTime).ToArray();
    }
    private static string Kind(string value) => value.ToLowerInvariant() switch
    { var s when s.StartsWith("elder") => "elder", "dragon" or "drake" or "soul" => "dragon",
        var s when s.StartsWith("baron") || s is "nash" or "nashor" => "baron",
        "herald" or "rift herald" or "shelly" => "herald", var s when s.Contains("grub") => "grubs", _ => "" };
    private static JsonDocument? PostPayload(JsonElement root)
    {
        string text = Get(root, "postGameData").ToString();
        try { return text.Length > 0 ? JsonDocument.Parse(text) : null; }
        catch (JsonException) { return null; }
    }
    private static DateTimeOffset? MatchDate(params JsonElement[] sources)
    {
        foreach (var source in sources)
        {
            foreach (string key in new[] { "gameCreation", "gameStartTimestamp", "endOfGameTimestamp" })
                if (Number(source, key) is double value && value > 0 && value < 253402300800000d)
                    try { return DateTimeOffset.FromUnixTimeMilliseconds(checked((long)(value < 100_000_000_000 ? value * 1000 : value))); }
                    catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException) { }
            foreach (string key in new[] { "startTime", "endTime" })
                if (DateTimeOffset.TryParse(Get(source, key).ToString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var date) && date.Year is >= 2010 and <= 2100) return date;
        }
        return null;
    }
    private static JsonDocument? Open(string path)
    {
        try { return File.Exists(path) ? JsonDocument.Parse(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
    private static JsonElement Get(JsonElement e, string key) => MatchGoldHistory.Get(e, key);
    private static double? Number(JsonElement e, string key) => double.TryParse(Get(e, key).ToString(),
        NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : null;
    private static IEnumerable<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : [];
}
