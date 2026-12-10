namespace League_Data_Recorder;

internal sealed record VideoRenderingSettings
{
    public int Height { get; init; } = 720;
    public int Framerate { get; init; } = 30;
    public int Bitrate { get; init; } = 6_000_000;
    public bool FixedFramerate { get; init; }
    public bool LowLatency { get; init; } = true;
    public bool UseHardwarePlayback { get; init; } = true;
    public bool PauseReviewWhenInactive { get; init; } = true;

    internal int Width => Height == 480 ? 854 : Height * 16 / 9;

    internal VideoRenderingSettings Validate() => this with
    {
        Height = Height is 480 or 720 or 1080 ? Height : 720,
        Framerate = Framerate is 15 or 24 or 30 or 60 ? Framerate : 30,
        Bitrate = Math.Clamp(Bitrate, 1_000_000, 30_000_000),
    };
}
