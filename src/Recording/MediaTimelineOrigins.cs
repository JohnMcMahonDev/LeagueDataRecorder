namespace League_Data_Recorder;

// File time zero is independent of League game time zero. In particular,
// loading-screen footage belongs to the MP4 timeline and must not be discarded
// from the voice offset merely because the WAV was trimmed by an older build.
internal static class MediaTimelineOrigins
{
    internal static double? Video(GameMediaTiming? timing) => Finite(timing?.VideoTrimmed == true
        ? timing.GameStartClockSeconds : timing?.VideoFileStartClockSeconds);

    internal static double? Audio(GameMediaTiming? timing, VideoReviewTiming? review = null)
    {
        if (review?.AudioAlignedToVideo == true) return Video(timing);
        if (timing is null) return null;
        if (timing.AlignedAudioFileStartClockSeconds is double aligned)
            return Finite(aligned);
        // Explicit video alignment was introduced with its own origin. Before
        // that, AudioTrimmed meant "trimmed to game start", even when video
        // trimming failed or was disabled. Never substitute the MP4 origin here.
        return Finite(timing.AudioTrimmed ? timing.GameStartClockSeconds
            : timing.AudioFileStartClockSeconds + timing.SpectatorVoiceLeadSeconds);
    }

    internal static double? PlaybackVideo(GameMediaTiming? timing, string gamePath, out string note)
    {
        note = "";
        if (Video(timing) is double saved) return saved;
        if (timing?.VideoTrimmed != true && timing?.VideoFirstRecordedFrameNumber is null or 1 &&
            Finite(timing?.VideoFirstFrameReadyClockSeconds) is double first &&
            timing?.VideoTimingError?.StartsWith("Video timing cannot be verified:", StringComparison.Ordinal) == true)
        {
            try
            {
                var video = Mp4VideoTimeline.Read(gamePath + "_Video.mp4");
                note = "Using an approximate video capture anchor recovered automatically from the first-frame clock and saved MP4.";
                return Finite(first - video.FirstFrameEndSeconds);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
            { note = "The saved MP4 timing could not be recovered: " + ex.Message; }
        }
        return null;
    }

    // Timeline markers may use a clearly labelled estimate when the capture
    // frame count failed verification. Audio alignment continues to use Video().
    internal static bool TryGameToVideoShift(GameMediaTiming? timing, string gamePath,
        out double shift, out string note)
    {
        shift = 0;
        note = "";
        if (Finite(timing?.GameStartClockSeconds) is not double game)
        {
            note = "The recording has no saved League game-clock anchor. Event positions cannot be recovered from match history alone.";
            return false;
        }
        double? video = Video(timing);
        if (video is null && timing?.VideoTrimmed != true && timing?.VideoFirstRecordedFrameNumber is null or 1 &&
            Finite(timing?.VideoFirstFrameReadyClockSeconds) is double first &&
            timing?.VideoTimingError?.StartsWith("Video timing cannot be verified:", StringComparison.Ordinal) == true)
        {
            try
            {
                // Validate the actual MP4, including edits and composition offsets.
                // Do not guess from nominal FPS, total duration, or file dates.
                var saved = Mp4VideoTimeline.Read(gamePath + "_Video.mp4");
                video = Finite(first - saved.FirstFrameEndSeconds);
                note = "Timeline timing is approximate because video capture timing could not be fully verified.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
            {
                note = "The saved MP4 timing could not be recovered: " + ex.Message;
                return false;
            }
        }
        if (video is not double origin || !double.IsFinite(game - origin))
        {
            note = "The recording has no usable video capture anchor." +
                (string.IsNullOrWhiteSpace(timing?.VideoTimingError) ? "" : " " + timing.VideoTimingError);
            return false;
        }
        shift = game - origin;
        return true;
    }

    private static double? Finite(double? value) => value is double seconds && double.IsFinite(seconds)
        ? seconds : null;
}
