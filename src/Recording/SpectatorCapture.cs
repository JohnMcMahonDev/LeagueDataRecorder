using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League_Data_Recorder;

internal static class SpectatorCapture
{
    internal static JObject? Json(string? value)
    {
        try { return string.IsNullOrWhiteSpace(value) ? null : JObject.Parse(value); }
        catch (JsonException) { return null; }
    }

    private static IEnumerable<JObject> Rows(JToken? value) => value is JArray rows ? rows.OfType<JObject>() : [];
    internal static int? Side(JToken? value) => value?.ToString().ToUpperInvariant() switch
    {
        "100" or "ORDER" or "BLUE" => 100,
        "200" or "CHAOS" or "RED" => 200,
        _ => null
    };
    private static string Text(JObject player, params string[] names) => names
        .Select(name => player.Value<string>(name)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";
    private static double? Number(JToken? value) => value?.Type is JTokenType.Integer or JTokenType.Float &&
        value.Value<double>() is double number && double.IsFinite(number) && number >= 0 ? number : null;

    internal static long? MatchId(JObject? payload)
    {
        foreach (var value in new[] { payload?["gameId"], payload?["dropInSpectateGameId"], (payload?["gameData"] as JObject)?["gameId"] })
            if (long.TryParse(value?.ToString(), out long id) && id > 0) return id;
        return null;
    }

    internal static double? GameTime(JObject? source) => Number((source?["gameData"] as JObject)?["gameTime"]);
    internal static double? PlaybackTime(JObject? source) => Number(source?["time"]);
    internal static JObject? EndEvent(JObject? frame) => Rows((frame?["events"] as JObject)?["Events"])
        .LastOrDefault(e => Text(e, "EventName") == "GameEnd");

    internal static string Coverage(JObject frame)
    {
        var players = Rows(frame["allPlayers"]).ToArray();
        int blue = players.Count(p => Side(p["team"]) == 100), red = players.Count(p => Side(p["team"]) == 200);
        int scored = players.Count(p => p["scores"] is JObject);
        int gold = players.Count(p => DataParseHelper.TotalGold(p).HasValue);
        return $"Spectator data: clock {(GameTime(frame).HasValue ? "available" : "missing")}, roster {blue} blue / {red} red, " +
            $"scores {scored}/{players.Length}, total gold {gold}/{players.Length}, " +
            $"events {(frame["events"]?["Events"] is JArray ? "available" : "missing")}.";
    }

    internal static string BuildPost(GameData game, string? endOfGame, string? matchDetails,
        IReadOnlyDictionary<string, int> championIds)
    {
        long id = game.gameId!.Value;
        int ally = game.spectatorAllyTeam!.Value;
        JObject? root = Json(endOfGame);
        if (root is not null && MatchId(root) == id &&
            Rows(root["teams"]).Where(t => Rows(t["players"]).Any()).Select(t => Side(t["teamId"])).Order().SequenceEqual([100, 200]))
            return ApplyOwnership(root, id, ally, "Post-game stats", partial: false);

        var details = Json(matchDetails);
        var match = details?["info"] as JObject ?? details;
        if (MatchId(match) is long matchId && matchId != id) match = null;
        var participants = Rows(match?["participants"]).ToArray();
        var identities = Rows(match?["participantIdentities"]).ToLookup(p => p.Value<int?>("participantId"));
        if (match is not null && participants.Any(p => Side(p["teamId"]) == 100) && participants.Any(p => Side(p["teamId"]) == 200))
        {
            var teams = new JArray();
            foreach (int side in new[] { 100, 200 })
            {
                var team = Rows(match["teams"]).FirstOrDefault(t => Side(t["teamId"]) == side);
                var roster = new JArray();
                bool? won = Win(team?["win"]);
                foreach (var player in participants.Where(p => Side(p["teamId"]) == side))
                {
                    var fields = (JObject)player.DeepClone();
                    var identity = identities[player.Value<int?>("participantId")].FirstOrDefault()?["player"] as JObject;
                    if (identity is not null)
                        foreach (var property in identity.Properties()) fields[property.Name] ??= property.Value.DeepClone();
                    var stats = fields["stats"] as JObject ?? new JObject();
                    foreach (string stat in new[] { "kills", "deaths", "assists", "totalDamageDealtToChampions", "totalDamageTaken",
                        "totalMinionsKilled", "neutralMinionsKilled", "goldEarned", "visionScore", "win" })
                        if (player[stat] is { } value) stats[stat] ??= value.DeepClone();
                    fields["stats"] = stats;
                    won ??= Win(stats["win"]);
                    roster.Add(fields);
                }
                teams.Add(new JObject
                {
                    ["teamId"] = side, ["players"] = roster, ["isWinningTeam"] = won,
                    ["championBans"] = team?["bans"]?.DeepClone(), ["stats"] = team?.DeepClone()
                });
            }
            return ApplyOwnership(new JObject
            {
                ["teams"] = teams, ["gameLength"] = Number(match["gameDuration"]) is double duration
                    ? duration > 86400 ? duration / 1000 : duration : null,
                ["gameVersion"] = match["gameVersion"]?.DeepClone(), ["mapId"] = match["mapId"]?.DeepClone(),
                ["gameMode"] = match["gameMode"]?.DeepClone(),
                ["endOfGameTimestamp"] = match["gameEndTimestamp"]?.DeepClone()
            }, id, ally, "Match history", partial: false);
        }

        var finalFrame = game.lastSpectatorRoster;
        var end = game.spectatorEndEvent;
        var liveTeams = new JArray();
        foreach (int side in new[] { 100, 200 })
        {
            var players = new JArray();
            foreach (var player in Rows(finalFrame?["allPlayers"]).Where(p => Side(p["team"]) == side))
            {
                string champion = Text(player, "championName", "rawChampionName");
                string championKey = Text(player, "rawChampionName").Replace("game_character_displayname_", "", StringComparison.OrdinalIgnoreCase);
                if (championKey.Length == 0) championKey = champion.Replace(" ", "");
                int championId = championIds.GetValueOrDefault(championKey);
                string name = Text(player, "riotId", "summonerName", "riotIdGameName");
                if (name.Length == 0) name = champion.Length > 0 ? champion : $"Player {players.Count + 1}";
                var scores = player["scores"] as JObject;
                var stats = new JObject
                {
                    ["kills"] = scores?["kills"]?.DeepClone(), ["deaths"] = scores?["deaths"]?.DeepClone(),
                    ["assists"] = scores?["assists"]?.DeepClone(), ["creepScore"] = scores?["creepScore"]?.DeepClone(),
                    ["goldEarned"] = DataParseHelper.TotalGold(player), ["visionScore"] = scores?["wardScore"]?.DeepClone()
                };
                players.Add(new JObject
                {
                    ["riotId"] = name, ["championName"] = champion, ["championId"] = championId > 0 ? championId : null,
                    ["teamId"] = side, ["position"] = player["position"]?.DeepClone(),
                    ["isLocalPlayer"] = false, ["stats"] = stats
                });
            }
            int? winner = Side(end?["WinningTeam"] ?? end?["WinningTeamId"]);
            if (winner is null && Side(end?["Result"]) is int resultSide) winner = resultSide;
            liveTeams.Add(new JObject { ["teamId"] = side, ["players"] = players, ["isWinningTeam"] = winner.HasValue ? winner == side : null });
        }
        return ApplyOwnership(new JObject
        {
            ["teams"] = liveTeams,
            ["gameLength"] = Number(end?["EventTime"]),
            ["gameMode"] = finalFrame?["gameData"]?["gameMode"]?.DeepClone(),
            ["mapId"] = finalFrame?["gameData"]?["mapNumber"]?.DeepClone()
        }, id, ally, finalFrame is null ? "Media only" : "Spectator data", partial: finalFrame is null || end is null || Rows(finalFrame["allPlayers"]).Count() < 10 ||
            (GameTime(finalFrame) ?? -1) < (Number(end?["EventTime"]) ?? 0) - 5);
    }

    private static bool? Win(JToken? token) => token?.ToString().ToLowerInvariant() switch
    {
        "true" or "win" or "1" => true,
        "false" or "fail" or "loss" or "0" => false,
        _ => null
    };

    private static string ApplyOwnership(JObject root, long id, int ally, string source, bool partial)
    {
        root["gameId"] = id;
        root["recordingTeamId"] = ally;
        root["statsSource"] = source;
        root["partialStats"] = partial;
        root.Remove("localPlayer");
        foreach (var team in Rows(root["teams"]))
        {
            team["isPlayerTeam"] = Side(team["teamId"]) == ally;
            foreach (var player in Rows(team["players"])) player.Remove("isLocalPlayer");
        }
        return root.ToString(Formatting.None);
    }
}
