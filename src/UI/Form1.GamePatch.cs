using System.Text.Json;

namespace League_Data_Recorder;

public partial class Form1
{
    private GamePatch? latestKnownPatch;
    private readonly Dictionary<string, GamePatch?> recordingPatches = new(StringComparer.OrdinalIgnoreCase);

    private string RecordingPatchLabel(string path)
    {
        if (!recordingPatches.TryGetValue(path, out var patch))
            recordingPatches[path] = patch = GamePatch.Read(path);
        return patch is null ? "Patch unknown" : (patch.IsBefore(latestKnownPatch) ? "⚠ Old patch " : "Patch ") + patch.Label;
    }

    private void UpdateKnownPatch(string catalog)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(catalog));
        var patch = GamePatch.FromJson(json.RootElement);
        if (patch is null || latestKnownPatch == patch) return;
        latestKnownPatch = patch;
        foreach (ListViewItem item in historyScrollView.Items)
            ApplyRecordingPatch(item);
        UpdateSelectedPatch();
    }

    private void ApplyRecordingPatch(ListViewItem item)
    {
        if (item.SubItems.Count < 2) return;
        item.SubItems[1].Text = RecordingDurationLabel(item) + " · " + RecordingPatchLabel(item.Name);
        bool expired = IsRecordingPatchExpired(item.Name);
        item.UseItemStyleForSubItems = false;
        item.ForeColor = AppTheme.Text;
        item.SubItems[1].ForeColor = expired ? AppTheme.Error : AppTheme.Muted;
        if (item.SubItems.Count > 2) item.SubItems[2].ForeColor = AppTheme.Text;
        item.ToolTipText = item.Text + " · " + item.SubItems[1].Text +
            (item.SubItems.Count > 2 && item.SubItems[2].Text.Length > 0 ? " · " + item.SubItems[2].Text : "") +
            (IsRecordingPatchExpired(item.Name) ? " · Previous patch" : "");
    }

    private void RefreshRecordingPatch(string path)
    {
        recordingPatches[path] = GamePatch.Read(path);
        if (historyScrollView.Items.ContainsKey(path)) ApplyRecordingPatch(historyScrollView.Items[path]!);
        if (GetSelectedRecording()?.Name == path) UpdateSelectedPatch();
    }

    private bool IsRecordingPatchExpired(string path)
    {
        if (!recordingPatches.TryGetValue(path, out var patch)) recordingPatches[path] = patch = GamePatch.Read(path);
        return patch?.IsBefore(latestKnownPatch) == true;
    }

    private string? ReplayUnavailableReason(string path)
    {
        if (!recordingPatches.TryGetValue(path, out var patch)) recordingPatches[path] = patch = GamePatch.Read(path);
        return ReplayAvailability.UnavailableReason(path, patch, latestKnownPatch);
    }

    private static string RecordingDurationLabel(ListViewItem item) => item.SubItems[1].Text.Split(" · ")[0];

    private void UpdateSelectedPatch()
    {
        var selected = GetSelectedRecording();
        gameMetadataLabel.Text = selected is null ? "" : $"{selected.Text}  ·  {selected.SubItems[1].Text}";
        gameMetadataLabel.ForeColor = selected is not null && IsRecordingPatchExpired(selected.Name) ? AppTheme.Error : AppTheme.Muted;
        UpdateHistoryActions();
        if (selected is null) return;
        string patch = RecordingPatchLabel(selected.Name);
        historyToolTip.SetToolTip(gameMetadataLabel, IsRecordingPatchExpired(selected.Name)
            ? $"{patch} · Recorded before the latest available patch {latestKnownPatch!.Label}."
            : patch);
    }
}
