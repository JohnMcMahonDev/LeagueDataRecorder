using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using static League_Data_Recorder.OpGgResponse;

namespace League_Data_Recorder;

internal readonly record struct DraftWinRate(int Wins, int Games)
{
    internal double Rate => (double)Wins / Games;
    internal double Shrink(double baseline, int prior) => (Wins + baseline * prior) / (Games + prior);
    public override string ToString() => $"{Rate:P1} · {Wins}–{Games-Wins}";
    internal static DraftWinRate? From(int? wins, int? games) =>
        wins is >= 0 && games is > 0 && wins <= games ? new(wins.Value, games.Value) : null;
}

internal sealed record PublicChampion(string Name, DraftWinRate Record);
internal sealed record PublicRole(string Name, int Games);
internal sealed record PublicPlayer(string Account, string Rank, DraftWinRate? Solo, PublicChampion[] Champions)
{
    internal PublicRole[] Roles { get; init; } = [];
    internal bool HasSeasonRoles { get; init; }
}
internal sealed record PublicLane(DraftWinRate? Champion, DraftWinRate? Matchup, string Patch, DraftWinRate? Duo = null)
{
    // Use the same integer-count role table for both sides whenever available.
    internal PublicLane WithRoleRate(DraftWinRate? roleRate) => this with { Champion = roleRate ?? Champion };
}

internal static class OpGgDraftStats
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(22) };
    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, PublicRole[] Roles)> SeasonCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim Requests = new(2, 2);
    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, JsonElement Payload)> Cache = new();
    private static int sequence;

    internal static string ChampionCode(string name)
    {
        // The service accepts champion labels in uppercase snake case.
        return OpGg.Slug(name) switch
        {
            "wukong" => "WUKONG", "nunu" => "NUNU_AND_WILLUMP", "renata" => "RENATA_GLASC",
            "kaisa" => "KAI_SA", "khazix" => "KHA_ZIX", "kogmaw" => "KOG_MAW",
            "velkoz" => "VEL_KOZ", "belveth" => "BEL_VETH", "reksai" => "REK_SAI",
            "chogath" => "CHO_GATH", "ksante" => "K_SANTE", "leesin" => "LEE_SIN",
            "drmundo" => "DR_MUNDO", "missfortune" => "MISS_FORTUNE", "twistedfate" => "TWISTED_FATE",
            "jarvaniv" => "JARVAN_IV", "xinzhao" => "XIN_ZHAO", "masteryi" => "MASTER_YI",
            "aurelionsol" => "AURELION_SOL", "tahmkench" => "TAHM_KENCH",
            _ => Regex.Replace(name.Trim(), @"[^a-zA-Z0-9]+", "_").Trim('_').ToUpperInvariant()
        };
    }

    internal static async Task<PublicPlayer> PlayerAsync(string account, string region, CancellationToken token)
    {
        var player = await ProfileAsync(account, region, token).ConfigureAwait(false);
        try
        {
            var roles = await SeasonRolesAsync(account, region, token).ConfigureAwait(false);
            if (roles.Length > 0) return player with { Roles = roles, HasSeasonRoles = true };
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("OP.GG season roles unavailable. " + ex.Message);
        }

        var id = account.Split('#', 2);
        try
        {
            var history = await CallAsync("lol_list_summoner_matches", new
            {
                game_name = id[0].Trim(), tag_line = id[1], region = region.ToUpperInvariant(), limit = 20,
                desired_output_fields = new[]
                {
                    "data.game_history[].game_type", "data.game_history[].participants[].position",
                    "data.game_history[].participants[].summoner.{game_name,tagline}"
                },
                client_app = "LeagueDataRecorder"
            }, token).ConfigureAwait(false);
            return player with { Roles = ReadRoles(history, account) };
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("OP.GG recent roles unavailable. " + ex.Message);
            return player;
        }
    }

    internal static async Task<PublicPlayer> ProfileAsync(string account, string region, CancellationToken token)
    {
        var id = account.Split('#', 2);
        var profile = await CallAsync("lol_get_summoner_profile", new
        {
            game_name = id[0].Trim(), tag_line = id[1], region = region.ToUpperInvariant(),
            desired_output_fields = new[]
            {
                "data.summoner.{game_name,tagline}", "data.summoner.league_stats[].game_type",
                "data.summoner.league_stats[].match_record.{win,lose}", "data.summoner.league_stats[].tier_info.{tier,division}",
                "data.summoner.ranked_most_champions.my_champion_stats[].{champion_name,play,win}"
            },
            client_app = "LeagueDataRecorder"
        }, token).ConfigureAwait(false);
        return ReadPlayer(profile, account);
    }

    private static async Task<PublicRole[]> SeasonRolesAsync(string account, string region, CancellationToken token)
    {
        string profile = OpGg.Player(account, region) ?? throw new InvalidDataException("A full Riot ID is required.");
        await Requests.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (SeasonCache.TryGetValue(profile, out var saved) && now - saved.At < TimeSpan.FromMinutes(30))
                return saved.Roles;
            using var request = new HttpRequestMessage(HttpMethod.Get, profile + "/style?queue_type=SOLORANKED");
            request.Headers.Accept.ParseAdd("text/html");
            request.Headers.AcceptLanguage.ParseAdd("en-US");
            request.Headers.UserAgent.ParseAdd("LeagueDataRecorder/1.0");
            using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var roles = ReadSeasonRoles(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            foreach (var old in SeasonCache.Where(item => now - item.Value.At >= TimeSpan.FromMinutes(30)))
                SeasonCache.TryRemove(old.Key, out _);
            if (roles.Length > 0 && SeasonCache.Count < 128) SeasonCache[profile] = (now, roles);
            return roles;
        }
        finally { Requests.Release(); }
    }

    internal static PublicRole[] ReadSeasonRoles(string html)
    {
        const string heading = ">Role share<";
        int start = html.IndexOf(heading, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return [];
        // The public Style page puts the exact season counts in the role-share tooltips.
        int end = html.IndexOf("</section>", start, StringComparison.OrdinalIgnoreCase);
        int length = end > start ? Math.Min(end - start, 24000) : Math.Min(html.Length - start, 24000);
        var roles = new Dictionary<string, int>();
        foreach (Match attribute in Regex.Matches(html.Substring(start, length), @"data-tooltip-html=""([^""]+)"""))
        {
            string tooltip = WebUtility.HtmlDecode(attribute.Groups[1].Value);
            var stats = Regex.Match(tooltip,
                @"<div[^>]*>\s*(Top|Jungle|Middle|Mid|Bottom|ADC|Support)\s*</div>.*?\bPick share</span>.*?\bGames</span>\s*<strong[^>]*>\s*([0-9,]+)\s*G\s*</strong>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!stats.Success || !int.TryParse(stats.Groups[2].Value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out int games)) continue;
            string? role = Position(stats.Groups[1].Value);
            if (role != null) roles.TryAdd(role, games);
        }
        return roles.Where(pair => pair.Value > 0).Select(pair => new PublicRole(pair.Key, pair.Value))
            .OrderByDescending(role => role.Games).ToArray();
    }

    private static string? Position(string position) => position.ToUpperInvariant() switch
    {
        "TOP" => "Top", "JUNGLE" => "Jungle", "MID" or "MIDDLE" => "Mid",
        "ADC" or "BOTTOM" => "ADC", "SUPPORT" or "UTILITY" => "Support", _ => null
    };

    internal static PublicRole[] ReadRoles(JsonElement payload, string account)
    {
        return Items(Get(Get(payload, "data"), "game_history"))
            .Where(g => Text(g, "game_type") == "SOLORANKED")
            .Select(g => Items(Get(g, "participants")).FirstOrDefault(p =>
            {
                var summoner = Get(p, "summoner");
                string riotId = $"{Text(summoner, "game_name")}#{Text(summoner, "tagline")}";
                return riotId.Equals(account, StringComparison.OrdinalIgnoreCase);
            }))
            .Select(p => Position(Text(p, "position")))
            .OfType<string>().GroupBy(role => role)
            .Select(g => new PublicRole(g.Key, g.Count())).OrderByDescending(role => role.Games).ToArray();
    }

    internal static PublicPlayer ReadPlayer(JsonElement payload, string account)
    {
        var summoner = Get(Get(payload, "data"), "summoner");
        if (summoner.ValueKind != JsonValueKind.Object || Text(summoner, "game_name").Length == 0)
            throw new InvalidDataException("OP.GG could not find this Riot ID.");
        var solo = Items(Get(summoner, "league_stats")).FirstOrDefault(x => Text(x, "game_type") == "SOLORANKED");
        var tier = Get(solo, "tier_info");
        string rank = $"{Text(tier, "tier")} {Count(tier, "division")}".Trim();
        var record = Get(solo, "match_record");
        int? wins = Count(record, "win") ?? Count(solo, "win"), losses = Count(record, "lose") ?? Count(solo, "lose");
        var champions = Items(Get(Get(summoner, "ranked_most_champions"), "my_champion_stats"))
            .Select(c => (Name: Text(c, "champion_name"), Record: DraftWinRate.From(Count(c, "win"), Count(c, "play"))))
            .Where(c => c.Name.Length > 0 && c.Record.HasValue)
            .Select(c => new PublicChampion(c.Name, c.Record!.Value))
            .OrderByDescending(c => c.Record.Games).ToArray();
        return new(account, rank, DraftWinRate.From(wins, wins + losses), champions);
    }

    // One role table supplies both sides, with integer W/G counts instead
    // of the rounded win rates in compact champion summaries.
    internal static async Task<Dictionary<(string Role, string Pick), DraftWinRate>> MetaAsync(CancellationToken token)
    {
        var payload = await CallAsync("lol_list_lane_meta_champions", new
        {
            position = "all",
            desired_output_fields = LaneMatchups.Roles.Select(r => "data.positions." + r.ToLowerInvariant() +
                "[].{champion,play,win}").ToArray(),
            client_app = "LeagueDataRecorder"
        }, token).ConfigureAwait(false);
        return ReadMeta(payload);
    }

    internal static Dictionary<(string Role, string Pick), DraftWinRate> ReadMeta(JsonElement payload)
    {
        var records = new Dictionary<(string, string), DraftWinRate>();
        var positions = Get(Get(payload, "data"), "positions");
        foreach (var role in LaneMatchups.Roles)
        foreach (var row in Items(Get(positions, role.ToLowerInvariant())))
        {
            var key = OpGg.Slug(Text(row, "champion"));
            if (key.Length > 0 && DraftWinRate.From(Count(row, "win"), Count(row, "play")) is { } rate)
                records[(role, key)] = rate;
        }
        return records;
    }

    internal static async Task<DraftWinRate?> DuoAsync(string carry, string support, CancellationToken token)
    {
        var payload = await CallAsync("lol_get_champion_synergies", new
        {
            champion = ChampionCode(carry), my_position = "adc", synergy_position = "support",
            desired_output_fields = new[] { "data.synergies[].{champion_name,synergy_champion_name,play,win,position,synergy_position}" },
            client_app = "LeagueDataRecorder"
        }, token).ConfigureAwait(false);
        return ReadDuo(payload, carry, support);
    }

    internal static DraftWinRate? ReadDuo(JsonElement payload, string carry, string support)
    {
        var row = Items(Get(Get(payload, "data"), "synergies")).FirstOrDefault(r =>
            Position(Text(r, "position")) == "ADC" && Position(Text(r, "synergy_position")) == "Support" &&
            OpGg.Slug(Text(r, "champion_name")) == OpGg.Slug(carry) &&
            OpGg.Slug(Text(r, "synergy_champion_name")) == OpGg.Slug(support));
        return DraftWinRate.From(Count(row, "win"), Count(row, "play"));
    }

    internal static async Task<PublicLane> LaneAsync(string champion, string role, string opponent, CancellationToken token)
    {
        var payload = await CallAsync("lol_get_lane_matchup_guide", new
        {
            my_champion = ChampionCode(champion), opponent_champion = ChampionCode(opponent),
            position = role.ToLowerInvariant(), client_app = "LeagueDataRecorder"
        }, token).ConfigureAwait(false);
        if (Text(payload, "my_champion") is { Length: > 0 } from && OpGg.Slug(from) != OpGg.Slug(champion))
            throw new InvalidDataException("OP.GG returned a different champion.");
        return ReadLane(payload, role, opponent);
    }

    internal static PublicLane ReadLane(JsonElement payload, string position, string? opponent)
    {
        var data = Get(payload, "data");
        if (Position(Text(payload, "position")) is string actual && actual != position)
            return new(null, null, "");
        var positions = Items(Get(Get(data, "summary"), "positions"));
        var lane = positions.FirstOrDefault(x => Position(Text(x, "name")) == position);
        var stats = Get(lane, "stats");
        DraftWinRate? champion = null;
        if (Count(stats, "play") is > 0 and int games && Get(stats, "win_rate") is { ValueKind: JsonValueKind.Number } rate
            && rate.TryGetDouble(out double wr) && wr is >= 0 and <= 1)
            champion = DraftWinRate.From((int)Math.Round(games * wr), games);

        var opponentKey = OpGg.Slug(opponent ?? "");
        var matchup = Items(Get(data, "counters")).Concat(Items(Get(lane, "counters")))
            .FirstOrDefault(x => opponentKey.Length > 0 && OpGg.Slug(Text(x, "champion_name")) == opponentKey);
        var matchupRecord = DraftWinRate.From(Count(matchup, "win"), Count(matchup, "play"));
        var trend = Get(Get(data, "trends"), "win");
        string patch = trend.ValueKind == JsonValueKind.Array
            ? Items(trend).Select(t => Text(t, "version")).FirstOrDefault(v => v.Length > 0) ?? ""
            : Text(trend, "version");
        return new(champion, matchupRecord, patch);
    }

    private static async Task<JsonElement> CallAsync(string tool, object arguments, CancellationToken token)
    {
        string key = tool + JsonSerializer.Serialize(arguments);
        await Requests.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (Cache.TryGetValue(key, out var cached) && now - cached.At < TimeSpan.FromMinutes(30)) return cached.Payload;
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://mcp-api.op.gg/mcp");
            request.Headers.Accept.ParseAdd("application/json, text/event-stream");
            request.Content = JsonContent.Create(new
            {
                jsonrpc = "2.0", id = Interlocked.Increment(ref sequence), method = "tools/call",
                @params = new { name = tool, arguments }
            });
            using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var doc = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: token).ConfigureAwait(false)
                ?? throw new InvalidDataException("OP.GG returned an empty response.");
            var payload = Data(doc.RootElement);
            foreach (var old in Cache.Where(item => now - item.Value.At >= TimeSpan.FromMinutes(30)))
                Cache.TryRemove(old.Key, out _);
            if (Cache.Count < 256) Cache[key] = (now, payload);
            return payload;
        }
        finally { Requests.Release(); }
    }
}
