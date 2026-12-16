using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace League_Data_Recorder;

internal static class GameStatsCache
{
    internal sealed record Snapshot(string Stamp, List<AnalysisTeamGame> Games, List<string> Warnings);
    private static string FileName(string path) => PreferenceFiles.PathFor(Path.Combine("StatsCache",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path)))) + ".json"));
    internal static string Stamp(string path, (string Ally, string Enemy, string GameType) names)
    {
        var input = new StringBuilder("stats-v8|").Append(JsonSerializer.Serialize(new[] { names.Ally, names.Enemy, names.GameType }));
        foreach (var suffix in new[] { "_ParsedPostGameData.json", "_ParsedGameData.json", "_MatchDetails.json", "_MatchTimeline.json",
            "_DraftData.json", "_TeamNames.json", "_PostGameData.json", "_game_context.json", "_Audio_game_context.json" })
        {
            var file = new FileInfo(path + suffix);
            input.Append('|').Append(file.Exists ? file.Length : -1).Append(':').Append(file.Exists ? file.LastWriteTimeUtc.Ticks : 0);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input.ToString())));
    }

    internal static Snapshot? TryRead(string path, string stamp)
    {
        try
        {
            string file = FileName(path);
            if (!File.Exists(file)) return null;
            var cached = JsonSerializer.Deserialize<Snapshot>(File.ReadAllBytes(file));
            if (cached?.Stamp != stamp || cached.Games is not { Count: > 0 } || cached.Warnings == null ||
                cached.Games.Any(g => g == null || g.RecordingPath != path || g.Moments == null || g.Players is not { Count: > 0 } ||
                    g.Players.Any(p => p?.Moments == null) || g.Objectives == null || g.Moments.Fights == null || g.Moments.Control == null)) return null;
            foreach (var game in cached.Games)
                foreach (var player in game.Players) player.Game = game;
            return cached;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static void Save(string path, Snapshot entry)
    {
        try
        {
            var file = FileName(path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(entry)); File.Move(temp, file, true); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { System.Diagnostics.Debug.WriteLine("Stats cache skipped. " + ex.Message); }
    }

    internal static void Forget(string path)
    {
        try { File.Delete(FileName(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }
}
