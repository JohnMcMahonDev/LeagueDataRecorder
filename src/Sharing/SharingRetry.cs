namespace League_Data_Recorder;

internal sealed class SharingRetry
{
    private int failures;
    private DateTimeOffset next;
    internal bool Paused { get; private set; }
    internal bool Ready(DateTimeOffset now) => !Paused && now >= next;

    internal bool Fail(bool running, DateTimeOffset now)
    {
        failures++;
        Paused = !running || failures >= 3;
        next = now.AddMinutes(failures);
        return failures == 1 || Paused;
    }

    internal void Reset()
    {
        failures = 0;
        Paused = false;
        next = default;
    }

    internal static bool HasWork(IEnumerable<GameShareEntry> entries, DateTimeOffset now) =>
        entries.Any(e => !e.Stopped && e.ImportedTo is null && e.Link.Expires > now);
}
