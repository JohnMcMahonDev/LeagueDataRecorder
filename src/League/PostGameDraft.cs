using System.Text.Json;

namespace League_Data_Recorder;

internal static class PostGameDraft
{
    // The client can briefly return the preceding game's end screen. Only adopt a
    // missing live ID from an actual two-team result with a positive game ID.
    internal static long? MatchId(string? payload, long? expected)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;
        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            var teams = MatchGoldHistory.Get(root, "teams");
            if (teams.ValueKind != JsonValueKind.Array || teams.GetArrayLength() != 2 ||
                teams.EnumerateArray().Any(t => MatchGoldHistory.Get(t, "players") is not { ValueKind: JsonValueKind.Array } p || p.GetArrayLength() == 0))
                return null;
            if (!long.TryParse(MatchGoldHistory.Get(root, "gameId").ToString(), out long actual) || actual <= 0)
                return expected is > 0 ? expected : null;
            return expected.HasValue && actual != expected ? null : actual;
        }
        catch (JsonException) { return null; }
    }

    // Late starts must not combine partial LCU actions with the final rosters.
    internal static bool Fill(ChampSelectData draft, string? payload, long gameId)
    {
        draft.allyPicks.Clear(); draft.allyBans.Clear();
        draft.enemyPicks.Clear(); draft.enemyBans.Clear();
        if (string.IsNullOrWhiteSpace(payload)) return false;
        static int Id(JsonElement e) => int.TryParse(e.ToString(), out int n) ? n : 0;
        static IEnumerable<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : [];
        try
        {
            using var json = JsonDocument.Parse(payload);
            var post = json.RootElement;
            if (long.TryParse(MatchGoldHistory.Get(post, "gameId").ToString(), out long actual) && actual != gameId) return false;
            if (RecordingTeamOwnership.FromPost(post) is not int own) return false;
            var teams = Items(MatchGoldHistory.Get(post, "teams")).ToArray();
            if (teams.Length != 2 || !teams.Select(t => Id(MatchGoldHistory.Get(t, "teamId"))).Order().SequenceEqual([100, 200])) return false;
            foreach (var team in teams)
            {
                bool ally = Id(MatchGoldHistory.Get(team, "teamId")) == own;
                foreach (var p in Items(MatchGoldHistory.Get(team, "players")))
                    if (Id(MatchGoldHistory.Get(p, "championId")) is > 0 and var pick) draft.AddDraftAction("pick", pick, ally);
                foreach (var b in Items(MatchGoldHistory.Get(team, "championBans")))
                    if (Id(b.ValueKind == JsonValueKind.Object ? MatchGoldHistory.Get(b, "championId") : b) is > 0 and var ban)
                        draft.AddDraftAction("ban", ban, ally);
            }
            return draft.allyPicks.Count > 0 && draft.enemyPicks.Count > 0;
        }
        catch (JsonException) { return false; }
    }
}
