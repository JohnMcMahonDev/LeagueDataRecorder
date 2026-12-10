using System.Diagnostics;
using System.Globalization;

namespace League_Data_Recorder;

internal static class GameClipExporter
{
    internal static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
    internal static IReadOnlyList<string> Arguments(string video, string audio, string output,
        double start, double end, double offset, string encoder = "libx264")
    {
        if (!double.IsFinite(start) || !double.IsFinite(end) || !double.IsFinite(offset) || start < 0 || end <= start)
            throw new ArgumentException("Choose a valid clip interval.");
        double duration = end - start, audioStart = Math.Max(0, start - offset), delay = Math.Max(0, offset - start);
        string filter = $"[1:a]atrim=start={Number(audioStart)}:duration={Number(duration)},asetpts=PTS-STARTPTS," +
            $"adelay={Number(delay * 1000)}:all=1,apad,atrim=duration={Number(duration)}[comms]";
        string[] encoding = encoder switch
        {
            "libx264" => ["-preset", "veryfast", "-crf", "20"],
            "mpeg4" => ["-q:v", "3"],
            _ => ["-b:v", "6M"]
        };
        return ["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-ss", Number(start), "-i", video, "-i", audio,
            "-filter_complex", filter, "-map", "0:v:0", "-map", "[comms]", "-t", Number(duration),
            "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2", "-c:v", encoder, ..encoding, "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", output];
    }

    private static async Task<(int Code, string Output, string Error)> RunAsync(string executable,
        IEnumerable<string> arguments, CancellationToken token)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string arg in arguments) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Could not start FFmpeg.");
        var error = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEndAsync();
        try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
        catch
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(error, stdout).ConfigureAwait(false);
            throw;
        }
        return (process.ExitCode, await stdout.ConfigureAwait(false), await error.ConfigureAwait(false));
    }
    internal static async Task ExportAsync(VideoReviewMedia media, string output, double start, double end,
        CancellationToken token = default, string? executable = null)
    {
        if (media.VideoPath is null || media.AudioPath is null)
            throw new InvalidOperationException("Clip export needs a saved video and voice WAV.");
        string ffmpeg = executable ?? AssetPaths.Resolve("tools/ffmpeg/bin/ffmpeg.exe");
        if (!File.Exists(ffmpeg)) throw new FileNotFoundException("FFmpeg is unavailable. Download the recording tools in Settings first.", ffmpeg);
        output = Path.GetFullPath(output);
        if (output.Equals(Path.GetFullPath(media.VideoPath), StringComparison.OrdinalIgnoreCase) ||
            output.Equals(Path.GetFullPath(media.AudioPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a new file for the clip.");
        double length = await Task.Run(() => Mp4VideoTimeline.Read(media.VideoPath).DurationSeconds, token).ConfigureAwait(false);
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start || end > length + .1)
            throw new ArgumentException("The clip must fall inside the video duration.");
        var gate = VideoReviewTiming.AudioTimelineGateForFile(media.AudioPath);
        await gate.WaitAsync(token).ConfigureAwait(false);
        string temporary = Path.Combine(Path.GetDirectoryName(output)!, ".clip-" + Guid.NewGuid().ToString("N") + ".mp4");
        try
        {
            // Re-read under the audio gate so a newly aligned WAV uses its matching offset.
            var current = VideoReviewMedia.Read(media.GamePath);
            var probe = await RunAsync(ffmpeg, ["-hide_banner", "-encoders"], token).ConfigureAwait(false);
            var encoders = probe.Output.Split('\n').Select(line => line.Split((char[]?)null,
                StringSplitOptions.RemoveEmptyEntries)).Where(parts => parts.Length >= 2 && parts[0].Length == 6)
                .Select(parts => parts[1]).ToHashSet(StringComparer.Ordinal);
            string[] candidates = ["libx264", "h264_mf", "libopenh264", "mpeg4"];
            if (probe.Code != 0 || !encoders.Contains("aac") || !candidates.Any(encoders.Contains))
                throw new IOException("This FFmpeg build has no supported video/AAC encoder. Download the recording tools again in Settings.");
            var failures = new List<string>();
            foreach (string encoder in candidates.Where(encoders.Contains))
            {
                token.ThrowIfCancellationRequested();
                var result = await RunAsync(ffmpeg, Arguments(current.VideoPath!, current.AudioPath!, temporary,
                    start, Math.Min(end, length), current.AudioOffset + current.ReviewTiming.AudioCorrectionSeconds,
                    encoder), token).ConfigureAwait(false);
                if (result.Code == 0 && File.Exists(temporary) && new FileInfo(temporary).Length > 0)
                {
                    token.ThrowIfCancellationRequested();
                    File.Move(temporary, output, overwrite: true);
                    return;
                }
                failures.Add(encoder + ": " + result.Error[..Math.Min(result.Error.Length, 1200)]);
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            throw new IOException("Clip export failed. " + string.Join("\n", failures));
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            finally { gate.Release(); }
        }
    }
}
