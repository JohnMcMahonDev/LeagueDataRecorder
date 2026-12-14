namespace League_Data_Recorder;

public partial class Form1
{
    private VideoLimits videoLimits = new();
    private bool cleaningVideos;
    private bool editingVideoLimits;

    private void InitializeVideoRetention()
    {
        try { videoLimits = PreferenceFiles.Load<StoragePreferences>("storage.json").Limits ?? new(); }
        catch (Exception ex) { AppendToLog("Video cleanup disabled. " + ex.Message); }
        InitializeStorageUsage();
        var timer = new System.Windows.Forms.Timer(components) { Interval = 3600000 };
        Shown += async (_, _) => { timer.Start(); await RunVideoRetentionAsync(); };
        timer.Tick += async (_, _) => await RunVideoRetentionAsync();
    }

    private sealed class StoragePreferences { public VideoLimits? Limits { get; set; } }
    private HashSet<string> ProtectedVideos(string? recent = null)
    {
        var keep = new HashSet<string>(bookmarkedRecordings, StringComparer.OrdinalIgnoreCase);
        foreach (string? path in new[] { recent, transcribingGamePath, GetSelectedRecording()?.Name })
            if (path != null) keep.Add(path);
        return keep;
    }

    private async Task RunVideoRetentionAsync(string? recent = null, RetentionPlan? confirmed = null)
    {
        if (editingVideoLimits || cleaningVideos || shuttingDownServices || deletingRecording || !videoLimits.Enabled) return;
        cleaningVideos = true;
        try
        {
            var limits = videoLimits;
            if (!limits.Applies(SharingRecordingsRoot())) return;
            var token = backgroundServices.Token;
            var keep = ProtectedVideos(recent);
            var plan = confirmed ?? await Task.Run(() => VideoRetention.Plan(limits, keep, DateTime.UtcNow, token), token);
            int count = 0;
            foreach (var file in plan.Remove)
            {
                if (IsDisposed || shuttingDownServices || deletingRecording || videoLimits != limits || !limits.Applies(SharingRecordingsRoot())) break;
                if (ProtectedVideos(recent).Contains(file.Game)) continue;
                try { if (VideoRetention.Delete(limits, file)) count++; }
                catch (IOException ex) { AppendToLog("Skipped busy video. " + ex.Message); }
                await Task.Yield();
            }
            if (!IsDisposed && count > 0) AppendToLog($"Storage cleanup removed {count} video(s). Game data and audio were kept.");
            if (!IsDisposed && limits.Gigabytes > 0 && plan.Remaining > limits.Gigabytes * 1073741824L)
                AppendToLog("Storage limit cannot be reached using eligible videos. Check pinned games and other files.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Recovery("Video cleanup stopped", ex.Message, "Storage", ConfigureVideoCleanup); }
        finally { cleaningVideos = false; _ = RefreshStorageUsageAsync(); }
    }

    private void ConfigureVideoCleanup()
    {
        if (editingVideoLimits) return;
        if (cleaningVideos)
        {
            MessageBox.Show(this, "Cleanup is running. Open Storage again after it finishes.", "Video cleanup");
            return;
        }
        string folder = SharingRecordingsRoot();
        if (!Directory.Exists(folder))
        { MessageBox.Show(this, "Choose a valid recording folder on Home first.", "Video cleanup"); return; }
        folder = Path.GetFullPath(folder);
        var limits = videoLimits.ForEditor(folder);
        using var window = new Form { Text = "Storage · automatic video cleanup", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(620, 530), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            Padding = new Padding(18), Font = Font };
        var layout = new TableLayoutPanel { RowCount = 8, ColumnCount = 2, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        foreach (int h in new[] { 44, 42, 42, 42, 70, 40, 152, 50 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        void Wide(Control control, int row) { layout.Controls.Add(control, 0, row); layout.SetColumnSpan(control, 2); }
        Wide(AnalysisLabel(folder, true), 0);
        NumericUpDown Number(string caption, int row, int value)
        {
            var input = new NumericUpDown { Minimum = 0, Maximum = 100000, Value = Math.Clamp(value, 0, 100000), Dock = DockStyle.Top };
            layout.Controls.Add(AnalysisLabel(caption), 0, row); layout.Controls.Add(input, 1, row);
            return input;
        }
        var size = Number("Folder size limit in GB · 0 disables", 1, limits.Gigabytes);
        var age = Number("Maximum age in days · 0 disables", 2, limits.Days);
        var date = AnalysisDate("Delete videos saved before date");
        date.Value = limits.Before ?? DateTime.Today; date.Checked = limits.Before.HasValue;
        layout.Controls.Add(AnalysisLabel("Delete videos saved before"), 0, 3); layout.Controls.Add(date, 1, 3);
        Wide(AnalysisLabel("Any enabled rule can remove completed MP4s, oldest first. Pinned and selected games are protected. Audio, transcripts, clips and game data stay. Runs at startup, hourly and after a game."), 4);
        var preview = AnalysisLabel("Estimating…", true);
        Wide(preview, 5);
        var affected = new ListBox
        {
            Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true,
            AccessibleName = "Videos eligible for deletion"
        };
        Wide(affected, 6);
        var save = WorkspaceButton("Save", 100);
        var cancel = WorkspaceButton("Cancel", 100);
        cancel.Click += (_, _) => window.Close();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange([save, cancel]); Wide(buttons, 7);
        window.Controls.Add(layout); AppTheme.Apply(window);

        CancellationTokenSource? scan = null;
        RetentionPlan? estimate = null, approved = null;
        VideoLimits? previewed = null;
        VideoLimits Selected() => new(folder, (int)size.Value, (int)age.Value, date.Checked ? date.Value.Date : null);
        async void Preview(object? sender, EventArgs e)
        {
            scan?.Cancel();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(backgroundServices.Token);
            scan = cts;
            var chosen = Selected();
            estimate = null;
            previewed = null;
            save.Enabled = false;
            affected.Items.Clear();
            preview.Text = "Estimating…";
            try
            {
                if (!chosen.Enabled)
                {
                    preview.Text = "Cleanup off · 0 videos · 0 B saved";
                    previewed = chosen;
                    save.Enabled = true;
                    return;
                }
                var keep = ProtectedVideos();
                await Task.Delay(200, cts.Token);
                var plan = await Task.Run(() => VideoRetention.Plan(chosen, keep, DateTime.UtcNow, cts.Token), cts.Token);
                if (cts.IsCancellationRequested || window.IsDisposed || chosen != Selected()) return;
                estimate = plan;
                previewed = chosen;
                preview.Text = plan.Estimate;
                affected.Items.AddRange(plan.Remove.Select(f =>
                    $"{f.Written.ToLocalTime():yyyy-MM-dd}    {RetentionPlan.FormatBytes(f.Bytes)}    {Path.GetRelativePath(folder, f.Game)}_Video.mp4"
                ).ToArray());
                save.Enabled = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!cts.IsCancellationRequested && !window.IsDisposed) preview.Text = "Estimate failed. " + ex.Message;
            }
            finally { if (scan == cts) scan = null; }
        }
        window.Shown += Preview;
        size.ValueChanged += Preview;
        age.ValueChanged += Preview;
        date.ValueChanged += Preview;
        window.FormClosed += (_, _) => scan?.Cancel();
        save.Click += (_, _) =>
        {
            var chosen = Selected();
            var plan = estimate;
            if (previewed != chosen) { Preview(null, EventArgs.Empty); return; }
            if (chosen.Enabled && (plan == null || MessageBox.Show(window,
                $"Permanently delete {plan.Remove.Count:N0} video(s) now?\nEstimated space saved: {RetentionPlan.FormatBytes(plan.Saved)}.\n\nFuture matching videos will be deleted automatically.",
                "Confirm video cleanup", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)) return;
            try
            {
                PreferenceFiles.Save("storage.json", new StoragePreferences { Limits = chosen });
                videoLimits = chosen;
                approved = plan;
                window.Close();
            }
            catch (Exception ex) { MessageBox.Show(window, ex.Message, "Could not save cleanup settings"); }
        };
        editingVideoLimits = true;
        try { window.ShowDialog(this); }
        finally { editingVideoLimits = false; scan?.Cancel(); }
        if (approved != null) _ = RunVideoRetentionAsync(confirmed: approved);
        else _ = RefreshStorageUsageAsync();
    }
}
