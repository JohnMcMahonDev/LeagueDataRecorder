using System.Globalization;
using System.Text.Json;
using static League_Data_Recorder.MatchGoldHistory;

namespace League_Data_Recorder;

internal sealed record ObjectiveTally(int Count, bool Complete)
{
    internal string Display => Complete ? Count.ToString() : $"≥{Count}";
}

internal static class ObjectiveCaptures
{
    internal static readonly string[] Names = ["Dragon", "Soul", "Baron", "Herald", "Grubs", "Elder", "Towers", "Inhibitors"];
    private static readonly string[] Kinds = ["dragon", "soul", "baron", "herald", "grubs", "elder", "tower", "inhibitor"];
    private static readonly string[] DetailKeys = ["dragon", "", "baron", "riftHerald", "horde", "", "tower", "inhibitor"];
    private static readonly string[][] PostKeys =
    [
        ["dragonKills", "DRAGON_KILLS"], [], ["baronKills", "BARON_KILLS"],
        ["riftHeraldKills", "RIFT_HERALD_KILLS"], ["hordeKills", "HORDE_KILLS"],
        ["elderDragonKills", "ELDER_DRAGON_KILLS"], ["towerKills", "TOWER_KILLS"],
        ["inhibitorKills", "INHIBITOR_KILLS"]
    ];

    internal static IReadOnlyList<VideoObjectiveTakenCue> Merge(JsonElement live, JsonElement post, JsonElement timeline, double shift = 0)
    {
        var result = VideoObjectiveEventsTimeline.Build(live, post, shift).Events.ToList();
        int liveCount = result.Count;
        int? ally = VideoFightTimeline.FindAllyTeam(post);
        var matched = new HashSet<int>();
        var root = Unwrap(timeline);
        foreach (var frame in Items(root.ValueKind == JsonValueKind.Array ? root : Get(root, "frames")))
        foreach (var e in Items(Get(frame, "events")))
        {
            string type = Get(e, "type").ToString();
            string monster = Get(e, "monsterType").ToString();
            string sub = Get(e, "monsterSubType").ToString();
            string kind = type switch
            {
                "ELITE_MONSTER_KILL" => monster switch
                {
                    "DRAGON" => sub is "ELDER_DRAGON" or "ELDER" ? "elder" : sub.Length == 0 ? "drake" : "dragon",
                    "BARON_NASHOR" => "baron", "RIFTHERALD" => "herald", "HORDE" or "VOID_GRUB" => "grubs", _ => ""
                },
                "BUILDING_KILL" => Get(e, "buildingType").ToString() switch
                {
                    "TOWER_BUILDING" => "tower", "INHIBITOR_BUILDING" => "inhibitor", _ => ""
                },
                _ => ""
            };
            if (kind.Length == 0 || Number(e, "timestamp") is not double ms || ms < 0) continue;
            double time = ms / 1000;
            var sideId = Number(e, type == "BUILDING_KILL" ? "teamId" : "killerTeamId");
            int? team = sideId is 100 or 200 ? (int)sideId.Value : null;
            if (type == "BUILDING_KILL") team = 300 - team;
            string target = Get(e, "laneType").ToString() + Get(e, "towerType").ToString();
            string side = team is null ? "unknown" : ally.HasValue ? team == ally ? "ally" : "enemy" : team == 100 ? "blue" : "red";
            bool IsDragon(string value) => value is "dragon" or "elder" or "drake";
            int previous = Enumerable.Range(0, liveCount)
                .Where(i => !matched.Contains(i) && (result[i].Kind == kind ||
                    (kind == "drake" || result[i].Kind == "drake") && IsDragon(kind) && IsDragon(result[i].Kind)) &&
                    Math.Abs(result[i].GameTime - time) <= 2 && (team is null || result[i].TeamId is null || result[i].TeamId == team))
                .OrderBy(i => Math.Abs(result[i].GameTime - time)).DefaultIfEmpty(-1).First();
            string label = kind switch
            {
                "dragon" or "drake" => "Dragon", "elder" => "Elder dragon", "baron" => "Baron",
                "herald" => "Rift Herald", "grubs" => "Void grub", "tower" => "Tower destroyed",
                _ => "Inhibitor destroyed"
            };
            if (previous >= 0)
            {
                matched.Add(previous);
                var cue = result[previous];
                if (cue.TeamId is null && team.HasValue) cue = cue with { TeamId = team, Side = side };
                if (cue.Kind == "drake" && kind != "drake") cue = cue with { Kind = kind, Label = label };
                result[previous] = cue;
                continue;
            }
            result.Add(new($"match|{kind}|{result.Count}", time + shift, time, kind, label, side, team, "", target));
        }
        return result.OrderBy(c => c.GameTime).ToArray();
    }

    internal static void ApplyTallies(List<AnalysisTeamGame> games, JsonElement post, JsonElement details,
        IReadOnlyList<VideoObjectiveTakenCue> captures, bool complete)
    {
        foreach (var game in games)
        {
            var postTeam = Items(Get(post, "teams")).FirstOrDefault(t => Number(t, "teamId") == game.TeamId);
            var matchTeam = Items(Get(Unwrap(details), "teams")).FirstOrDefault(t => Number(t, "teamId") == game.TeamId);
            int? ReportedTotal(int i)
            {
                var objectives = Get(matchTeam, "objectives");
                double? total = DetailKeys[i].Length == 0 ? null : Number(Get(objectives, DetailKeys[i]), "kills");
                total ??= PostKeys[i].Select(key => Number(Get(postTeam, "stats"), key)).FirstOrDefault(n => n.HasValue);
                return total is >= 0 and <= int.MaxValue && total == Math.Truncate(total.Value) ? (int)total.Value : null;
            }
            for (int i = 0; i < Names.Length; i++)
            {
                string kind = Kinds[i];
                if (kind == "soul") continue;
                bool Includes(VideoObjectiveTakenCue cue) => cue.Kind == kind ||
                    kind == "dragon" && cue.Kind is "elder" or "drake";
                int observed = captures.Count(c => Includes(c) && c.TeamId == game.TeamId);
                bool exact = complete && !captures.Any(c => Includes(c) && c.TeamId is null ||
                    kind == "elder" && c.Kind == "drake" && (c.TeamId is null || c.TeamId == game.TeamId));
                int? total = ReportedTotal(i);
                if (total.HasValue && total >= observed) game.Objectives[Names[i]] = new(total.Value, true);
                else if (exact || observed > 0) game.Objectives[Names[i]] = new(observed, exact);
            }
            // Match totals can group Elders with elemental dragons. Only subtract an
            // established Elder count. Unknown subtypes cannot be used to award Soul.
            var combined = game.Objectives.GetValueOrDefault("Dragon");
            var elders = game.Objectives.GetValueOrDefault("Elder");
            int elemental = captures.Count(c => c.Kind == "dragon" && c.TeamId == game.TeamId);
            bool ambiguous = captures.Any(c => c.Kind == "drake" && (c.TeamId == null || c.TeamId == game.TeamId));
            bool known = complete && !ambiguous && !captures.Any(c => c.Kind == "dragon" && !c.TeamId.HasValue);
            if (combined is { Complete: true } && elders is { Complete: true } && combined.Count >= elders.Count)
            {
                elemental = Math.Max(elemental, combined.Count - elders.Count);
                known = true;
            }
            else if (combined is { Complete: true, Count: 0 }) known = true;
            game.Objectives.Remove("Dragon");
            if (known || elemental > 0) game.Objectives["Dragon"] = new(elemental, known);
            if (known || elemental >= 4 || combined is { Complete: true, Count: < 4 })
                game.Objectives["Soul"] = new(elemental >= 4 ? 1 : 0, true);
        }
    }

    internal static IEnumerable<(string Key, string Label)> Taken(AnalysisTeamGame? team)
    {
        if (team == null) yield break;
        foreach (string name in Names)
        {
            if (team.Objectives.GetValueOrDefault(name) is not { Count: > 0 } tally) continue;
            string label = name switch
            {
                "Dragon" => "Dragons", "Baron" => "Barons", "Herald" => "Heralds", _ => name
            };
            yield return (name, name == "Soul" ? name : label + " ×" + tally.Display);
        }
        if (team.Moments.FirstTower == true) yield return ("Towers", "First tower");
    }

    internal static string Summary(AnalysisTeamGame? team)
    {
        var labels = Taken(team).Select(x => x.Label).ToArray();
        return labels.Length > 0 ? string.Join(" · ", labels) :
            team != null && Names.All(k => team.Objectives.GetValueOrDefault(k)?.Complete == true) ? "None" : "—";
    }

    private static double? Number(JsonElement e, string key) => double.TryParse(Get(e, key).ToString(),
        NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : null;
    private static IEnumerable<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : [];
}
