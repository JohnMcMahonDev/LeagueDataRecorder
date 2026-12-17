using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using League.SpellMapper;
using MapperGame = League.SpellMapper.Game;

namespace League_Data_Recorder;

internal static class SpellMapperStage
{
    internal static void Apply(List<WordResult> words, LeagueMatchVocabulary? match,
        TranscriptPostProcessingOptions options, string transcriptPath, TranscriptPostProcessingReport report,
        Action<string>? log, CancellationToken ct)
    {
        void Note(string status, string message)
        {
            report.SpellMapperStatus = status;
            report.Notes.Add(message);
            log?.Invoke(message);
        }
        ct.ThrowIfCancellationRequested();
        string dir = Path.Combine(AppContext.BaseDirectory, "models", "SpellMapper");
        if (!File.Exists(Path.Combine(dir, "SpellMapper.onnx")))
        {
            Note("skipped", "SpellMapper skipped. Model missing from models/SpellMapper. Standard cleanup retained.");
            return;
        }
        var watch = Stopwatch.StartNew();
        try
        {
            string prefix = transcriptPath.EndsWith("_transcript.json", StringComparison.OrdinalIgnoreCase)
                ? transcriptPath[..^"_transcript.json".Length] : Path.ChangeExtension(transcriptPath, null) ?? "";
            JsonNode? Read(string? path)
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
                try { return JsonNode.Parse(File.ReadAllText(path)); }
                catch (JsonException) { log?.Invoke($"SpellMapper ignored invalid context in {Path.GetFileName(path)}."); return null; }
            }
            var roster = match is { Champions.Count: > 0 }
                ? JsonSerializer.SerializeToNode(match, JsonSerializerOptions.Web)
                : prefix.Length == 0 ? null : Read(prefix + "_transcription_context.json")?["vocabulary"];
            var game = Read(options.GameContextPath) ?? (prefix.Length == 0 ? null : Read(prefix + "_game_context.json"));
            if ((roster?["champions"]?.AsArray().Count ?? 0) == 0 && game?["roles"] is null)
            {
                Note("skipped", "SpellMapper skipped. No match roster found. Standard cleanup retained.");
                return;
            }

            var data = words.Select(w => new Word(w.Word.Trim(), w.Speaker, w.Start, w.End)).ToArray();
            var engine = new MapperGame(data, roster, game, dir, ct);
            var edits = engine.Run(dir, log, ct);
            var original = words.Select(w => w.Word).ToArray();
            var changes = new List<(int Index, string[] Values, TranscriptEdit Edit)>();
            foreach (var e in edits)
            {
                if (MapperGame.Render(e, original) is not { } values) continue;
                var detail = FormattableString.Invariant($"Balanced · {string.Join(", ", e.Passes)} · probability {e.Probability:F5} · DP {e.DpScorePerSymbol:F4} · {e.WindowVotes} windows");
                if (e.RescueRule is not null) detail += " · " + e.RescueRule;
                if (e.SpanRepaired) detail += " · span repaired";
                changes.Add((e.FirstWordIndex, values, new TranscriptEdit("spellmapper", e.StartSeconds,
                    e.EndSeconds, e.OriginalWords, string.Join(" ", values.Select(v => v.Trim())), detail)));
            }
            ct.ThrowIfCancellationRequested();
            foreach (var change in changes)
            {
                for (int i = 0; i < change.Values.Length; i++) words[change.Index + i].Word = change.Values[i];
                report.Edits.Add(change.Edit);
            }
            report.LeagueTermCorrections += changes.Count;
            report.SpellMapperCorrections = changes.Count;
            Note("completed", $"Transcript cleanup · {report.LeagueTermCorrections} term corrections, including {changes.Count} from SpellMapper ({watch.Elapsed.TotalSeconds:F1}s on CPU).");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ct.ThrowIfCancellationRequested();
            Note("failed", $"SpellMapper unavailable. Standard cleanup retained. {ex.GetBaseException().Message}");
        }
    }
}
