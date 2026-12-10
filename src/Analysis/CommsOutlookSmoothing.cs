namespace League_Data_Recorder;

internal sealed record CommsOutlookWindow(double Start, double End, double Vibe, double SpeechSeconds);

internal static class CommsOutlookSmoothing
{
    internal const int WindowSeconds = 60;

    // Weight only the measured portion of the preceding minute. Missing audio
    // has no score, and no points are inserted into silent gaps.
    internal static IReadOnlyList<CommsOutlookWindow> Smooth(IEnumerable<CommsOutlookWindow> source)
    {
        var windows = source.Where(w => double.IsFinite(w.Start) && double.IsFinite(w.End)
            && w.End > w.Start && double.IsFinite(w.Vibe)).OrderBy(w => w.Start).ToArray();
        var result = new List<CommsOutlookWindow>(windows.Length);
        int first = 0;
        for (int i = 0; i < windows.Length; i++)
        {
            var current = windows[i];
            double start = current.End - WindowSeconds, total = 0, weight = 0;
            while (first < i && windows[first].End <= start) first++;
            for (int j = first; j <= i; j++)
            {
                var sample = windows[j];
                double overlap = Math.Max(0, Math.Min(current.End, sample.End) - Math.Max(start, sample.Start));
                total += Math.Clamp(sample.Vibe, 0, 1) * overlap;
                weight += overlap;
            }
            result.Add(current with { Vibe = total / weight });
        }
        return result;
    }
}
