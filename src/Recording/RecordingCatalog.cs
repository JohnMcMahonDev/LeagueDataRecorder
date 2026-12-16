using System.Text.Json;

namespace League_Data_Recorder;

internal sealed record RecordingSummary(string GamePath, string Folder, DateTimeOffset Date, string Duration,
    string Match, string GameType, GamePatch? Patch)
{
    internal string LocalDate => Date.ToLocalTime().ToString("MMM d, yyyy  h:mm tt");

    // Read on a worker. Missing optional files must not hide a restorable game.
    internal static RecordingSummary Read(string path, string folder, string root, List<string> warnings)
    {
        GamePatch? patch = null;
        var draft = path + "_DraftData.json";
        DateTimeOffset date = File.Exists(draft) ? File.GetLastWriteTimeUtc(draft) :
            Directory.GetLastWriteTimeUtc(Path.GetDirectoryName(path)!);
        string duration = "—", match = "", type = GameTypes.Unspecified;
        void TryRead(Action read)
        {
            try { read(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                InvalidOperationException or InvalidDataException or FormatException or ArgumentException)
            { warnings.Add(Path.GetFileName(path) + " · " + ex.Message); }
        }
        TryRead(() =>
        {
            if (!File.Exists(draft)) return;
            using var saved = JsonDocument.Parse(File.ReadAllText(draft));
            var end = MatchGoldHistory.Get(saved.RootElement, "endTime");
            if (end.ValueKind == JsonValueKind.String && end.TryGetDateTimeOffset(out var value) && value.Year is > 1 and < 9999)
                date = value;
        });
        TryRead(() =>
        {
            string file = path + "_MediaTiming.json";
            if (!File.Exists(file)) return;
            using var timing = JsonDocument.Parse(File.ReadAllText(file));
            var value = MatchGoldHistory.Get(timing.RootElement, "GameDurationSeconds");
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double seconds) && seconds is > 0 and < 604800)
            {
                var span = TimeSpan.FromSeconds(seconds);
                duration = $"{(long)span.TotalMinutes}:{span.Seconds:00}";
            }
        });
        TryRead(() =>
        {
            string file = path + "_ParsedPostGameData.json";
            using var stream = File.Exists(file) ? File.OpenRead(file) : null;
            using var post = stream == null ? JsonDocument.Parse("{}") : JsonDocument.Parse(stream);
            patch = GamePatch.FromJson(post.RootElement);
            var names = RecordingTeamNames.ReadDisplay(path, root, Path.GetFileName(folder), post.RootElement);
            type = names.GameType;
            match = string.Join(" vs ", new[] { names.Ally, names.Enemy }.Where(n => n.Length > 0));
        });
        return new(path, folder, date, duration, match, type, patch ?? GamePatch.Read(path));
    }
}

internal static class RecordingCatalog
{
    private static readonly string[] ListInputs = ["_DraftData.json", "_MediaTiming.json", "_TeamNames.json",
        "_ParsedPostGameData.json", "_ParsedGameData.json", "_MatchDetails.json", "_PostGameData.json"];

    // Compare cheap file metadata before touching large game JSON, decoding thumbnails
    // or rebuilding the whole analysis. Never walk the Archive subtree.
    internal static int Stamp(string recordings, bool analysis, CancellationToken token)
    {
        var hash = new HashCode();
        hash.Add(recordings);
        if (string.IsNullOrWhiteSpace(recordings) || !Directory.Exists(recordings)) return hash.ToHashCode();
        var parent = Directory.GetParent(recordings)?.FullName;
        void Include(DirectoryInfo folder, string pattern)
        {
            if (!folder.Exists) return;
            foreach (var file in folder.EnumerateFiles(pattern).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                if (!analysis && pattern == "*" && file.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
                    !ListInputs.Any(s => file.Name.EndsWith(s, StringComparison.OrdinalIgnoreCase))) continue;
                if (file.Name.EndsWith("_CommsAnalysis.json", StringComparison.OrdinalIgnoreCase) ||
                    file.Name.EndsWith("_CommsOutlook.json", StringComparison.OrdinalIgnoreCase)) continue;
                hash.Add(file.Name);
                hash.Add(file.Length);
                hash.Add(file.LastWriteTimeUtc.Ticks);
            }
        }
        if (parent != null) Include(new DirectoryInfo(Path.Combine(parent, "Sessions")), "Session_*_Data.json");
        foreach (var dir in new DirectoryInfo(recordings).EnumerateDirectories("Game_*").OrderBy(d => d.Name, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            hash.Add(dir.Name);
            Include(dir, "*");
            if (analysis && parent != null) Include(new DirectoryInfo(Path.Combine(parent, "Transcriptions", dir.Name)), "*");
        }
        return hash.ToHashCode();
    }

    internal static (List<RecordingSummary> Games, List<string> Warnings) Read(string recordings, string root, CancellationToken token)
    {
        var games = new List<RecordingSummary>();
        var warnings = new List<string>();
        if (!Directory.Exists(recordings)) return (games, warnings);
        foreach (string folder in Directory.EnumerateDirectories(recordings, "Game_*"))
        {
            token.ThrowIfCancellationRequested();
            var parts = Path.GetFileName(folder).Split('_', 3);
            if (parts.Length != 3 || !long.TryParse(parts[1], out long id) || id == 0) continue;
            var path = Path.Combine(folder, $"Game_{id}");
            try
            {
                if ((!File.Exists(path + "_ParsedGameData.json") || !File.Exists(path + "_ParsedPostGameData.json")) &&
                    (!parts[2].StartsWith("shared-", StringComparison.Ordinal) || SharePackage.AvailableContents(folder) == ShareContents.None)) continue;
                games.Add(RecordingSummary.Read(path, folder, root, warnings));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            { warnings.Add(Path.GetFileName(path) + " · " + ex.Message); }
        }
        return (games, warnings);
    }
}
