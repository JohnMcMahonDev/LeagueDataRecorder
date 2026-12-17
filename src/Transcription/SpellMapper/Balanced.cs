using System.Text.RegularExpressions;

namespace League.SpellMapper;

internal sealed partial class Game
{
    static int Distance(string a, string b)
    {
        int[] prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int[] next = new int[b.Length + 1];
            next[0] = i;
            for (int j = 1; j <= b.Length; j++)
                next[j] = Math.Min(Math.Min(next[j - 1], prev[j]) + 1, prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            prev = next;
        }
        return prev[^1];
    }
    static double Difference(string a, string b) => (double)Distance(a, b) / Math.Max(a.Length, b.Length);
    string? Spelling(string source, string predicted)
    {
        var best = terms.Where(t => t.Value.Family == terms[predicted].Family && Tokens(t.Key).Length == Tokens(source).Length)
            .Select(k => k.Key).OrderBy(k => Distance(source, k)).ThenBy(k => k != predicted).ThenBy(k => k, StringComparer.Ordinal).FirstOrDefault();
        return best == null || best != predicted && Difference(source, best) > .5 ? null : best;
    }
    string Original(Proposal p) => string.Join(" ", words[p.First..(p.Last + 1)].Select(w => w.Raw));

    Proposal Repair(Proposal p)
    {
        if (p.First == p.Last || p.Last - p.First > 2)
            return p;
        string source = Normalize(Original(p)), stem = Stem(source);
        if (p.Original != source && p.Original != stem)
            return p;
        var direct = Spelling(stem, p.Target);
        if (direct != null && (double)Distance(stem, direct) / Math.Max(source.Length, direct.Length) <= .35)
            return p;
        List<(double Score, double Dist, int Index, string Term)> options = [];
        for (int i = p.First; i <= p.Last; i++)
        {
            string old = words[i].Text, s = Stem(old);
            if (protect.Contains(i) || s.Length < 3 || s.Contains(' '))
                continue;
            string? target = Spelling(s, p.Target);
            if (target == null || s == target || Difference(s, target) > .4)
                continue;
            double score = map.Score(target + old[s.Length..], old);
            if (score >= -1.5)
                options.Add((score, Difference(s, target), i, target));
        }
        var ranked = options.OrderByDescending(k => k.Score).ThenBy(k => k.Dist).ToArray();
        if (ranked.Length == 0 || ranked.Length > 1 && ranked[0].Score - ranked[1].Score < .4)
            return p;
        int pos = ranked[0].Index;
        return p with
        {
            First = pos,
            Last = pos,
            Target = ranked[0].Term,
            Original = words[pos].Text,
            Repaired = true
        };
    }

    // Symmetric inflection and prefix exclusions from NVIDIA NeMo 1.23.
    static bool Banned(string a, string b)
    {
        (string, string)[] endings = [("s'","'s"),("s","'s"),("s","s'"),("ies","y's"),("ies","y"),(" is","'s"),
            ("'s",""),("e","ed"),("s","ed"),("es","ed"),("ed",""),("ing",""),("er",""),("ed","ing"),
            ("e","ing"),("ion","ing"),("ment","ing"),("ers","ing"),("ate","ity"),("ion","ed"),("ion","e"),
            ("ntal","nt"),("nal","n"),("ntly","nt"),("ery","erer"),("er","erer"),("bly","ble"),("bly","bility"),
            ("l","lly"),("e","ely"),("a","an")];
        bool OneWay(string src, string dst)
        {
            if (src == dst + "s" && !src.EndsWith("ss", StringComparison.Ordinal))
                return true;
            foreach (var (x, y) in endings)
                if (src.EndsWith(x, StringComparison.Ordinal) && dst.EndsWith(y, StringComparison.Ordinal) &&
                    src[..(src.Length - x.Length)] == dst[..(dst.Length - y.Length)])
                    return true;
            return src == "re" + dst || src == "un" + dst || src == "dis" + dst || src == "out" + dst;
        }
        return OneWay(a, b) || OneWay(b, a);
    }
    List<string> Side(int pos, int step)
    {
        List<string> result = [];
        bool Stop(int i) => Regex.IsMatch(words[i].Raw, @"[.!?]$");
        if (step > 0 && Stop(pos))
            return result;
        for (int d = 1; d <= 3; d++)
        {
            int j = pos + step * d;
            if (j < 0 || j >= words.Length)
                break;
            Word w = words[j];
            int left = Math.Min(j, j - step);
            if (w.Speaker != words[pos].Speaker || w.Marker || words[left + 1].Start - words[left].End > 2 ||
               step < 0 && Stop(j) || Tokens(w.Text).Length != 1)
                break;
            result.Add(w.Text);
            if (step > 0 && Stop(j))
                break;
        }
        return result;
    }
    bool Status(string s) => rules["STATUS_WORDS"].Contains(s);
    bool Active(string s) => Status(s) || rules["ACTIVITY_WORDS"].Contains(s);
    (bool Cue, bool Repeated) NameSlot(int i)
    {
        string l = Side(i, -1).FirstOrDefault() ?? "";
        var right = Side(i, 1);
        string r = right.FirstOrDefault() ?? "";
        if (l is "am" or "is" or "are" or "was" or "were" or "be" or "been" or "being" or "get" or "gets" or "got" or "getting"
            or "i" or "you" or "he" or "she" or "it" or "we" or "they" or "already" or "still"
            || r is "it" or "them" or "him" or "her" or "us" or "me" or "on" or "in" or "out" or "up" or "down")
            return (false, false);
        bool here = r is "here" or "there", repeat = false;
        if (here)
            for (int j = Math.Max(0, i - 6); j < Math.Min(words.Length, i + 7); j++)
                if (j != i && words[j].Speaker == words[i].Speaker && Math.Abs(words[j].Start - words[i].Start) <= 6 &&
                    words[j].Text == words[i].Text && Side(j, 1).FirstOrDefault() == r)
                {
                    repeat = true;
                    break;
                }
        return (Active(r) || rules["TACTICAL_VERBS"].Contains(l) || repeat || here && l == "" ||
            (r is "is" or "was" or "has" or "have" or "will" or "can" or "should" or "might") && right.Count > 1 && Active(right[1]), repeat);
    }

    string? Rescue(Proposal p, string source, string final, bool banned, double score)
    {
        if (!terms[p.Target].Champion || p.First != p.Last || p.Repaired || source.Contains(' ') || final.Contains(' ') ||
            rules["FUNCTION_WORDS"].Contains(Stem(source)) || p.ModelTarget != Stem(final) || Difference(source, final) > .5)
            return null;
        var (cue, repeat) = NameSlot(p.First);
        var r = Side(p.First, 1);
        bool tactical = r.Count >= 3 && (r[0] is "has" or "have" or "had" or "is" or "was" or "will" or "can") &&
            (r[1] is "no" or "not" or "never") && Status(r[2]);
        if (!cue && !tactical)
            return null;
        bool consensus = p.Votes >= 2 && p.Passes.Count >= 2;
        if (banned)
        {
            bool Inflected(string s) => s.EndsWith("ed", StringComparison.Ordinal) || s.EndsWith("ing", StringComparison.Ordinal);
            if (!Inflected(source) || Inflected(final) || score < -1.7)
                return null;
            if (consensus && p.Probability >= .35 && p.Support >= .5 || repeat && p.Probability >= .7 && p.Support >= .8)
                return "grammar_name_slot";
        }
        else if (consensus && score >= -2.2)
        {
            if (p.Probability >= .8 && p.Support >= .8)
                return "strong_neural_dp_exception";
            if (tactical && !rules["COMMON_ENGLISH"].Contains(Stem(source)) && !rules["ORDINARY_GRAMMAR"].Contains(Stem(source))
                && p.Probability >= .5 && p.Support >= .5 && Difference(source, final) <= .4)
                return "rare_word_explicit_status_dp_exception";
        }
        return null;
    }
    bool PassesGates(Proposal p, string stem, string target, double dp, string? rule)
    {
        if (dp < -1.5 && (!p.Native && p.Votes < 2 || p.Support < .5 && p.Probability < .5))
            return false;
        if (p.First == p.Last)
        {
            string s = words[p.First].Text;
            var left = Side(p.First, -1);
            string l = left.FirstOrDefault() ?? "", r = Side(p.First, 1).FirstOrDefault() ?? "";
            if (s == "like" && (r.Length > 0 && r.All(char.IsDigit) || rules["FUNCTION_WORDS"].Contains(r) ||
                r.EndsWith("ly", StringComparison.Ordinal) || words[p.First].Raw.EndsWith(',')))
                return false;
            if (s == "luck" && ((l is "good" or "bad" or "best" or "no" or "any" or "some" or "much" or "enough") ||
                l == "have" && left.ElementAtOrDefault(1) == "to"))
                return false;
        }
        foreach (var (x, y) in Tokens(stem).Zip(Tokens(target)))
            if (x != y && (rules["ORDINARY_GRAMMAR"].Contains(x) || x.All(char.IsDigit)))
                return false;
        if (stem.Contains(' ') || !rules["COMMON_ENGLISH"].Contains(stem))
            return true;
        if (Distance(stem, target) <= 1 && (dp >= -1 || rule == "grammar_name_slot"))
            return true;
        return NameSlot(p.First).Cue && terms[target].Champion && p.Votes >= 2 && p.Passes.Count >= 2 && p.Probability >= .8 && p.Support >= .8 && dp >= -1.5;
    }

    Correction? Filter(Proposal p)
    {
        for (int i = p.First; i < p.Last; i++)
            if (words[i].Speaker != words[i + 1].Speaker || words[i + 1].Start - words[i].End > 2)
                return null;
        p = Repair(p);
        string raw = Original(p), source = Normalize(raw), stem = Stem(source);
        if ((p.Original != source && p.Original != stem) || source.Contains("'s "))
            return null;
        string? target = Spelling(stem, p.Target);
        if (target == null || target == stem)
            return null;
        var old = Tokens(stem);
        var dest = Tokens(target);
        int k = 0;
        for (int i = p.First; i <= p.Last; i++)
            foreach (var token in Tokens(words[i].Text))
            {
                if (k >= old.Length || protect.Contains(i) && old[k] != dest[k])
                    return null;
                k++;
            }
        if (k != old.Length)
            return null;
        string suffix = source[stem.Length..], final = target + suffix;
        double adjusted = p.Probability * Math.Min(1, (double)source.Length / final.Length);
        bool banned = Banned(source, final);
        double score = map.Score(final, source);
        string? rule = null;
        if (banned || score < -1.7)
        {
            rule = Rescue(p, source, final, banned, score);
            if (rule == null)
                return null;
        }
        double dp = Math.Round(score, 6);
        if (!PassesGates(p, stem, target, dp, rule))
            return null;
        return new(p.First, p.Last, raw, terms[target].Display + suffix, words[p.First].Speaker, words[p.First].Start, words[p.Last].End,
            p.Probability, Math.Round(adjusted, 8), p.Support, dp, terms[target].Champion ? "champion" : "common_league_term",
            p.Passes.ToArray(), p.Votes, p.Native, p.Repaired, rule, terms[p.ModelTarget].Display, p.Context);
    }

    public Correction[] Accepted()
    {
        var ranked = proposals.Values.OrderBy(x => x.First).ThenByDescending(x => x.Probability).Select(Filter).OfType<Correction>()
            .OrderBy(x => x.RescueRule != null).ThenByDescending(x => x.AdjustedProbability).ThenByDescending(x => x.WindowVotes)
            .ThenByDescending(x => x.DpScorePerSymbol).ThenBy(x => x.FirstWordIndex);
        HashSet<int> occupied = [];
        List<Correction> edits = [];
        foreach (var c in ranked)
        {
            var span = Enumerable.Range(c.FirstWordIndex, c.LastWordIndex - c.FirstWordIndex + 1);
            if (span.Any(occupied.Contains))
                continue;
            occupied.UnionWith(span);
            edits.Add(c);
        }
        return edits.OrderBy(x => x.FirstWordIndex).ToArray();
    }
}
