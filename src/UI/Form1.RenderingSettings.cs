namespace League_Data_Recorder;

public partial class Form1
{
    private ComboBox videoResolutionInput = null!, videoFramerateInput = null!;
    private ComboBox videoCaptureMethodInput = null!, videoRateControlInput = null!, videoProfileInput = null!;
    private NumericUpDown videoBitrateInput = null!;
    private NumericUpDown videoQualityInput = null!;
    private CheckBox videoFixedFramerateInput = null!, videoLowLatencyInput = null!;
    private CheckBox videoCursorInput = null!, videoFallbackInput = null!, videoDiagnosticsInput = null!;
    private CheckBox videoHardwarePlaybackInput = null!, videoPauseBackgroundInput = null!;

    private void InitializeRenderingSettings(TabPage page)
    {
        var scroll = new DarkSurface { Dock = DockStyle.Fill, AutoScroll = true, BackColor = AppTheme.Background };
        var editor = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 0,
            Padding = new Padding(18), BackColor = AppTheme.Surface,
        };
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        scroll.Controls.Add(editor);
        page.Controls.Add(scroll);

        void Wide(Control control)
        {
            int row = editor.RowCount++;
            editor.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            editor.Controls.Add(control, 0, row);
            editor.SetColumnSpan(control, 2);
        }
        void Note(string text)
        {
            var label = new Label { Text = text, AutoSize = true, ForeColor = AppTheme.Muted,
                Margin = new Padding(0, 8, 0, 16) };
            editor.SizeChanged += (_, _) => label.MaximumSize = new Size(Math.Max(160, editor.ClientSize.Width - 40), 0);
            Wide(label);
        }
        void Field(string label, Control input)
        {
            int row = editor.RowCount++;
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            editor.Controls.Add(AnalysisLabel(label), 0, row);
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 4, 0, 4);
            editor.Controls.Add(input, 1, row);
        }
        ComboBox Choice(string name, params string[] values)
        {
            var input = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = name, DropDownWidth = 390 };
            input.Items.AddRange(values);
            input.SelectedIndex = 0;
            return input;
        }
        CheckBox Toggle(string text, bool value)
        {
            var input = new CheckBox { Text = text, AccessibleName = text, AutoSize = true,
                Checked = value, ForeColor = AppTheme.Text, Margin = new Padding(0, 6, 0, 6) };
            Wide(input);
            return input;
        }

        Wide(AnalysisLabel("Video recording", true));
        Note("Changes save automatically and apply to the next recording. Lower resolution and frame rate reduce capture load.");
        var presets = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0, 0, 0, 12) };
        void Preset(string title, VideoRenderingSettings settings, bool hardware)
        {
            var button = WorkspaceButton(title, 155);
            button.Click += (_, _) =>
            {
                SetVideoRenderingInputs(settings with
                {
                    UseHardwarePlayback = videoHardwarePlaybackInput.Checked,
                    PauseReviewWhenInactive = videoPauseBackgroundInput.Checked,
                    EnableDiagnostics = videoDiagnosticsInput.Checked
                });
                hardwareVideoCheckbox.Checked = hardware;
            };
            presets.Controls.Add(button);
        }
        Preset("Balanced", new(), true);
        Preset("Lower load", new() { Height = 720, Framerate = 24, Bitrate = 3_000_000 }, true);
        Preset("Minimum load", new() { Height = 480, Framerate = 15, Bitrate = 2_000_000, CaptureCursor = false }, true);
        Preset("Quality mode", new() { RateControl = VideoRateControl.Quality, Profile = VideoH264Profile.High, LowLatency = false }, true);
        Preset("CPU compatibility", new() { Height = 480, Framerate = 24, Bitrate = 2_000_000,
            RateControl = VideoRateControl.Quality, Quality = 55, Profile = VideoH264Profile.Baseline }, false);
        Wide(presets);

        videoCaptureMethodInput = Choice("Capture method", "League window (recommended)",
            "League monitor (Desktop duplication)", "League monitor (Windows capture)");
        Field("Capture method", videoCaptureMethodInput);
        Note("Window captures only League. Monitor methods record the entire display containing League, including other apps when you switch away. Desktop duplication tries a different capture path if window capture causes stutter.");
        videoResolutionInput = Choice("Recording resolution", "480p", "720p", "1080p");
        videoFramerateInput = Choice("Recording frame rate", "15 FPS", "24 FPS", "30 FPS", "60 FPS");
        videoBitrateInput = new NumericUpDown { Minimum = 1, Maximum = 30, DecimalPlaces = 1,
            Increment = .5m, AccessibleName = "Video bitrate in Mbps", BackColor = AppTheme.Inset, ForeColor = AppTheme.Text };
        Field("Resolution (16:9)", videoResolutionInput);
        Field("Maximum frame rate", videoFramerateInput);
        Field("Bitrate (Mbps)", videoBitrateInput);
        hardwareVideoCheckbox = Toggle("Use hardware video encoding", true);
        Note("Hardware encoding usually reduces CPU load. Software encoding uses more CPU. Try one setting at a time in a short custom game.");
        videoFallbackInput = Toggle("Retry on CPU if hardware encoding cannot start", true);
        Note("Disables the app's CPU retry after a hardware startup error when unchecked. Windows may still choose a software encoder internally. Audio and game data can still be recorded; a running video is never switched to a different encoder.");

        Wide(AnalysisLabel("Encoding options", true));
        videoRateControlInput = Choice("Rate control", "Constant bitrate (CBR)", "Variable bitrate (VBR)", "Quality-based VBR");
        Field("Rate control", videoRateControlInput);
        videoQualityInput = new NumericUpDown { Minimum = 1, Maximum = 100, Value = 70,
            AccessibleName = "Video quality from 1 to 100", BackColor = AppTheme.Inset, ForeColor = AppTheme.Text };
        Field("Quality (1–100)", videoQualityInput);
        Note("CBR and VBR use the bitrate above. Quality-based VBR lets the encoder choose the bitrate; higher quality can produce much larger files. This quality scale is different from OBS's CQP value.");
        videoProfileInput = Choice("H.264 profile", "Main (default)", "High", "Baseline (compatibility)");
        Field("H.264 profile", videoProfileInput);
        videoFixedFramerateInput = Toggle("Use a fixed frame rate", false);
        Note("A fixed frame rate duplicates frames when needed and can increase recording load. Leave it off when troubleshooting game stutter.");
        videoLowLatencyInput = Toggle("Prefer low-latency encoding", true);
        Note("Try turning low-latency encoding off if your driver stutters with it enabled. The result depends on the encoder.");
        videoCursorInput = Toggle("Include the mouse cursor in recordings", true);
        Note("Capture stays limited to the selected frame rate. Recording quality controls do not edit League's graphics settings, resolution, or window mode.");

        Wide(AnalysisLabel("Recording diagnostics", true));
        videoDiagnosticsInput = Toggle("Save detailed recording logs", false);
        Note("Enable for a short test recording, then send the video log and startup log from the folder below. Logs include the requested settings and recorder errors. Turn logging off after testing.");
        var logsButton = WorkspaceButton("Open recording logs", 190);
        logsButton.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(RecordApplicationVideo.DiagnosticLogDirectory);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    RecordApplicationVideo.DiagnosticLogDirectory) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            { AppendToLog("Could not open recording logs: " + ex.Message); }
        };
        Wide(logsButton);
        Wide(AnalysisLabel("Video review", true));
        videoHardwarePlaybackInput = Toggle("Use GPU acceleration for video review (restart required)", true);
        Note("Turn this off to troubleshoot GPU or driver conflicts with the review player. Restart the recorder after changing it. Software playback can increase CPU use.");
        videoPauseBackgroundInput = Toggle("Pause video review when the recorder loses focus", true);
        Note("Stops background video playback when you switch to League or another app. Applies immediately.");
        videoRateControlInput.SelectedIndexChanged += (_, _) => UpdateVideoEncodingInputs();
        SetVideoRenderingInputs(new());
    }

    private void UpdateVideoEncodingInputs()
    {
        bool qualityMode = videoRateControlInput.SelectedIndex == (int)VideoRateControl.Quality;
        videoQualityInput.Enabled = qualityMode;
        videoBitrateInput.Enabled = !qualityMode;
    }

    private void SetVideoRenderingInputs(VideoRenderingSettings settings)
    {
        settings = settings.Validate();
        videoResolutionInput.SelectedIndex = Array.IndexOf(new[] { 480, 720, 1080 }, settings.Height);
        videoFramerateInput.SelectedIndex = Array.IndexOf(new[] { 15, 24, 30, 60 }, settings.Framerate);
        videoBitrateInput.Value = settings.Bitrate / 1_000_000m;
        videoFixedFramerateInput.Checked = settings.FixedFramerate;
        videoLowLatencyInput.Checked = settings.LowLatency;
        videoCaptureMethodInput.SelectedIndex = (int)settings.CaptureMethod;
        videoRateControlInput.SelectedIndex = (int)settings.RateControl;
        videoQualityInput.Value = settings.Quality;
        videoProfileInput.SelectedIndex = (int)settings.Profile;
        videoCursorInput.Checked = settings.CaptureCursor;
        videoFallbackInput.Checked = settings.AllowSoftwareFallback;
        videoDiagnosticsInput.Checked = settings.EnableDiagnostics;
        videoHardwarePlaybackInput.Checked = settings.UseHardwarePlayback;
        videoPauseBackgroundInput.Checked = settings.PauseReviewWhenInactive;
        UpdateVideoEncodingInputs();
    }

    private VideoRenderingSettings ReadVideoRenderingSettings() => new VideoRenderingSettings
    {
        Height = new[] { 480, 720, 1080 }[Math.Max(0, videoResolutionInput.SelectedIndex)],
        Framerate = new[] { 15, 24, 30, 60 }[Math.Max(0, videoFramerateInput.SelectedIndex)],
        Bitrate = (int)(videoBitrateInput.Value * 1_000_000),
        FixedFramerate = videoFixedFramerateInput.Checked,
        LowLatency = videoLowLatencyInput.Checked,
        CaptureMethod = (VideoCaptureMethod)Math.Max(0, videoCaptureMethodInput.SelectedIndex),
        RateControl = (VideoRateControl)Math.Max(0, videoRateControlInput.SelectedIndex),
        Quality = (int)videoQualityInput.Value,
        Profile = (VideoH264Profile)Math.Max(0, videoProfileInput.SelectedIndex),
        CaptureCursor = videoCursorInput.Checked,
        AllowSoftwareFallback = videoFallbackInput.Checked,
        EnableDiagnostics = videoDiagnosticsInput.Checked,
        UseHardwarePlayback = videoHardwarePlaybackInput.Checked,
        PauseReviewWhenInactive = videoPauseBackgroundInput.Checked,
    }.Validate();

    private void PauseBackgroundVideoReview(object? sender, EventArgs e)
    {
        if (!videoPauseBackgroundInput.Checked || IsDisposed || Disposing || !IsHandleCreated) return;
        BeginInvoke((Action)(() =>
        {
            if (!IsDisposed && !Disposing && ActiveForm != this && (videoReviewWindow is null || ActiveForm != videoReviewWindow))
                videoReview?.Pause();
        }));
    }
}
