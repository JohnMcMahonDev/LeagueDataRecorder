namespace League_Data_Recorder;

public partial class Form1
{
    private async Task ShowExampleAsync(GameExample sample)
    {
        try
        {
            if (gameWorkspace == null) return;
            tabControl1.SelectedTab = historyPageTab;
            gameWorkspace.SelectedIndex = 0;
            await RefreshRecordingsListAsync(GetRecordingDir("Recordings"), selectPath: sample.Path);
            if (IsDisposed || Disposing || tabControl1.SelectedTab != historyPageTab) return;
            if (!string.Equals(GetSelectedRecording()?.Name, sample.Path, StringComparison.OrdinalIgnoreCase)
                || !File.Exists(sample.Path + "_Video.mp4"))
            {
                historyListStatus.Text = "Example unavailable. Refresh stats to update the games list.";
                return;
            }
            if (sample.Time is not double at) return;
            double? shift = await Task.Run(() =>
            {
                using var files = new ReviewTimelineFiles(sample.Path);
                return files.Shift;
            });
            if (IsDisposed || Disposing || tabControl1.SelectedTab != historyPageTab ||
                GetSelectedRecording()?.Name != sample.Path || gameWorkspace.SelectedIndex != 0) return;
            historyListStatus.Text = $"Example · {(int)at/60}:{(int)at%60:00} game time" + (shift == null ? " · estimated sync" : "");
            videoReview?.PlayExample(sample.Path, GameExample.VideoStart(at, shift));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (!IsDisposed && !Disposing) historyListStatus.Text = "Could not open example. " + ex.Message;
        }
    }
}
