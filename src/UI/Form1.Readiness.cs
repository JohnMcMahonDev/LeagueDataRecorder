using System.Diagnostics;

namespace League_Data_Recorder;

public partial class Form1
{
    private readonly List<GameRecord> pendingGameSaves = [];
    private readonly SemaphoreSlim retrySaveGate = new(1, 1);
    private bool retryAudioRequested;
    private readonly Dictionary<string, Form> recoveryWindows = [];

    private async Task RetryGameSavesAsync()
    {
        await retrySaveGate.WaitAsync();
        try
        {
            foreach (var game in pendingGameSaves.ToArray())
            {
                try
                {
                    await SaveGameDataAsync(game.gameData.gameId!.Value, game.gameData, game.champSelectData, game.postGameData);
                    pendingGameSaves.Remove(game);
                }
                catch (Exception ex)
                {
                    Recovery("Game save failed", ex.Message, "Open folder", OpenRecordingFolder);
                    break;
                }
            }
        }
        finally { retrySaveGate.Release(); }
    }

    private void OpenRecordingFolder()
    {
        if (!Directory.Exists(folderTextBox.Text)) { tabControl1.SelectedTab = recordingPageTab; return; }
        Process.Start(new ProcessStartInfo(Path.GetFullPath(folderTextBox.Text)) { UseShellExecute = true });
    }

    private void OfferAudioRetry(string message)
    {
        var game = currentGameData;
        Recovery("Voice capture unavailable", message + " Other capture continues. Retry will start audio from now.",
            "Retry audio", () =>
            {
                if (game != null && currentGameData == game && game.mediaTiming.GameEndClockSeconds is null)
                    retryAudioRequested = true;
                else tabControl1.SelectedTab = recordingPageTab;
            });
    }

    private sealed class RecoveryWindow : Form
    {
        protected override bool ShowWithoutActivation => true;
    }

    // Never block the gameflow poll or the other capture streams while a warning is open.
    private void Recovery(string title, string message, string action, Action recover)
    {
        if (IsDisposed || Disposing || shuttingDownServices) return;
        AppendToLog(title + " · " + message);
        if (recoveryWindows.TryGetValue(title, out var existing)) existing.Close();
        var window = new RecoveryWindow { Text = title, ClientSize = new Size(475, 190), StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Padding = new Padding(16),
            BackColor = AppTheme.Background, ForeColor = AppTheme.Text, Font = Font };
        var bar = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, Height = 42 };
        var retry = WorkspaceButton(action, 142);
        var close = WorkspaceButton("Dismiss", 96);
        close.Click += (_, _) => window.Close();
        retry.Click += (_, _) =>
        {
            window.Close();
            try { recover(); }
            catch (Exception ex) { AppendToLog(title + " · " + ex.Message); }
        };
        bar.Controls.AddRange([retry, close]);
        window.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, Text = message, Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical, BackColor = AppTheme.Background, ForeColor = AppTheme.Text });
        window.Controls.Add(bar);
        recoveryWindows[title] = window;
        window.FormClosed += (_, _) => recoveryWindows.Remove(title);
        AppTheme.Apply(window);
        window.Show(this);
    }

    private Control CreateReadinessPanel()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8), ColumnCount = 3, RowCount = 3,
            Padding = new Padding(10, 6, 8, 6), BackColor = AppTheme.Surface };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        foreach (int h in new[] { 36, 30, 30 }) panel.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        var header = AnalysisLabel("Ready to record?", true);
        panel.Controls.Add(header, 0, 0);
        var detect = WorkspaceButton("Detect voice", 114);
        var check = WorkspaceButton("Recheck", 86);
        panel.Controls.Add(detect, 1, 0); panel.Controls.Add(check, 2, 0);
        var labels = new[] { "League", "Discord", "Mic", "Storage" }.Select((name, i) =>
        {
            var label = AnalysisLabel(name + " · Checking…");
            label.AccessibleName = name;
            label.AutoEllipsis = true;
            panel.Controls.Add(label, i % 2, 1 + i / 2);
            if (i % 2 == 1) panel.SetColumnSpan(label, 2);
            return label;
        }).ToArray();
        void ShowResult(int i, ReadinessCheck result)
        {
            var label = labels[i];
            label.Text = label.AccessibleName + " · " + result.Text;
            label.ForeColor = result.Ready == true ? AppTheme.Success : result.Ready == false ? AppTheme.Error : AppTheme.Muted;
            historyToolTip.SetToolTip(label, result.Detail);
        }
        bool busy = false;
        async Task RefreshAsync(bool choose = false)
        {
            if (busy || IsDisposed || Disposing || shuttingDownServices || tabControl1.SelectedTab != recordingPageTab) return;
            string path = folderTextBox.Text;
            var source = SelectedVoiceSource;
            busy = true; check.Enabled = detect.Enabled = false;
            try
            {
                var phase = Task.Run(_leagueClientApi.GetGameflowPhaseAsync);
                var state = await Task.Run(() => RecordingReadiness.Probe(path, source));
                string? flow = (await phase)?.Trim().Trim('"');
                if (IsDisposed || Disposing || shuttingDownServices || source != SelectedVoiceSource || path != folderTextBox.Text) return;
                ShowResult(0, string.IsNullOrWhiteSpace(flow) ? new("Offline", false, "Open League and sign in.") :
                    new("Connected", true, "League client · " + flow));
                if (!string.IsNullOrWhiteSpace(flow)) _ = DetectRegionAsync();
                else nextRegionCheck = default;
                ShowResult(1, state.Suggested is { } detected && voiceSourceInput.Enabled
                    ? new("Source found · Detect", null, detected.Label + " detected. Select Detect voice to confirm. " + state.Voice.Detail)
                    : state.Voice);
                ShowResult(2, state.Microphone);
                ShowResult(3, state.Storage);
                if (choose && voiceSourceInput.Enabled)
                {
                    if (state.Suggested is { } suggestion)
                    {
                        if (MessageBox.Show(this, $"Use {suggestion.Label}?\n\n{suggestion.Instructions}", "Detected voice source",
                            MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        {
                            voiceSourceInput.SelectedItem = suggestion;
                            ShowResult(1, new("Rechecking…", null, suggestion.Label));
                        }
                    }
                    else MessageBox.Show(this, source.Label + " · " + state.Voice.Text +
                        "\n\n" + state.Voice.Detail + "\nFor web detection, bring your Discord tab to the front in the browser.", "Voice source");
                }
            }
            catch (Exception ex) { if (!IsDisposed) historyToolTip.SetToolTip(check, ex.Message); }
            finally
            {
                busy = false;
                if (!IsDisposed && !Disposing) { check.Enabled = true; detect.Enabled = voiceSourceInput.Enabled; }
            }
        }
        var timer = new System.Windows.Forms.Timer(components) { Interval = 8000 };
        timer.Tick += async (_, _) => await RefreshAsync();
        check.Click += async (_, _) => await RefreshAsync();
        detect.Click += async (_, _) => await RefreshAsync(true);
        historyToolTip.SetToolTip(detect, "Look for Discord desktop or a visible Discord browser tab. Confirm any change before recording.");
        historyToolTip.SetToolTip(check, "Recheck League, audio devices and disk space.");
        Shown += async (_, _) => { timer.Start(); await RefreshAsync(); };
        tabControl1.Selected += async (_, _) => await RefreshAsync();
        voiceSourceInput.EnabledChanged += (_, _) => detect.Enabled = !busy && voiceSourceInput.Enabled;
        return panel;
    }
}
