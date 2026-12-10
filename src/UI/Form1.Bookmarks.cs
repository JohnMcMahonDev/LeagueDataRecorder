using System.Text.Json;

namespace League_Data_Recorder;

public partial class Form1
{
    private HashSet<string> bookmarkedRecordings = new(StringComparer.OrdinalIgnoreCase);
    private void InitializeRecordingBookmarks()
    {
        try { bookmarkedRecordings = new(PreferenceFiles.Load<List<string>>("bookmarked-games.json") ?? [], StringComparer.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { AppendToLog("Bookmarks could not be loaded: " + ex.Message); }
        var item = new ToolStripMenuItem("Bookmark game");
        recordingActionsMenu.Items.Insert(0, item);
        recordingActionsMenu.Opening += (_, _) =>
        {
            string? path = GetSelectedRecording()?.Name;
            item.Enabled = path is not null;
            item.Text = path is not null && bookmarkedRecordings.Contains(path) ? "Remove bookmark" : "Bookmark game (pin to top)";
        };
        item.Click += async (_, _) =>
        {
            string? path = GetSelectedRecording()?.Name;
            if (path is null) return;
            bool wasSet = bookmarkedRecordings.Remove(path);
            if (!wasSet) bookmarkedRecordings.Add(path);
            try { PreferenceFiles.Save("bookmarked-games.json", bookmarkedRecordings.ToArray()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (wasSet) bookmarkedRecordings.Add(path); else bookmarkedRecordings.Remove(path);
                MessageBox.Show(this, "Could not save bookmark: " + ex.Message, "Bookmarks", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            await RefreshRecordingsListAsync(Path.GetDirectoryName(Path.GetDirectoryName(path))!);
        };
    }
}
