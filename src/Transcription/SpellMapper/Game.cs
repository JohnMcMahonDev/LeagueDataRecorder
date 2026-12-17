using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace League.SpellMapper;

internal record Word(string Raw, string? Speaker, double Start, double End)
{
    public string Text = Game.Normalize(Raw);
    public bool Marker => Raw.StartsWith('[') && Raw.EndsWith(']');
}
internal record Term(string Display, string Family, bool Champion);
internal record Pass(string Name, int Width, int Stride, bool Split, int MaxChars, bool? Champion)
{
    public static Pass[] All => [new("baseline",16,8,true,0,null),new("extended",24,6,false,120,null),
        new("short_champions",6,3,true,0,true),new("short_common",6,3,true,0,false)];
}
internal sealed partial class Game
{
    internal readonly Dictionary<string, Term> terms = [];
    readonly Dictionary<string, HashSet<string>> rules;
    readonly HashSet<int> protect = [];
    readonly Word[] words;
    readonly Mappings map;

    static string[] Tokens(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    static string Stem(string s) => s.EndsWith("'s", StringComparison.Ordinal) ? s[..^2] : s;
    internal static string Normalize(string input)
    {
        string s = input.Replace('’', '\'').ToLowerInvariant().Normalize(NormalizationForm.FormKD);
        s = Regex.Replace(s, @"[^\x00-\x7f]", "");
        return string.Join(" ", Regex.Matches(s, @"[a-z0-9]+(?:['-][a-z0-9]+)*").Select(m => m.Value));
    }
    internal Game(Word[] input, JsonNode? vocabulary, JsonNode? gameContext, string modelDir, CancellationToken ct)
    {
        words = input;
        rules = JsonSerializer.Deserialize<Dictionary<string, HashSet<string>>>(File.ReadAllText(Path.Combine(modelDir, "rules.json")))!;
        HashSet<string> safe = ["trinket", "trinkets", "blue trinket", "red trinket", .. rules["FUNCTION_WORDS"]];
        void Add(string name, string family, bool champion)
        {
            string key = Normalize(name);
            if (key.Length == 0)
                return;
            string display = name == name.ToLowerInvariant() ? Regex.Replace(name, @"(?<![a-z])[a-z]", m => m.Value.ToUpperInvariant()) : name;
            terms.TryAdd(key, new(display, family, champion));
        }
        void Champion(JsonNode? name, JsonNode? aliases)
        {
            string value = (string?)name ?? "", family = Normalize(value);
            if (family.Length == 0)
                return;
            Add(value, family, true);
            foreach (var a in aliases?.AsArray() ?? [])
                Add((string?)a ?? "", family, true);
        }
        if (vocabulary is { } v)
        {
            foreach (var c in v?["champions"]?.AsArray() ?? [])
                Champion(c?["name"], c?["aliases"]);
            foreach (var t in v?["commonTerms"]?.AsArray() ?? [])
                safe.Add(Normalize((string?)t ?? ""));
            foreach (string kind in new[] { "summonerSpells", "items" })
                foreach (var item in v?[kind]?.AsArray() ?? [])
                {
                    safe.Add(Normalize((string?)item?["name"] ?? ""));
                    foreach (var a in item?["aliases"]?.AsArray() ?? [])
                    {
                        var s = Normalize((string?)a ?? "");
                        if (kind != "items" || s.Length >= 2)
                            safe.Add(s);
                    }
                }
        }
        if (gameContext != null)
            foreach (var role in gameContext["roles"]?.AsObject() ?? new JsonObject())
                foreach (string side in new[] { "alliedChampion", "opposingChampion" })
                    Champion(role.Value?[side], role.Value?[side + "Aliases"]);
        if (terms.Count == 0)
            throw new InvalidDataException("No champion names. Keep the matching transcription or game context JSON beside this transcript.");
        foreach (string name in rules["COMMON_TERMS"])
            Add(name, Normalize(name), false);
        safe.UnionWith(terms.Keys);
        int max = safe.Max(t => Tokens(t).Length);
        foreach (var group in Groups(true))
            for (int i = 0; i < group.Count; i++)
            {
                string phrase = "";
                for (int j = i; j < Math.Min(group.Count, i + max); j++)
                {
                    phrase += (j == i ? "" : " ") + Stem(group[j].Token);
                    if (safe.Contains(phrase))
                        for (int k = i; k <= j; k++)
                            protect.Add(group[k].Index);
                }
            }
        map = new Mappings(modelDir, terms.Keys, ct);
    }

    IEnumerable<List<(string Token, int Index)>> Groups(bool split)
    {
        List<(string, int)> group = [];
        Word? prev = null;
        for (int i = 0; i < words.Length; i++)
        {
            Word w = words[i];
            if (w.Marker || prev != null && ((split && prev.Speaker != w.Speaker) || w.Start - prev.End > 2))
            {
                if (group.Count > 0)
                    yield return group;
                group = [];
                prev = null;
            }
            if (w.Marker)
                continue;
            foreach (string t in Tokens(w.Text))
                group.Add((t, i));
            prev = w;
        }
        if (group.Count > 0)
            yield return group;
    }

    public List<Window> Prepare(Pass pass, CancellationToken ct)
    {
        var index = new Retrieval(terms.Where(k => pass.Champion == null || pass.Champion == k.Value.Champion).Select(k => k.Key), map, pass.Name == "baseline");
        Dictionary<string, List<int[]>> occurrences = [];
        foreach (var group in Groups(pass.Split))
            for (int start = 0; start < group.Count;)
            {
                var part = group.GetRange(start, Math.Min(pass.Width, group.Count - start));
                if (pass.MaxChars > 0)
                    while (part.Count > 1 && part.Sum(x => x.Token.Length + 1) > pass.MaxChars + 1)
                        part.RemoveAt(part.Count - 1);
                string t = string.Join(" ", part.Select(x => x.Token));
                if (!occurrences.TryGetValue(t, out var list))
                    list = occurrences[t] = [];
                List<int> locations = [];
                foreach (var x in part)
                {
                    if (locations.Count > 0)
                        locations.Add(-1);
                    locations.AddRange(Enumerable.Repeat(x.Index, x.Token.Length));
                }
                list.Add(locations.ToArray());
                if (start + part.Count >= group.Count)
                    break;
                start += Math.Min(pass.Stride, part.Count);
            }
        List<Window> result = [];
        foreach (var (text, locations) in occurrences)
        {
            ct.ThrowIfCancellationRequested();
            var options = index.Find(text);
            if (options != null)
                result.Add(new(text, options, locations));
        }
        return result;
    }
}
