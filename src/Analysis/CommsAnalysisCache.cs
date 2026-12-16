using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace League_Data_Recorder;

internal static class CommsAnalysisCache
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private static readonly JsonSerializerOptions StatsOptions = CreateStatsOptions();

    private static JsonSerializerOptions CreateStatsOptions()
    {
        var resolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(CommsAnalysisReport)) return;
            for (int i = info.Properties.Count - 1; i >= 0; i--)
                if (info.Properties[i].Name is nameof(CommsAnalysisReport.Findings) or nameof(CommsAnalysisReport.Fights)
                    or nameof(CommsAnalysisReport.Notes)) info.Properties.RemoveAt(i);
        });
        return new(Options) { TypeInfoResolver = resolver };
    }

    // File metadata is sufficient to detect normal edits without reading large WAVs
    // or parsing every transcript just to reopen the Analysis tab.
    private static string Stamp(string gamePath, string transcriptPath, bool calls, bool outlook)
    {
        var paths = new List<string> { gamePath + "_ParsedPostGameData.json", gamePath + "_ParsedGameData.json",
            gamePath + "_PostGameData.json", gamePath + "_DraftData.json",
            gamePath + "_game_context.json", gamePath + "_Audio_game_context.json",
            gamePath + "_Audio.rttm", gamePath + "_MediaTiming.json", VideoReviewTiming.PathFor(gamePath), gamePath + "_Audio.wav",
            MatchTimelineStore.DetailsPath(gamePath), MatchTimelineStore.TimelinePath(gamePath),
            AssetPaths.Resolve("league_aliases.json") };
        foreach (string path in new[] { transcriptPath, gamePath + "_transcript.json", gamePath + "_Audio_transcript.json" })
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            if (stem.EndsWith("_transcript", StringComparison.OrdinalIgnoreCase)) stem = stem[..^11];
            paths.Add(path);
            paths.Add(Path.ChangeExtension(path, ".rttm"));
            paths.Add(Path.Combine(Path.GetDirectoryName(path)!, stem + "_speaker_roles.json"));
            paths.Add(CommsEmotion.ReportPath(path));
        }
        var text = new StringBuilder($"{CommsAnalysisReport.CurrentVersion}|{calls}|{outlook}\n");
        foreach (string path in paths.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            var file = new FileInfo(path);
            text.Append(Path.GetFullPath(path)).Append('|').Append(file.Exists ? file.Length : -1)
                .Append('|').Append(file.Exists ? file.LastWriteTimeUtc.Ticks : 0).Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    internal static async Task<CommsAnalysisReport?> GetAsync(string gamePath, string transcriptPath,
        Func<Task<TranscriptionResult?>> readTranscript, bool calls, bool outlook,
        CancellationToken token = default, bool force = false, bool statsOnly = false)
    {
        var gate = Gates.GetOrAdd(Path.GetFullPath(gamePath), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                token.ThrowIfCancellationRequested();
                string stamp = Stamp(gamePath, transcriptPath, calls, outlook);
                if (!force && File.Exists(gamePath + "_CommsAnalysis.json"))
                {
                    try
                    {
                        using var input = File.OpenRead(gamePath + "_CommsAnalysis.json");
                        var saved = JsonSerializer.Deserialize<CommsAnalysisReport>(input, statsOnly ? StatsOptions : Options);
                        if (saved is { Version: CommsAnalysisReport.CurrentVersion } && saved.InputStamp == stamp &&
                            saved.CallDetectionEnabled == calls && saved.OutlookEnabled == outlook)
                            return saved;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
                }
                var transcript = await readTranscript().ConfigureAwait(false);
                if (transcript is null) return null;
                token.ThrowIfCancellationRequested();
                var roles = await TranscribeAudio.ReadSpeakerRoleLabelsAsync(transcript.JsonPath,
                    cancellationToken: token).ConfigureAwait(false);
                var catalog = await LeagueAliasCatalog.LoadAsync(cancellationToken: token).ConfigureAwait(false);
                // Loading the transcript may have created speaker labels. Avoid an expensive
                // analysis pass when any inputs have already changed during that step.
                if (stamp != Stamp(gamePath, transcriptPath, calls, outlook)) continue;
                var report = CommsAnalysis.Analyze(gamePath, transcript, roles, catalog, token,
                    detectCalls: calls, includeOutlook: outlook);
                token.ThrowIfCancellationRequested();
                // A concurrent transcription/timing edit must not mark a mixed report current.
                if (stamp != Stamp(gamePath, transcriptPath, calls, outlook)) continue;
                report.InputStamp = stamp;
                CommsAnalysis.SaveReport(gamePath, report);
                return report;
            }
            throw new IOException("The saved transcript or timing changed during analysis. Refresh to load the latest files.");
        }
        finally { gate.Release(); }
    }
}
