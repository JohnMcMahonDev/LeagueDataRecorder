using System.Text.RegularExpressions;
using System.Text.Json;

namespace League_Data_Recorder;

internal sealed record TranscriptMatch(string Path, int Index, double? Start, string Time, string Speaker, string Excerpt);
internal sealed record ReviewBookmark(double Start, string Text);
internal static class TranscriptTools
{
    private static readonly Regex Spacing = new(@"[^\p{L}\p{N}]+", RegexOptions.Compiled);
    internal static string Normalize(string text) => Spacing.Replace(text.ToLowerInvariant(), " ").Trim();

    internal static async Task<List<TranscriptMatch>> SearchAsync(string game, string output, string phrase, CancellationToken token)
    {
        var matches = new List<TranscriptMatch>();
        var needle = Normalize(phrase);
        if (needle == "") return matches;
        string[] files = new[] { output, game + "_transcript.json", game + "_Audio_transcript.json" }
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToArray();
        foreach (string file in files)
        {
            token.ThrowIfCancellationRequested();
            await using var stream = File.OpenRead(file);
            TranscriptionResult? transcript;
            try { transcript = await JsonSerializer.DeserializeAsync<TranscriptionResult>(stream, cancellationToken: token); }
            catch (JsonException) when (file != files[^1]) { continue; }
            if (transcript is null) continue;
            var words = transcript.Words is { Count: > 0 } ? transcript.Words : transcript.RawWords ?? [];
            if (words.Count == 0)
            {
                if (Normalize(transcript.Text ?? "").Contains(needle, StringComparison.Ordinal))
                    matches.Add(new(game, 0, null, "—", "—", transcript.Text ?? ""));
                if (matches.Count > 0) break;
                continue;
            }
            var rows = TranscriptPostProcessor.GroupForDisplay(words).ToArray();
            var labels = await TranscribeAudio.ReadSpeakerRoleLabelsAsync(file, cancellationToken: token);
            for (int i = 0; i < rows.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var u = rows[i];
                string excerpt = u.Text, normalized = Normalize(excerpt);
                int original = normalized.Length;
                // Include phrases that straddle a sentence split by the same speaker.
                for (int j = i + 1; j < rows.Length && normalized.Length < original + needle.Length &&
                    rows[j].Speaker == u.Speaker && rows[j].Start - rows[j - 1].End <= 2; j++)
                {
                    if (normalized.Contains(needle, StringComparison.Ordinal)) break;
                    excerpt += " " + rows[j].Text;
                    normalized += " " + Normalize(rows[j].Text);
                }
                var index = normalized.IndexOf(needle, StringComparison.Ordinal);
                if (index < 0 || index >= original) continue;
                string speaker = u.OverlappingSpeech ? "Overlap" : u.Speaker != null ? TranscribeAudio.FormatSpeakerLabel(u.Speaker, labels) : "Unknown";
                matches.Add(new(game, i, u.Start, $"{(int)u.Start / 60:00}:{(int)u.Start % 60:00}", speaker, excerpt));
            }
            break;
        }
        return matches;
    }

    private static readonly Regex Go = new(@"\b(?:go in|go go|engage|fight (?:it|them|this)|we (?:can|should) fight|turn on|start (?:it|baron|dragon)|finish (?:it|baron|dragon)|force it|dive (?:him|her|them)|commit)\b", RegexOptions.Compiled);
    private static readonly Regex Back = new(@"\b(?:back off|back up|back back|disengage|get out|leave it|give it|stop (?:hitting|fighting)|don t (?:go|fight|engage|start|dive|force|commit)|do not (?:go|fight|engage|start|dive|force|commit)|can t fight|no no)\b", RegexOptions.Compiled);
    private static readonly Regex Challenge = new(@"\b(?:why (?:did|are|would) (?:we|you) (?:go|do|fight|engage|start|dive|force|leave|back)|i (?:told you|said) (?:to |not to )?(?:back|stop|fight|go|don t)|we shouldn t have (?:fought|gone|started|done)|that was a bad call|i disagree)\b", RegexOptions.Compiled);
    internal static List<ReviewBookmark> Bookmarks(IEnumerable<TranscriptDisplayUtterance> rows, bool opposingOnly = false)
    {
        var result = new List<ReviewBookmark>();
        var recent = new List<(TranscriptDisplayUtterance Line, bool Push, bool Retreat)>();
        foreach (var row in rows.OrderBy(r => r.Start))
        {
            if (row.OverlappingSpeech || string.IsNullOrWhiteSpace(row.Speaker) || !double.IsFinite(row.Start)) continue;
            recent.RemoveAll(r => r.Line.End < row.Start - 7 || r.Line.Start < row.Start - 12);
            string text = Normalize(row.Text);
            bool back = Back.IsMatch(text), go = !back && Go.IsMatch(text), objection = !opposingOnly && Challenge.IsMatch(text);
            var previous = recent.LastOrDefault(r => r.Line.Speaker != row.Speaker &&
                (go && r.Retreat || back && r.Push || objection && (r.Push || r.Retreat)));
            if (previous.Line != null && (result.Count == 0 || row.Start - result[^1].Start > 18))
                result.Add(new(previous.Line.Start, previous.Line.Text + "  /  " + row.Text));
            recent.Add((row, go, back));
        }
        return result;
    }
}
