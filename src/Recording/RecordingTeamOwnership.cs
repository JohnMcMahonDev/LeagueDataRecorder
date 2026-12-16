using System.Text.Json;

namespace League_Data_Recorder;

internal static class RecordingTeamOwnership
{
    internal static int? FromPost(JsonElement post)
    {
        int selected = Id(MatchGoldHistory.Get(MatchGoldHistory.Get(post, "gameInfo"), "recordingTeamId"));
        if (selected == 0) selected = Id(MatchGoldHistory.Get(post, "recordingTeamId"));
        if (selected is 100 or 200) return selected;
        var teams = Items(MatchGoldHistory.Get(post, "teams")).ToArray();
        var candidates = PostCandidates(post).Distinct().ToArray();
        if (candidates.Length != 1) return null;
        int own = candidates[0];
        // Some custom games use false for both teams, even with a valid local player.
        bool bothFalse = teams.Length == 2 && teams.All(t => MatchGoldHistory.Get(t, "isPlayerTeam").ValueKind == JsonValueKind.False);
        if (!bothFalse && teams.Any(t => Id(MatchGoldHistory.Get(t, "teamId")) == own &&
            MatchGoldHistory.Get(t, "isPlayerTeam").ValueKind == JsonValueKind.False)) return null;
        return own;
    }

    private static IEnumerable<int> PostCandidates(JsonElement post)
    {
        var local = MatchGoldHistory.Get(post, "localPlayer");
        int side = Id(MatchGoldHistory.Get(local, "teamId"));
        if (side is 100 or 200) yield return side;
        foreach (var team in Items(MatchGoldHistory.Get(post, "teams")))
        {
            int id = Id(MatchGoldHistory.Get(team, "teamId"));
            if (id is not (100 or 200)) continue;
            if (IsTrue(team, "isPlayerTeam") || Items(MatchGoldHistory.Get(team, "players")).Any(p =>
                IsTrue(p, "isLocalPlayer") || SameAccount(p, local))) yield return id;
        }
    }

    private static bool SameAccount(JsonElement player, JsonElement local) => new[] { "puuid", "riotId" }.Any(key =>
        MatchGoldHistory.Get(local, key).ToString() is { Length: > 0 } value &&
        value.Equals(MatchGoldHistory.Get(player, key).ToString(), StringComparison.OrdinalIgnoreCase));

    internal static int? Find(string path, JsonElement post)
    {
        if (FromPost(post) is int team) return team;
        var teams = Items(MatchGoldHistory.Get(post, "teams")).ToArray();
        if (PostCandidates(post).Any()) return null;
        foreach (string source in new[] { path + "_DraftData.json", path + "_game_context.json", path + "_Audio_game_context.json" })
        try
        {
            if (!File.Exists(source)) continue;
            using var json = JsonDocument.Parse(File.ReadAllText(source));
            var picks = Items(MatchGoldHistory.Get(json.RootElement, "allyPicks")).Select(Id).Order().ToArray();
            if (picks.Length == 0 && MatchGoldHistory.Get(json.RootElement, "roles") is { ValueKind: JsonValueKind.Object } roles)
                picks = roles.EnumerateObject().Select(r => Id(MatchGoldHistory.Get(r.Value, "alliedChampionId"))).Order().ToArray();
            if (picks.Length != 5 || picks.Any(id => id <= 0)) continue;
            var matches = teams.Where(t => picks.SequenceEqual(Items(MatchGoldHistory.Get(t, "players"))
                    .Select(p => Id(MatchGoldHistory.Get(p, "championId"))).Order()))
                .Select(t => Id(MatchGoldHistory.Get(t, "teamId"))).Where(id => id is 100 or 200).Distinct().ToArray();
            if (matches.Length == 1) return matches[0];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }
    private static bool IsTrue(JsonElement item, string key) => MatchGoldHistory.Get(item, key).ValueKind == JsonValueKind.True;
    private static int Id(JsonElement value) => int.TryParse(value.ToString(), out int id) ? id : 0;
    private static IEnumerable<JsonElement> Items(JsonElement item) => item.ValueKind == JsonValueKind.Array ? item.EnumerateArray() : [];
}
