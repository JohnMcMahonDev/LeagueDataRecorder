using System.Text.RegularExpressions;

namespace League_Data_Recorder;

internal static class LocalLeagueTerms
{
    internal static string PathName => Path.Combine(PreferenceFiles.SettingsRoot, "team-vocabulary.txt");
    internal static string Read()
    {
        try { return File.Exists(PathName) ? File.ReadAllText(PathName) : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
    private static IEnumerable<string> Lines(string value) => value.Replace("\r", "").Split('\n')
        .Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith('#'));
    internal static string[] Hints => Lines(Read()).Where(x => !x.Contains('=')).ToArray();
    internal static void Save(string text, LeagueAliasCatalog catalog)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in Lines(text))
        {
            var parts = line.Split('=', StringSplitOptions.TrimEntries);
            if (parts.Length > 2 || parts.Any(p => p.Length > 48 || !p.Any(char.IsLetter)))
                throw new ArgumentException("Use one short term or a pair such as Rakahn = Rakan per line.");
            if (parts.Length == 1) continue;
            var champ = catalog.Champion(null, parts[1]);
            if (champ is null || !champ.Name.Equals(parts[1], StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Use the full champion name after = in " + line);
            string key = LeagueAliasCatalog.Key(parts[0]);
            if (key.Length < 3 || !seen.Add(key) || key == LeagueAliasCatalog.Key(champ.Name) ||
                catalog.Champion(null, parts[0]) is { } other && other.Id != champ.Id ||
                catalog.Summoner(null, parts[0]) != null || catalog.CommonTerms.Any(term => LeagueAliasCatalog.Key(term) == key) ||
                Regex.IsMatch(key, @"^(?:top|bot|mid|adc|sup|supp|jungler|ult|mia|summs|roam|timer|used|down|now|ready|just|yes|okay|the|there|here|they|our|their|your|you|and|that|she|has|have|his|her|him|are|this|not|will|for|can|with|missing|support|jungle|enemy)$", RegexOptions.IgnoreCase))
                throw new ArgumentException("Use a unique, distinctive spelling in " + line);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        string temp = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, text); File.Move(temp, PathName, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static readonly Dictionary<string, string[]> Variants = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Viktor"] = ["Victor"],
        ["Nautilus"] = ["Naulus", "Nautilis", "Nautalus"],
        ["Rakan"] = ["Khan", "Rekon", "Rakana", "Rakahn", "Rakon"],
        ["Maokai"] = ["Maoqai", "MaoKao", "Mao guy", "Mao Kai", "Maukai"],
        ["Shyvana"] = ["Shivana", "Shyvanna", "Shivanna"],
        ["Ahri"] = ["Ari", "Ahrie"],
        ["Alistar"] = ["Alistair", "Allistar", "Alister"],
        ["Jhin"] = ["Jin"],
        ["Leona"] = ["Leon"],
        ["Varus"] = ["Pharah", "Varys"],
        ["Jarvan IV"] = ["Jarvin", "J four", "J 4", "Jarvan four", "J4"],
        ["Aatrox"] = ["A trox", "Atrox", "Traux"],
        ["Sylas"] = ["Silas"],
        ["Kha'Zix"] = ["Kazix", "Kha Zicks"],
        ["Xin Zhao"] = ["Xin Zao", "Xin Jao"],
        ["Syndra"] = ["Sindra"],
        ["Orianna"] = ["Arianna"],
        ["Vayne"] = ["Vain"]
    };
    // Read once per analysis or transcription. A saved spelling can replace a built-in variant.
    internal static Dictionary<string, string[]> Spellings()
    {
        var pairs = Lines(Read()).Select(line => line.Split('=', StringSplitOptions.TrimEntries))
            .Where(p => p.Length == 2 && p[0].Length is >= 3 and <= 48 && p[1].Length is >= 1 and <= 48)
            .ToArray();
        var custom = pairs.Select(p => p[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Variants.SelectMany(entry => entry.Value.Where(a => !custom.Contains(a))
                .Select(a => (Champion: entry.Key, Alias: a)))
            .Concat(pairs.Select(p => (Champion: p[1], Alias: p[0])))
            .GroupBy(pair => pair.Champion, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(pair => pair.Alias)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    internal static bool Cue(string s) => Regex.IsMatch(s,
        @"\b(?:m[ .-]*i[ .-]*a|miya|missing|disappeared|off the map|left lane|shows?|showing|seen?|vision|where|here|there|rotat(?:e|ing)|roam(?:s|ing)?|coming|heading|moving|walking|flanking|pathing|basing|river|raptors|krugs|gromp|grubs|scuttle|dragon|drake|drag|baron|bot(?:tom|side)?|mid|top(?:side)?|jg|jungle|gank(?:ing)?|flash(?:ed|es|ing)?|tp(?:'?[ds]|ing)?|teleport|ignite|exhaust|barrier|ghost(?:ed)?|cleanse|smite|heal|summs?|sums?|ult(?:imate|i|ing|ed|s)?|[qwer](?:'d|ed|ing)?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static IEnumerable<TranscriptCorrectionRule> Rules(LeagueMatchVocabulary? match)
    {
        if (match is null) yield break;
        var spellings = Spellings();
        foreach (var c in match.Champions)
        {
            var forms = (spellings.GetValueOrDefault(c.Name) ?? []).Except(c.Terms, StringComparer.OrdinalIgnoreCase).ToArray();
            if (forms.Length > 0) yield return new TranscriptCorrectionRule
            {
                Canonical = c.Name,
                Aliases = [.. forms],
                CatalogKind = "call spelling",
                FromAliasCatalog = true,
                CorrectionReason = "Champion on this roster with a nearby League call cue."
            };
        }
    }
}
