namespace League_Data_Recorder;

public partial class Form1
{
    private Label storageAmount = null!, storagePolicy = null!;
    private Panel storageTrack = null!, storageFill = null!;
    private CancellationTokenSource? storageScan;
    private double storageFraction;

    private void InitializeStorageUsage()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 2, Margin = new Padding(0, 6, 0, 2) };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 7));
        storageAmount = AnalysisLabel("Recordings", true);
        storagePolicy = AnalysisLabel("Checking usage…");
        storageAmount.AutoEllipsis = storagePolicy.AutoEllipsis = true;
        var manage = WorkspaceButton("Storage", 80);
        manage.Anchor = AnchorStyles.Right;
        manage.Click += (_, _) => ConfigureVideoCleanup();
        storageTrack = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Raised, Margin = new Padding(0, 2, 0, 0) };
        storageFill = new Panel { Dock = DockStyle.Left, BackColor = AppTheme.Accent, Width = 0 };
        storageTrack.Controls.Add(storageFill);
        storageTrack.SizeChanged += (_, _) => UpdateStorageBar();
        panel.Controls.Add(storageAmount, 0, 0);
        panel.Controls.Add(storagePolicy, 0, 1);
        panel.Controls.Add(manage, 1, 0); panel.SetRowSpan(manage, 2);
        panel.Controls.Add(storageTrack, 0, 2); panel.SetColumnSpan(storageTrack, 2);
        historyListLayout.RowCount = 4;
        historyListLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        historyListLayout.Controls.Add(panel, 0, 3);
        var timer = new System.Windows.Forms.Timer(components) { Interval = 60000 };
        timer.Tick += async (_, _) => { if (storageScan == null) await RefreshStorageUsageAsync(); };
        timer.Start();
        folderTextBox.TextChanged += async (_, _) => await RefreshStorageUsageAsync();
    }

    private void UpdateStorageBar()
    {
        storageFill.Width = (int)Math.Round(storageTrack.ClientSize.Width * Math.Clamp(storageFraction, 0d, 1d));
        storageFill.BackColor = storageFraction >= 1 ? AppTheme.Error : AppTheme.Accent;
    }

    private async Task RefreshStorageUsageAsync()
    {
        if (shuttingDownServices || IsDisposed || storageAmount == null || tabControl1.SelectedTab != historyPageTab) return;
        storageScan?.Cancel();
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(backgroundServices.Token);
        storageScan = scan;
        try
        {
            string root = Path.GetFullPath(SharingRecordingsRoot());
            await Task.Delay(120, scan.Token);
            long used = await Task.Run(() => VideoRetention.Usage(root, scan.Token), scan.Token);
            if (scan.IsCancellationRequested || IsDisposed) return;
            var limits = videoLimits.ForEditor(root);
            long cap = limits.Gigabytes * 1073741824L;
            storageFraction = cap > 0 ? (double)used / cap : 0;
            storageAmount.Text = cap > 0 ? $"{used / 1073741824d:0.0} / {limits.Gigabytes} GB" : $"{RetentionPlan.FormatBytes(used)} used";
            storagePolicy.Text = !limits.Enabled ? "Auto-delete off" : !videoLimits.Applies(root) ? "Review to enable" :
                cap > 0 ? $"Auto-delete · {storageFraction:P0}" : "Age cleanup on";
            historyToolTip.SetToolTip(storageAmount, $"Recordings folder · {RetentionPlan.FormatBytes(used)}\n{root}");
            historyToolTip.SetToolTip(storagePolicy, "Includes active audio, clips and game data. Archived games are excluded. Only eligible recording videos can be removed.");
            UpdateStorageBar();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (IsDisposed || scan.IsCancellationRequested) return;
            storageAmount.Text = "Usage unavailable";
            storagePolicy.Text = "Check folder";
            historyToolTip.SetToolTip(storageAmount, ex.Message);
            storageFraction = 0;
            UpdateStorageBar();
        }
        finally { if (storageScan == scan) storageScan = null; }
    }
}
