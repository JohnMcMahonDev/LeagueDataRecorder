using System.Text.RegularExpressions;

namespace League_Data_Recorder;

internal sealed record VideoLimits(string Folder = "", int Gigabytes = 0, int Days = 0, DateTime? Before = null)
{
    internal const int DefaultGigabytes = 25;
    // The proposal is kept separate from the confirmed policy, including an explicit opt-out.
    internal VideoLimits ForEditor(string folder) => string.Equals(Folder, folder, StringComparison.OrdinalIgnoreCase)
        ? this : new VideoLimits(folder, DefaultGigabytes);
    internal bool Enabled => Gigabytes > 0 || Days > 0 || Before.HasValue;
    internal bool Applies(string folder) => Enabled && !string.IsNullOrWhiteSpace(folder) &&
        string.Equals(Folder, Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase);
}
internal sealed record RetentionCandidate(string Game, long Bytes, DateTime Written);
internal sealed record RetentionPlan(long Total, List<RetentionCandidate> Remove, long Remaining)
{
    internal long Saved => Total - Remaining;
    internal static string FormatBytes(long bytes) => bytes switch
    {
        >= 1073741824 => $"{bytes / 1073741824d:N2} GiB",
        >= 1048576 => $"{bytes / 1048576d:N1} MiB",
        >= 1024 => $"{bytes / 1024d:N1} KiB",
        _ => $"{bytes:N0} B"
    };
    internal string Estimate => $"Estimated savings · {Remove.Count:N0} video{(Remove.Count == 1 ? "" : "s")} · {FormatBytes(Saved)}";
}

internal static class VideoRetention
{
    private static bool Linked(FileSystemInfo item) => item.LinkTarget != null || item.Attributes.HasFlag(FileAttributes.ReparsePoint);

    internal static RetentionPlan Plan(VideoLimits settings, HashSet<string> keep, DateTime now, CancellationToken token = default)
        => Inspect(settings, keep, now, token);

    internal static long Usage(string folder, CancellationToken token = default) =>
        Inspect(new VideoLimits(folder), null, DateTime.UtcNow, token).Total;

    private static RetentionPlan Inspect(VideoLimits settings, HashSet<string>? keep, DateTime now, CancellationToken token)
    {
        var root = new DirectoryInfo(settings.Folder);
        if ((keep != null && !settings.Enabled) || !root.Exists || Linked(root) || !root.Name.Equals("Recordings", StringComparison.OrdinalIgnoreCase))
            return new(0, [], 0);
        long total = 0;
        var candidates = new List<RetentionCandidate>();
        // Count active recordings only. Only a completed game's exact capture is eligible.
        void Visit(DirectoryInfo folder, string? eligible)
        {
            foreach (var file in folder.EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (Linked(file)) continue;
                if (file is DirectoryInfo sub)
                {
                    if (folder == root && sub.Name.Equals("Archive", StringComparison.OrdinalIgnoreCase)) continue;
                    string? game = null;
                    if (keep != null && folder == root && Regex.Match(sub.Name, @"^(Game_-?[1-9]\d*)_[a-zA-Z0-9_-]+$") is { Success: true } m)
                        game = Path.Combine(sub.FullName, m.Groups[1].Value);
                    Visit(sub, game);
                }
                else if (file is FileInfo info)
                {
                    total += info.Length;
                    if (keep != null && eligible != null && !keep.Contains(eligible) && info.FullName.Equals(eligible + "_Video.mp4", StringComparison.OrdinalIgnoreCase)
                        && File.Exists(eligible + "_DraftData.json") && File.Exists(eligible + "_ParsedPostGameData.json"))
                        candidates.Add(new(eligible, info.Length, info.LastWriteTimeUtc));
                }
            }
        }
        Visit(root, null);
        return SelectForRemoval(settings, now, total, candidates);
    }

    internal static RetentionPlan SelectForRemoval(VideoLimits settings, DateTime now, long total,
        IEnumerable<RetentionCandidate> candidates)
    {
        long remaining = total;
        var remove = new List<RetentionCandidate>();
        foreach (var file in candidates.OrderBy(f => f.Written).ThenBy(f => f.Game))
        {
            if ((settings.Days > 0 && file.Written < now.AddDays(-settings.Days)) ||
                (settings.Before.HasValue && file.Written < settings.Before.Value.Date.ToUniversalTime()) ||
                (settings.Gigabytes > 0 && remaining > settings.Gigabytes * 1073741824L))
            {
                remove.Add(file);
                remaining -= file.Bytes;
            }
        }
        return new(total, remove, remaining);
    }

    internal static bool Delete(VideoLimits limits, RetentionCandidate candidate)
    {
        var file = new FileInfo(candidate.Game + "_Video.mp4");
        var plan = RecordingHistoryFiles.GetDeletePlan(candidate.Game);
        if (!limits.Applies(plan.RecordingsRoot) || !file.Exists || Linked(file.Directory!.Parent!) || Linked(file.Directory) ||
            Linked(file) || file.Length != candidate.Bytes || file.LastWriteTimeUtc != candidate.Written ||
            !File.Exists(candidate.Game + "_DraftData.json") || !File.Exists(candidate.Game + "_ParsedPostGameData.json")) return false;
        file.Delete();
        return true;
    }
}
