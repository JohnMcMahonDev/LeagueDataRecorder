// Candidate retrieval and alignment adapted from NVIDIA NeMo 1.23 (Apache-2.0).
using System.Text;
using System.Numerics;

namespace League.SpellMapper;

// Python-compatible integer seeding, choice and shuffle keep the same distractors.
internal sealed class Sampler
{
    readonly uint[] state = new uint[624];
    int pos = 624;
    public Sampler(uint seed)
    {
        unchecked
        {
            state[0] = 19650218;
            for (int j = 1; j < 624; j++)
                state[j] = 1812433253 * (state[j - 1] ^ (state[j - 1] >> 30)) + (uint)j;
            int i = 1;
            for (int pass = 0; pass < 2; pass++)
                for (int n = 0; n < 624 - pass; n++)
                {
                    uint x = state[i - 1];
                    state[i] = (state[i] ^ ((x ^ (x >> 30)) * (pass == 0 ? 1664525u : 1566083941u))) + (pass == 0 ? seed : 0u - (uint)i);
                    if (++i == 624)
                    {
                        state[0] = state[623];
                        i = 1;
                    }
                }
            state[0] = 0x80000000;
        }
    }
    public int Next(int bound)
    {
        while (true)
        {
            if (pos == 624)
            {
                for (int i = 0; i < 624; i++)
                {
                    uint v = (state[i] & 0x80000000) | (state[(i + 1) % 624] & 0x7fffffff);
                    state[i] = state[(i + 397) % 624] ^ (v >> 1) ^ ((v & 1) == 1 ? 0x9908b0dfu : 0u);
                }
                pos = 0;
            }
            uint y = state[pos++];
            y ^= y >> 11;
            y ^= (y << 7) & 0x9d2c5680;
            y ^= (y << 15) & 0xefc60000;
            y ^= y >> 18;
            int pick = (int)(y >> BitOperations.LeadingZeroCount((uint)bound));
            if (pick < bound)
                return pick;
        }
    }
}

internal sealed class Mappings
{
    public readonly HashSet<string> Banned;
    public readonly Dictionary<string, Dictionary<string, double>> Replacements = [];
    readonly Dictionary<string, Dictionary<string, double>> alignment = [];
    readonly Dictionary<(string, string), double> cache = [];
    readonly int maxIn, maxOut;
    readonly byte[] pool;
    readonly int[] offsets;
    public string Dummy(Sampler rng)
    {
        int n = rng.Next(offsets.Length - 1);
        return Encoding.UTF8.GetString(pool, offsets[n], offsets[n + 1] - offsets[n] - 1);
    }
    public static string Compact(string s) => s.Replace(" ", "").Replace("=", "").Replace("+", "");
    public Mappings(string dir, IEnumerable<string> terms, CancellationToken ct)
    {
        Banned = File.ReadLines(Path.Combine(dir, "banned.txt")).ToHashSet();
        pool = File.ReadAllBytes(Path.Combine(dir, "pool.txt"));
        offsets = new int[pool.Count(x => x == 10) + 1];
        for (int i = 0, n = 0; i < pool.Length; i++)
            if (pool[i] == 10)
                offsets[++n] = i + 1;
        HashSet<string> needed = [];
        foreach (string term in terms)
        {
            string t = term.Replace(' ', '_') + "'s";
            for (int i = 0; i < t.Length; i++)
                for (int j = i + 1; j <= t.Length; j++)
                    needed.Add(t[i..j]);
        }
        using var f = new BinaryReader(new MemoryStream(File.ReadAllBytes(Path.Combine(dir, "mappings.bin"))));
        if (Encoding.ASCII.GetString(f.ReadBytes(4)) != "NG01")
            throw new InvalidDataException("Invalid SpellMapper mappings.");
        while (f.BaseStream.Position < f.BaseStream.Length)
        {
            ct.ThrowIfCancellationRequested();
            string key = Encoding.UTF8.GetString(f.ReadBytes(f.ReadByte()));
            int length = f.ReadInt32();
            long stop = f.BaseStream.Position + length;
            if (!needed.Contains(key))
            {
                f.BaseStream.Position = stop;
                continue;
            }
            maxIn = Math.Max(maxIn, key.Length);
            var reps = Replacements[key] = new();
            var probs = alignment[key] = new();
            double sum = 0;
            while (f.BaseStream.Position < stop)
            {
                int joint = f.ReadInt32(), total = f.ReadInt32();
                string raw = Encoding.UTF8.GetString(f.ReadBytes(f.ReadByte()));
                string compact = Compact(raw);
                maxOut = Math.Max(maxOut, compact.Length);
                probs[compact] = probs.GetValueOrDefault(compact) + joint;
                sum += joint;
                double score = Math.Log((double)joint / total);
                if (score > -5)
                    reps[raw] = score;
            }
            foreach (var p in probs)
                probs[p.Key] = Math.Log(p.Value / sum);
        }
    }

    public double Score(string target, string source)
    {
        if (cache.TryGetValue((target, source), out var hit))
            return hit;
        string a = target.Replace(' ', '_'), b = source.Replace(' ', '_');
        var dp = new double[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
            for (int j = 0; j <= b.Length; j++)
            {
                if (i + j == 0)
                    continue;
                double best = Math.Max(i > 0 ? dp[i - 1, j] - 6 : double.NegativeInfinity, j > 0 ? dp[i, j - 1] - 6 : double.NegativeInfinity);
                for (int x = Math.Max(0, i - maxIn); x < i; x++)
                    if (alignment.TryGetValue(a[x..i], out var row))
                        for (int y = Math.Max(0, j - maxOut); y < j; y++)
                            if (row.TryGetValue(b[y..j], out var score))
                                best = Math.Max(best, dp[x, y] + score);
                dp[i, j] = best;
            }
        return cache[(target, source)] = dp[a.Length, b.Length] / b.Length;
    }
}

internal sealed class Retrieval
{
    readonly List<string> phrases = [];
    readonly Dictionary<string, List<(int Id, int Begin, int Size)>> index = [];
    readonly Sampler rng;
    readonly Mappings mapping;
    readonly double coverage;
    public Retrieval(IEnumerable<string> terms, Mappings map, bool baseline)
    {
        rng = new Sampler(baseline ? 42u : 43u);
        mapping = map;
        coverage = baseline ? .8 : .7;
        double floor = baseline ? -4 : -5;
        Dictionary<string, List<(string Term, int Begin, int Size)>> hits = [];
        HashSet<string> removed = [];
        foreach (string term in terms.Order(StringComparer.Ordinal))
        {
            string t = term.Replace(' ', '_');
            var keys = Enumerable.Range(0, t.Length).Select(_ => new Dictionary<string, double>()).ToArray();
            for (int i = 0; i < t.Length; i++)
                for (int end = i + 1; end <= Math.Min(t.Length, i + 4); end++)
                {
                    if (!map.Replacements.TryGetValue(t[i..end], out var reps))
                        continue;
                    foreach (var (rep, lp) in reps)
                    {
                        if (lp <= floor)
                            continue;
                        for (int b = Math.Max(0, end - 5); b < i; b++)
                        {
                            List<(string, double)> extra = [];
                            foreach (var (prev, prob) in keys[b])
                                if (prev.Length + rep.Length <= 10 && prob + lp > floor && b + prev.Count(c => c == ' ') == i)
                                    extra.Add((prev + rep + " ", prob + lp));
                            foreach (var (key, val) in extra)
                                keys[b][key] = val;
                        }
                        keys[i][rep + " "] = lp;
                    }
                }
            for (int b = 0; b < t.Length; b++)
                foreach (var (raw, _) in keys[b].OrderByDescending(k => k.Value))
                {
                    string k = Mappings.Compact(raw);
                    if (map.Banned.Contains(raw.TrimEnd()) || map.Banned.Contains(string.Join(" ", k.ToCharArray())) || removed.Contains(k))
                        continue;
                    if (!hits.TryGetValue(k, out var list))
                        list = hits[k] = [];
                    list.Add((term, b, raw.Count(c => c == ' ')));
                    if (list.Count > 600)
                        removed.Add(k);
                }
        }
        Dictionary<string, int> ids = [];
        foreach (var (k, rows) in hits)
        {
            if (removed.Contains(k))
                continue;
            var list = index[k] = new();
            foreach (var (term, b, size) in rows)
            {
                if (!ids.TryGetValue(term, out int id))
                {
                    ids[term] = id = phrases.Count;
                    phrases.Add(term);
                }
                list.Add((id, b, size));
            }
        }
    }

    public Candidate[]? Find(string text)
    {
        string t = text.Replace(' ', '_');
        var mask = new bool[phrases.Count, t.Length];
        var starts = new List<(int Id, int Begin, int Size)>[t.Length];
        for (int i = 0; i < t.Length; i++)
        {
            starts[i] = [];
            for (int end = i + 1; end <= Math.Min(t.Length, i + 6); end++)
                if (index.TryGetValue(t[i..end], out var matches))
                {
                    starts[i].AddRange(matches);
                    foreach (var match in matches)
                        for (int j = i; j < end; j++)
                            mask[match.Id, j] = true;
                }
        }
        List<(int Id, double Score, int Pos)> ranked = [];
        for (int id = 0; id < phrases.Count; id++)
        {
            int length = phrases[id].Length, total = 0, sum = 0, max = 0, pos = 0;
            for (int j = 0; j < t.Length; j++)
            {
                if (mask[id, j])
                {
                    sum++;
                    total++;
                }
                if (j >= length && mask[id, j - length])
                    sum--;
                if (sum > max)
                {
                    max = sum;
                    pos = Math.Max(0, j - length + 1);
                }
            }
            ranked.Add(total < .4 * length ? (id, 0, -1) : (id, (double)max / (length + 2), pos));
        }
        List<Candidate> choices = [];
        foreach (var (id, _, pos) in ranked.OrderByDescending(x => x.Score).Take(100))
        {
            int length = phrases[id].Length;
            bool[] covered = new bool[length];
            for (int j = pos; j < Math.Min(pos + length, t.Length); j++)
                foreach (var m in starts[j < 0 ? t.Length - 1 : j])
                    if (m.Id == id)
                        for (int p = m.Begin; p < Math.Min(length, m.Begin + m.Size); p++)
                            covered[p] = true;
            if ((double)covered.Count(x => x) / length >= coverage)
                choices.Add(new(phrases[id], pos));
            if (choices.Count == 10)
                break;
        }
        if (choices.Count == 0)
            return null;
        while (choices.Count < 10)
            choices.Add(new(mapping.Dummy(rng), -1));
        for (int i = 9; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (choices[i], choices[j]) = (choices[j], choices[i]);
        }
        return choices.Any(x => x.Start >= 0) ? choices.ToArray() : null;
    }
}
