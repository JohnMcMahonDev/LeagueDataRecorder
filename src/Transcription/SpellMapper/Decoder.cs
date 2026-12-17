using System.Text.RegularExpressions;

namespace League.SpellMapper;

internal sealed record Correction(int FirstWordIndex, int LastWordIndex, string OriginalWords, string Replacement,
    string? Speaker, double StartSeconds, double EndSeconds, double Probability, double AdjustedProbability,
    double LetterSupport, double DpScorePerSymbol, string TermType, string[] Passes, int WindowVotes,
    bool NativeAny, bool SpanRepaired, string? RescueRule, string ModelReplacement, string Context);

internal sealed partial class Game
{
    internal sealed record Proposal(int First, int Last, string Original, string Target, string Context, double Probability, double Support, bool Native)
    {
        public int Votes = 1;
        public HashSet<string> Passes = [];
        public bool Repaired;
        public string ModelTarget = Target;
    }
    readonly Dictionary<(int, int, string, string), Proposal> proposals = [];
    internal int ProposalCount => proposals.Count;
    void AddProposal(Proposal p, string pass)
    {
        var key = (p.First, p.Last, p.Original, p.Target);
        if (proposals.TryGetValue(key, out var old))
        {
            var best = old.Probability >= p.Probability ? old : p;
            p = best with
            {
                Native = old.Native || p.Native,
                Votes = old.Votes + 1,
                Passes = old.Passes
            };
        }
        p.Passes.Add(pass);
        proposals[key] = p;
    }

    // NeMo's approximate fragments can expand or shrink to the nearest spaces.
    static IEnumerable<(int A, int B)> Native(string text, Candidate c)
    {
        int a = c.Start, b = Math.Min(text.Length, a + c.Text.Length);
        while (a > 0 && text[a] != ' ')
            a--;
        if (a > 0)
            a++;
        while (b < text.Length && text[b] != ' ')
            b++;
        if (b <= a)
            yield break;
        yield return (a, b);
        int left = text.IndexOf(' ', a, b - a), right = text.LastIndexOf(' ', b - 1, b - a);
        bool l = left >= 0 && 2 * (left - a) < b - a, r = right >= 0 && 2 * (right - a) > b - a;
        if (l)
            yield return (left + 1, b);
        if (r)
            yield return (a, right);
        if (l && r)
            yield return (left + 1, right);
    }

    public void Decode(Window w, string pass)
    {
        string t = w.Text;
        var spans = new Dictionary<(int A, int B, int C), bool>();
        var tokens = Regex.Matches(t, @"[^ ]+");
        for (int c = 1; c <= 10; c++)
        {
            var option = w.Options[c - 1];
            if (option.Start < 0)
                continue;
            foreach (var (a, b) in Native(t, option))
                spans[(a, b, c)] = true;
            int count = Tokens(option.Text).Length;
            for (int i = 0; i < tokens.Count; i++)
            {
                void Include(int j)
                {
                    if (j >= tokens.Count)
                        return;
                    int a = tokens[i].Index, b = tokens[j].Index + tokens[j].Length;
                    spans.TryAdd((a, b, c), false);
                    if (b - a > 2 && t[(b - 2)..b] == "'s")
                        spans.TryAdd((a, b - 2, c), false);
                }
                Include(i);
                if (count > 1)
                    Include(i + count - 1);
            }
        }
        int[] labels = new int[t.Length];
        double[] sum = new double[11];
        float[,] prefix = new float[t.Length + 1, 11];
        for (int i = 0; i < t.Length; i++)
            for (int c = 0; c <= 10; c++)
            {
                float v = w.Logits[i * 11 + c];
                if (!float.IsFinite(v))
                    throw new InvalidDataException("Invalid SpellMapper logits.");
                if (v > w.Logits[i * 11 + labels[i]])
                    labels[i] = c;
                prefix[i + 1, c] = (float)(sum[c] += v);
            }
        float[] mean = new float[11];
        foreach (var ((a, b, c), official) in spans.OrderBy(k => k.Key))
        {
            if (a >= b)
                continue;
            string target = w.Options[c - 1].Text;
            if (t[a..b] == target)
                continue;
            int votes = 0, n = 0, top = 0;
            for (int i = a; i < b; i++)
                if (t[i] != ' ')
                {
                    n++;
                    if (labels[i] == c)
                        votes++;
                }
            double support = (float)votes / Math.Max(1, n);
            for (int j = 0; j <= 10; j++)
            {
                mean[j] = (prefix[b, j] - prefix[a, j]) / (b - a);
                if (mean[j] > mean[top])
                    top = j;
            }
            if (!official && top != c && support < .5)
                continue;
            double total = 0;
            for (int j = 0; j <= 10; j++)
                total += Math.Exp(mean[j] - mean[top]);
            double probability = (float)(Math.Exp(mean[c] - mean[top]) / total);
            bool emitted = official && Math.Round(probability, 5) >= .01;
            if (!emitted && top != c && support < .5)
                continue;
            foreach (int[] indices in w.Occurrences)
            {
                int first = -1, last = -1;
                for (int i = a; i < b; i++)
                    if (indices[i] >= 0)
                    {
                        if (first < 0)
                            first = indices[i];
                        last = indices[i];
                    }
                if (first >= 0)
                    AddProposal(new(first, last, t[a..b], target, t, probability, support, emitted), pass);
            }
        }
    }
}
