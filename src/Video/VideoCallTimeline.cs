namespace League_Data_Recorder;

internal static class VideoCallTimeline
{
    internal static IReadOnlyList<VideoObjectiveCue> Build(IEnumerable<CommsAnalysisFinding> findings,
        IReadOnlyDictionary<string, string>? roles, IReadOnlyDictionary<string, string> champions,
        Func<string, string?> iconForChampion)
    {
        return findings.Where(f => f.Category is "Objective" or "Summoner" or "Jungle <15:00")
            .Where(f => !string.IsNullOrWhiteSpace(f.Id) && double.IsFinite(f.AudioSeconds) && f.AudioSeconds >= 0 &&
                (f.AudioEndSeconds is not double end || double.IsFinite(end) && end >= f.AudioSeconds))
            .OrderBy(f => f.AudioSeconds).ThenBy(f => f.Category, StringComparer.Ordinal)
            .DistinctBy(f => f.Id).Select(f =>
            {
                string champion = f.Role is not ("unknown" or "overlap") && champions.TryGetValue(f.Role, out var c) ? c : "";
                return new VideoObjectiveCue(f.Id, f.AudioSeconds, f.AudioEndSeconds ?? f.AudioSeconds,
                    string.IsNullOrWhiteSpace(f.Subject) ? CommsAnalysis.TopicName(f.Category) : f.Subject, f.Role,
                    f.Role is "unknown" or "overlap" ? f.Role == "overlap" ? "Overlapping speech" : "Unassigned"
                        : TranscribeAudio.FormatSpeakerLabel(f.SpeakerId, roles),
                    champion, champion.Length > 0 ? iconForChampion(champion) : null, f.SpeakerId, f.Category);
            }).ToArray();
    }
}
