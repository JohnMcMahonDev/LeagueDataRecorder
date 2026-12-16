namespace League_Data_Recorder;

// One bundle per original folder, including its session suffix. Only the three game-specific
// trees move. Session files are shared by multiple games and remain where they are.
internal static class RecordingArchive
{
    internal sealed record Entry(string GamePath, string StoredPath, string Folder);
    private static string Root(string recordings) => Path.Combine(recordings, "Archive");

    internal static IEnumerable<Entry> List(string recordings)
    {
        var root = new DirectoryInfo(Root(recordings));
        RecordingHistoryFiles.RejectLink(root.Parent!);
        RecordingHistoryFiles.RejectLink(root);
        if (!root.Exists) yield break;
        foreach (var bundle in root.EnumerateDirectories("Game_*"))
        {
            string[] parts = bundle.Name.Split('_', 3);
            if (parts.Length != 3 || !long.TryParse(parts[1], out long id) || id == 0 || parts[2].Length == 0) continue;
            var source = new DirectoryInfo(Path.Combine(bundle.FullName, "Recording"));
            RecordingHistoryFiles.RejectLink(bundle);
            RecordingHistoryFiles.RejectLink(source);
            if (!source.Exists) continue;
            string prefix = "Game_" + parts[1];
            yield return new(Path.Combine(recordings, bundle.Name, prefix), Path.Combine(source.FullName, prefix), bundle.Name);
        }
    }

    private static bool Exists(string path)
    {
        // Directory.Exists alone reports false on access failures. Do not silently
        // leave an unreadable sidecar behind as though it never existed.
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    internal static void Move(string gamePath, bool restore)
    {
        var plan = RecordingHistoryFiles.GetDeletePlan(gamePath);
        string archive = Root(plan.RecordingsRoot);
        string bundle = Path.Combine(archive, Path.GetFileName(plan.RecordingFolder));
        var paths = new[] {
            (Active: plan.AnalysisFolder, Stored: Path.Combine(bundle, "Analysis")),
            (Active: plan.TranscriptionFolder, Stored: Path.Combine(bundle, "Transcriptions")),
            (Active: plan.RecordingFolder, Stored: Path.Combine(bundle, "Recording"))
        };
        RecordingHistoryFiles.RejectLink(new DirectoryInfo(plan.RecordingsRoot));
        RecordingHistoryFiles.RejectLink(new DirectoryInfo(archive));
        RecordingHistoryFiles.RejectLink(new DirectoryInfo(bundle));
        if (!restore && Exists(bundle))
            throw new IOException("An archive with this game and session ID already exists. Nothing was replaced.");
        if (restore && Directory.Exists(bundle) && Directory.EnumerateFileSystemEntries(bundle)
            .Any(path => !paths.Any(pair => pair.Stored == path)))
            throw new IOException("This archive contains extra files outside the game folders. Move them to a safe location first. " + bundle);

        var moves = new List<(string From, string To)>();
        foreach (var (active, stored) in paths)
        {
            var (from, to) = restore ? (stored, active) : (active, stored);
            RecordingHistoryFiles.RejectLink(new DirectoryInfo(Path.GetDirectoryName(active)!));
            RecordingHistoryFiles.RejectLink(new DirectoryInfo(to));
            if (Exists(to))
                throw new IOException("The destination already exists. Nothing was replaced. " + to);
            var source = new DirectoryInfo(from);
            RecordingHistoryFiles.InspectTree(source);
            if (source.Exists) moves.Add((from, to));
            else if (active == plan.RecordingFolder || Exists(from))
                throw new DirectoryNotFoundException("The expected game folder is unavailable. " + from);
        }

        // Preflight all trees first. Publish the recording last so the active index can never
        // discover a newly restored game with its sidecars still in the archive.
        var moved = new Stack<(string From, string To)>();
        try
        {
            foreach (var move in moves)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(move.To)!);
                Directory.Move(move.From, move.To);
                moved.Push(move);
            }
            if (restore) Directory.Delete(bundle, recursive: false);
        }
        catch (Exception error)
        {
            var problems = new List<string>();
            foreach (var move in moved)
            {
                try { Directory.Move(move.To, move.From); }
                catch (Exception rollback) { problems.Add(move.To + " → " + move.From + " (" + rollback.Message + ")"); }
            }
            if (!restore && problems.Count == 0 && Directory.Exists(bundle))
            {
                try { Directory.Delete(bundle, recursive: false); }
                catch (IOException) { /* Never recursively remove an archive. */ }
                catch (UnauthorizedAccessException) { }
            }
            if (problems.Count > 0)
                throw new IOException("Move interrupted. Files were preserved. Check these paths before retrying.\n" +
                    string.Join("\n", problems), error);
            throw;
        }
    }
}
