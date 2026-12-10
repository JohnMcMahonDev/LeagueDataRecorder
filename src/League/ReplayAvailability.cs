namespace League_Data_Recorder;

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
