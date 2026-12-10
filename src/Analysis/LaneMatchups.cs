using System.Globalization;
using System.Text.Json;

namespace League_Data_Recorder;

internal sealed record LaneSample(double Start, double GameTime, double? Gold, double? Cs, double? Xp);
internal sealed record LaneMatchup(string Role, string Player, string Opponent, string Champion,
    string EnemyChampion, IReadOnlyList<LaneSample> Samples, string Puuid = "", int ParticipantId = 0)
{
    // Match frames may be a few milliseconds after the minute. Never substitute final totals.
    internal LaneSample? AtMinute(int minute) => Samples.Where(s => Math.Abs(s.GameTime - minute * 60) <= 2)
        .OrderBy(s => Math.Abs(s.GameTime - minute * 60)).FirstOrDefault();
}
internal sealed record LaneTimeline(IReadOnlyList<LaneMatchup> Matchups, string Status, double MaxGap = 105)
{
    internal LaneTimeline OnVideoClock(double shift) => this with
    { Matchups = Matchups.Select(m => m with { Samples = m.Samples.Select(s => s with { Start = s.GameTime + shift }).ToArray() }).ToArray() };
}

internal static class LaneMatchups
{
    private sealed record Person(int Id, int Team, string Role, string Name, string Champion, string Puuid, int? ChampionId);
    internal static readonly string[] Roles = ["Top", "Jungle", "Mid", "ADC", "Support"];
    internal static LaneTimeline Read(string path, int? team = null)
    {
        try
        {
            using var post = Open(path + "_ParsedPostGameData.json");
            using var details = Open(MatchTimelineStore.DetailsPath(path));
            using var timeline = Open(MatchTimelineStore.TimelinePath(path));
            return Build(timeline?.RootElement ?? Get(post?.RootElement ?? default, "timeline"),
                details?.RootElement ?? default, post?.RootElement ?? default,
                team ?? VideoFightTimeline.FindAllyTeam(post?.RootElement ?? default));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return new([], "Lane histories could not be read: " + ex.Message); }
    }

    internal static IReadOnlyDictionary<int, LaneTimeline> ReadTeams(string path, JsonElement post)
    {
        try
        {
            using var details = Open(MatchTimelineStore.DetailsPath(path));
            using var timeline = Open(MatchTimelineStore.TimelinePath(path));
            var frames = timeline?.RootElement ?? Get(post, "timeline");
            var people = details?.RootElement ?? default;
            return new[] { 100, 200 }.ToDictionary(team => team, team => Build(frames, people, post, team));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return new[] { 100, 200 }.ToDictionary(team => team,
            _ => new LaneTimeline([], "Lane histories could not be read: " + ex.Message)); }
    }

    internal static LaneTimeline Build(JsonElement timeline, JsonElement details, JsonElement post, int? team)
    {
        if (team is not (100 or 200)) return new([], "Lane differences need a known team side.");
        details = MatchGoldHistory.Unwrap(details); timeline = MatchGoldHistory.Unwrap(timeline);
        var roster = new List<Person>();
        var evidence = new Dictionary<int, Dictionary<string, int>>();
        void AddRole(int id, string value, int priority)
        {
            string role = Role(value);
            if (role.Length == 0) return;
            if (!evidence.TryGetValue(id, out var options)) evidence[id] = options = new(StringComparer.Ordinal);
            options[role] = Math.Max(options.GetValueOrDefault(role), priority);
        }
        void AddRoles(int id, JsonElement p)
        {
            foreach (string field in new[] { "teamPosition", "detectedTeamPosition", "individualPosition" })
                AddRole(id, Text(p, field), 40);
            AddRole(id, Text(p, "selectedPosition"), 35);
            AddRole(id, Text(p, "position"), 30);
            var lane = Get(p, "timeline");
            string legacy = Text(lane, "role").ToUpperInvariant();
            if (legacy == "DUO_SUPPORT") AddRole(id, "Support", 30);
            else if (legacy == "DUO_CARRY") AddRole(id, "ADC", 30);
            else if (Role(Text(lane, "lane")) != "ADC" || legacy == "SOLO") AddRole(id, Text(lane, "lane"), 25);
            if (Number(p, "spell1Id") == 11 || Number(p, "spell2Id") == 11 ||
                Number(p, "summoner1Id") == 11 || Number(p, "summoner2Id") == 11) AddRole(id, "Jungle", 35);
        }
        var identities = Items(Get(details, "participantIdentities"))
            .Where(p => Number(p, "participantId") is >= 1 and <= 10)
            .GroupBy(p => (int)Number(p, "participantId")!.Value)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => Get(g.Single(), "player"));
        foreach (var p in Items(Get(details, "participants")))
        {
            if (Number(p, "participantId") is not double id || id is < 1 or > 10 || id != (int)id ||
                Number(p, "teamId") is not double side || side is not (100 or 200)) continue;
            identities.TryGetValue((int)id, out var identity);
            AddRoles((int)id, p);
            string role = Role(Text(p, "teamPosition"));
            if (role.Length == 0) role = Role(Text(p, "individualPosition"));
            if (role.Length == 0)
            {
                var lane = Get(p, "timeline");
                role = Text(lane, "role").ToUpperInvariant() switch
                { "DUO_SUPPORT" => "Support", "DUO_CARRY" => "ADC", _ => Role(Text(lane, "lane")) };
                if (role == "ADC" && Text(lane, "role") is not ("DUO_CARRY" or "SOLO")) role = "";
            }
            string name = Name(p); if (name.Length == 0) name = Name(identity);
            string puuid = Text(p, "puuid"); if (puuid.Length == 0) puuid = Text(identity, "puuid");
            int? championId = (int?)Number(p, "championId");
            string champion = Text(p, "championName");
            if (champion.Length == 0 && championId.HasValue) champion = "Champion " + championId;
            roster.Add(new((int)id, (int)side, role, name, champion, puuid, championId));
        }
        foreach (var t in Items(Get(post, "teams")))
            foreach (var p in Items(Get(t, "players")))
            {
                int side = (int)(Number(t, "teamId") ?? 0);
                if (side is not (100 or 200)) continue;
                string puuid = Text(p, "puuid"), name = Name(p);
                int? postId = (int?)Number(p, "participantId"), championId = (int?)Number(p, "championId");
                string role = Role(Text(p, "detectedTeamPosition"));
                if (role.Length == 0) role = Role(Text(p, "selectedPosition"));
                var matches = roster.Where(r => r.Team == side && puuid.Length > 0 && r.Puuid == puuid).ToArray();
                if (matches.Length == 0 && name.Length > 0)
                    matches = roster.Where(r => r.Team == side && r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length == 0 && postId is >= 1 and <= 10)
                    matches = roster.Where(r => r.Id == postId).ToArray();
                if (matches.Length == 0 && championId.HasValue)
                    matches = roster.Where(r => r.Team == side && r.ChampionId == championId).ToArray();
                if (matches.Length == 1)
                {
                    var old = matches[0];
                    if (old.Team != side || postId.HasValue && postId != old.Id ||
                        puuid.Length > 0 && old.Puuid.Length > 0 && puuid != old.Puuid ||
                        championId.HasValue && old.ChampionId.HasValue && championId != old.ChampionId)
                        return new([], "Conflicting player identities; lane matchups are unavailable.");
                    AddRoles(old.Id, p);
                    roster[roster.IndexOf(old)] = old with { Role = old.Role.Length > 0 ? old.Role : role,
                        Name = name.Length > 0 ? name : old.Name, Puuid = puuid.Length > 0 ? puuid : old.Puuid,
                        Champion = Text(p, "championName") is { Length: > 0 } champion ? champion : old.Champion,
                        ChampionId = championId ?? old.ChampionId };
                }
                else if (matches.Length == 0 && postId is >= 1 and <= 10)
                {
                    AddRoles(postId.Value, p);
                    roster.Add(new(postId.Value, side, role, name, Text(p, "championName"), puuid, championId));
                }
            }
        if (roster.GroupBy(p => p.Id).Any(g => g.Count() > 1))
            return new([], "Conflicting participant IDs; lane matchups are unavailable.");
        // Resolve each team as a roster. A duplicated detected position can be
        // corrected by a unique selected/legacy position; player array order is irrelevant.
        foreach (int side in new[] { 100, 200 })
        {
            var people = roster.Where(p => p.Team == side).ToArray();
            var resolved = ResolveRoles(people.Select(p => (IReadOnlyDictionary<string, int>)
                (evidence.GetValueOrDefault(p.Id) ?? new Dictionary<string, int>())).ToArray());
            for (int i = 0; i < people.Length; i++)
                roster[roster.IndexOf(people[i])] = people[i] with { Role = resolved[i] };
        }
        var frames = Items(timeline.ValueKind == JsonValueKind.Array ? timeline : Get(timeline, "frames"))
            .Where(f => Number(f, "timestamp") is >= 0).OrderBy(f => Number(f, "timestamp")).ToArray();
        var result = new List<LaneMatchup>();
        foreach (string role in Roles)
        {
            var own = roster.Where(p => p.Team == team && p.Role == role).ToArray();
            var enemy = roster.Where(p => p.Team != team && p.Role == role).ToArray();
            if (own.Length != 1) continue;
            if (enemy.Length != 1)
            {
                result.Add(new(role, own[0].Name, "", own[0].Champion, "", [], own[0].Puuid, own[0].Id));
                continue;
            }
            var samples = new SortedDictionary<double, LaneSample>();
            foreach (var frame in frames)
            {
                var people = Get(frame, "participantFrames");
                JsonElement Find(int id) => people.ValueKind == JsonValueKind.Object
                    ? Get(people, id.ToString(CultureInfo.InvariantCulture))
                    : Items(people).FirstOrDefault(p => Number(p, "participantId") == id);
                var a = Find(own[0].Id); var b = Find(enemy[0].Id);
                if (Number(a, "participantId") is double ai && ai != own[0].Id ||
                    Number(b, "participantId") is double bi && bi != enemy[0].Id) continue;
                if (Number(a, "teamId") is double at && at != own[0].Team ||
                    Number(b, "teamId") is double bt && bt != enemy[0].Team) continue;
                double? Cs(JsonElement p) => Number(p, "minionsKilled") + Number(p, "jungleMinionsKilled");
                double? gold = Number(a, "totalGold") - Number(b, "totalGold");
                double? cs = Cs(a) - Cs(b), xp = Number(a, "xp") - Number(b, "xp");
                double seconds = Number(frame, "timestamp")!.Value / 1000;
                if (seconds > 7 * 24 * 3600 || gold is null && cs is null && xp is null) continue;
                samples[seconds] = new(seconds, seconds, gold, cs, xp);
            }
            result.Add(new(role, own[0].Name, enemy[0].Name, own[0].Champion, enemy[0].Champion,
                samples.Values.ToArray(), own[0].Puuid, own[0].Id));
        }
        double cadence = Number(timeline, "frameInterval") is >= 1000 and <= 180000
            ? Number(timeline, "frameInterval")!.Value / 1000 : 60;
        string missing = string.Join(", ", Roles.Where(r => !result.Any(m => m.Role == r && m.Samples.Count > 0)));
        return new(result, result.Any(m => m.Samples.Count > 0)
            ? "Selected team minus opposing role. CS includes lane and jungle minions. Measured match frames; gaps are left blank." +
                (missing.Length > 0 ? " Unavailable roles: " + missing + ". Open this game with League running to retry match history." : "")
            : "Lane matchups need a saved match timeline and participant IDs and roles. Open this game with the League client running to retry match history.",
            Math.Clamp(cadence * 1.75, 15, 180));
    }

    internal static string[] ResolveRoles(IReadOnlyList<IReadOnlyDictionary<string, int>> evidence)
    {
        if (evidence.Count == 0 || evidence.Count > Roles.Length) return Enumerable.Repeat("", evidence.Count).ToArray();
        var best = new List<string[]>();
        int bestScore = -1;
        var assigned = new string[evidence.Count];
        void Visit(int index, HashSet<string> used, int score)
        {
            if (index == evidence.Count)
            {
                if (score > bestScore) { bestScore = score; best.Clear(); }
                if (score == bestScore) best.Add((string[])assigned.Clone());
                return;
            }
            foreach (string role in Roles)
            {
                int priority = evidence[index].GetValueOrDefault(role);
                if (used.Contains(role) || evidence[index].Count > 0 && priority <= 0) continue;
                assigned[index] = role; used.Add(role);
                Visit(index + 1, used, score + priority);
                used.Remove(role);
            }
        }
        Visit(0, new HashSet<string>(StringComparer.Ordinal), 0);
        if (best.Count == 0)
        {
            // A conflict in one lane must not discard the other known roles.
            var highest = evidence.Select(options => options.Where(p => p.Value == options.Values.DefaultIfEmpty(0).Max())
                .Select(p => p.Key).ToArray()).ToArray();
            return highest.Select(options => options.Length == 1 && highest.Count(p => p.Contains(options[0])) == 1
                ? options[0] : "").ToArray();
        }
        // Retain only assignments agreed upon by every equally supported roster.
        // With four known positions, the fifth follows by exclusion.
        return Enumerable.Range(0, evidence.Count).Select(i => best.Count > 0 &&
            best.All(a => a[i] == best[0][i]) ? best[0][i] : "").ToArray();
    }

    internal static string Role(string text) => text.ToUpperInvariant() switch
    { "TOP" => "Top", "JUNGLE" => "Jungle", "MID" or "MIDDLE" => "Mid", "BOTTOM" or "BOT" or "ADC" => "ADC", "UTILITY" or "SUPPORT" => "Support", _ => "" };
    private static string Name(JsonElement p)
    {
        string name = Text(p, "riotId");
        if (name.Length == 0) name = Text(p, "riotIdGameName");
        if (name.Length == 0) name = Text(p, "summonerName");
        string tag = Text(p, "riotIdTagLine");
        return tag.Length > 0 && !name.Contains('#') ? name + "#" + tag : name;
    }
    private static JsonDocument? Open(string path) => File.Exists(path) ? JsonDocument.Parse(File.ReadAllText(path)) : null;
    private static JsonElement Get(JsonElement e, string key) => MatchGoldHistory.Get(e, key);
    private static string Text(JsonElement e, string key) => Get(e, key).ToString();
    private static double? Number(JsonElement e, string key) => double.TryParse(Text(e, key), NumberStyles.Float,
        CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) && n >= 0 ? n : null;
    private static IEnumerable<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : [];
}
