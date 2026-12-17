using System.Text.RegularExpressions;
namespace League.SpellMapper;

internal sealed partial class Game
{
    internal Correction[] Run(string dir, Action<string>? log, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var net = new Network(dir, Math.Clamp(Environment.ProcessorCount - 1, 1, 6));
        // Share batches across dictionaries while retaining their original voting order.
        var groups = Pass.All.Select(pass => (pass.Name, Windows: Prepare(pass, ct))).ToArray();
        int total = groups.Sum(group => group.Windows.Count);
        int threshold = 20;
        net.Run(groups.SelectMany(group => group.Windows), ct, done =>
        {
            if (done * 100 < total * threshold) return;
            if (done < total) log?.Invoke($"Transcript cleanup · {done * 100 / total}%");
            threshold = (done * 100 / total / 20 + 1) * 20;
        });
        foreach (var group in groups)
        {
            foreach (var w in group.Windows)
            {
                ct.ThrowIfCancellationRequested();
                Decode(w, group.Name);
                w.Logits = [];
            }
        }
        ct.ThrowIfCancellationRequested();
        return Accepted();
    }

    // Plan all word changes before updating the recorder. Never split/merge timed
    // entries. Skip an edit if tokenization cannot preserve punctuation safely.
    internal static string[]? Render(Correction edit, IReadOnlyList<string> originals)
    {
        var tokens = edit.Replacement.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new string[edit.LastWordIndex - edit.FirstWordIndex + 1];
        int part = 0;
        for (int i = 0; i < result.Length; i++)
        {
            var before = originals[edit.FirstWordIndex + i];
            if (Normalize(before).Length == 0)
                return null;
            result[i] = Regex.Replace(before, @"[\p{L}\p{M}\p{Nd}]+(?:['’\-][\p{L}\p{M}\p{Nd}]+)*", m =>
            {
                if (part >= tokens.Length)
                {
                    part++;
                    return m.Value;
                }
                string after = tokens[part++];
                if (Normalize(m.Value) == Normalize(after))
                    return m.Value;
                if (m.Value.EndsWith("’s", StringComparison.OrdinalIgnoreCase) && after.EndsWith("'s", StringComparison.Ordinal))
                    after = after[..^2] + "’s";
                return after;
            });
        }
        return part == tokens.Length && Normalize(string.Join(" ", result)) == Normalize(edit.Replacement) ? result : null;
    }
}
