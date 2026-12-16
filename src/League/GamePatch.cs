using System.Text.Json;
using System.Text.RegularExpressions;

namespace League_Data_Recorder;

internal sealed record GamePatch(int Major, int Minor)
{
    internal string Label => $"{(Major >= 15 ? Major + 10 : Major)}.{Minor}";

    internal bool IsBefore(GamePatch? current) => current is not null &&
        (Major < current.Major || Major == current.Major && Minor < current.Minor);

    internal static GamePatch? Parse(string? version)
    {
        var match = Regex.Match(version ?? "", @"(?<!\d)(?:20)?(?<major>\d{2})\.(?<minor>\d{1,2})(?:\.|\b)");
        if (!match.Success || !int.TryParse(match.Groups["major"].Value, out int major) ||
            !int.TryParse(match.Groups["minor"].Value, out int minor) || minor < 1) return null;
        // Riot's internal version and season patch labels use different major numbers.
        return new(major >= 25 ? major - 10 : major, minor);
    }

    internal static GamePatch? Read(string path) => ReadFiles([path + "_ParsedPostGameData.json", MatchTimelineStore.DetailsPath(path),
        path + "_ParsedGameData.json", path + "_PostGameData.json"]);
    internal static GamePatch? ReadRaw(string path) => ReadFiles([path + "_PostGameData.json"]);

    private static GamePatch? ReadFiles(string[] files)
    {
        foreach (string file in files)
        {
            try
            {
                if (!File.Exists(file)) continue;
                using var stream = File.OpenRead(file);
                using var json = JsonDocument.Parse(stream);
                if (FromJson(json.RootElement) is { } patch) return patch;
                if (MatchGoldHistory.Get(json.RootElement, "postGameData") is { ValueKind: JsonValueKind.String } nested)
                {
                    using var payload = JsonDocument.Parse(nested.GetString()!);
                    if (FromJson(payload.RootElement) is { } rawPatch) return rawPatch;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return null;
    }

    internal static GamePatch? FromJson(JsonElement root)
    {
        foreach (var source in new[] { root, MatchGoldHistory.Get(root, "gameInfo"), MatchGoldHistory.Unwrap(root) })
            foreach (string name in new[] { "gameVersion", "version" })
                if (Parse(MatchGoldHistory.Get(source, name).ToString()) is { } patch) return patch;
        return null;
    }
}

internal static class ReplayAvailability
{
    internal static string? UnavailableReason(string path, GamePatch? recorded, GamePatch? current)
    {
        if (recorded?.IsBefore(current) == true)
            return $"Replay expired: Patch {recorded.Label}. Recorded video is still available.";
        string? folder = Path.GetDirectoryName(path);
        string id = Path.GetFileName(path).Replace("Game_", "", StringComparison.OrdinalIgnoreCase);
        try
        {
            if (folder is null || !Directory.Exists(folder) || !Directory.EnumerateFiles(folder, "*-" + id + ".rofl").Any())
                return "No saved replay for this game.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return "Saved replay is unavailable."; }
        return null;
    }
}
