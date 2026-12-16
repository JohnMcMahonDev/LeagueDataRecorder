using System.Text.RegularExpressions;

namespace League_Data_Recorder;

internal static class OpGg
{
    internal static readonly string[] Regions = ["na", "euw", "eune", "kr", "br", "jp", "lan", "las", "oce", "tr", "ru", "vn", "sea", "tw", "me"];
    internal static string? PlatformRegion(string? platform) => platform?.Trim().ToUpperInvariant() switch
    {
        "NA" or "NA1" => "na", "EUW" or "EUW1" => "euw", "EUNE" or "EUN" or "EUN1" => "eune",
        "KR" => "kr", "JP" or "JP1" => "jp", "BR" or "BR1" => "br", "LA1" or "LAN" => "lan",
        "LA2" or "LAS" => "las", "OCE" or "OC1" => "oce", "TR" or "TR1" => "tr", "RU" => "ru",
        "VN" or "VN2" => "vn", "TW" or "TW2" => "tw", "ME" or "ME1" => "me",
        "SG" or "SG2" or "PH" or "PH2" or "TH" or "TH2" or "SEA" => "sea",
        _ => null
    };
    private static string Region(string? region) => Regions.Contains(region) ? region! : "na";
    internal static string RosterRegion(string value, string fallback)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) || Roster(value).Length == 0) return fallback;
        return PlatformRegion(uri.Segments.Last().Trim('/')) ?? PlatformRegion(Query(uri, "region")) ?? fallback;
    }

    internal static string[] Roster(string value)
    {
        if (Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri))
        {
            if (uri.Scheme != Uri.UriSchemeHttps || uri.Host is not ("op.gg" or "www.op.gg") ||
                !uri.Segments.Any(seg => seg.Trim('/').Equals("multisearch", StringComparison.OrdinalIgnoreCase))) return [];
            value = Query(uri, "summoners");
        }
        return value.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => Regex.IsMatch(s, @"^[^#/?&]{1,40}#[\p{L}\p{N}]{1,8}$"))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray();
    }
    private static string Query(Uri uri, string name) =>
        System.Net.WebUtility.UrlDecode(uri.Query.TrimStart('?').Split('&')
            .FirstOrDefault(entry => entry.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..] ?? "");

    internal static string? Player(string account, string region)
    {
        var id = Roster(account).FirstOrDefault();
        return id == null ? null : $"https://op.gg/lol/summoners/{Region(region)}/" + Uri.EscapeDataString(id.Replace('#','-'));
    }
    internal static string Slug(string champion)
    {
        string key = new(champion.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        return key switch
        {
            "monkeyking" => "wukong", "nunuandwillump" or "nunuwillump" => "nunu", "renataglasc" => "renata",
            "unknownmatchup" or "" => "", _ => key.StartsWith("champion") ? "" : key
        };
    }
    internal static string? Champion(string champion, string role, string? opponent = null, string? region = null)
    {
        string key = Slug(champion), other = Slug(opponent ?? "");
        if (key == "" || opponent != null && other == "") return null;
        string lane = role switch { "Top" => "/top", "Jungle" => "/jungle", "Mid" => "/mid", "ADC" => "/adc", "Support" => "/support", _ => "" };
        var url = $"https://op.gg/lol/champions/{key}/" + (opponent == null ? "build" + lane : $"counters{lane}?target_champion={other}");
        return region == null ? url : url + (opponent == null ? "?" : "&") + "region=" + (region == "global" ? "global" : Region(region));
    }
}

internal static class DraftResearch
{
    internal static AnalysisPlayerGame[] Allies(IEnumerable<AnalysisTeamGame> games, string team) =>
        games.Where(g => g.IsPlayerTeam == true && g.TeamKey == team).SelectMany(g => g.Players).ToArray();

    internal static IReadOnlyDictionary<string, PublicPlayer> AssignRoster(IReadOnlyList<PublicPlayer> roster)
    {
        var placements = new Dictionary<string, PublicPlayer>(SuggestEnemyLanes(roster));
        var remaining = roster.Where(p => !placements.Values.Contains(p)).ToArray();
        foreach (var (role, player) in LaneMatchups.Roles.Where(r => !placements.ContainsKey(r)).Zip(remaining))
            placements[role] = player;
        return placements;
    }

    internal static IReadOnlyDictionary<string, PublicPlayer> SuggestEnemyLanes(IReadOnlyList<PublicPlayer> roster)
    {
        var current = new Dictionary<string, PublicPlayer>();
        var best = new Dictionary<string, PublicPlayer>();
        double bestScore = 0;
        void Assign(int index, double score)
        {
            if (index == roster.Count)
            {
                if (score > bestScore)
                {
                    bestScore = score;
                    best = new(current);
                }
                return;
            }
            var player = roster[index];
            // Use role share so a high-volume flex player does not crowd a specialist out of their main.
            double sample = player.Roles.Sum(role => role.Games) + 10d;
            foreach (var role in player.Roles)
            {
                if (!current.TryAdd(role.Name, player)) continue;
                Assign(index + 1, score + role.Games / sample);
                current.Remove(role.Name);
            }
            Assign(index + 1, score);
        }
        Assign(0, 0);
        return best;
    }
}
