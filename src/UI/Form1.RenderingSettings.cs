namespace League_Data_Recorder;

public partial class Form1
{
    private ComboBox videoResolutionInput = null!, videoFramerateInput = null!;
    private NumericUpDown videoBitrateInput = null!;
    private CheckBox videoFixedFramerateInput = null!, videoLowLatencyInput = null!;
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
            var input = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = name };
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
                SetVideoRenderingInputs(settings);
                hardwareVideoCheckbox.Checked = hardware;
            };
            presets.Controls.Add(button);
        }
        Preset("Balanced", new(), true);
        Preset("Lower load", new() { Height = 720, Framerate = 24, Bitrate = 3_000_000 }, true);
        Preset("CPU compatibility", new() { Height = 480, Framerate = 24, Bitrate = 2_000_000, UseHardwarePlayback = false }, false);
        Wide(presets);
        videoResolutionInput = Choice("Recording resolution", "480p", "720p", "1080p");
        videoFramerateInput = Choice("Recording frame rate", "15 FPS", "24 FPS", "30 FPS", "60 FPS");
        videoBitrateInput = new NumericUpDown { Minimum = 1, Maximum = 30, DecimalPlaces = 1,
            Increment = .5m, AccessibleName = "Video bitrate in Mbps", BackColor = AppTheme.Inset, ForeColor = AppTheme.Text };
        Field("Resolution (16:9)", videoResolutionInput);
        Field("Maximum frame rate", videoFramerateInput);
        Field("Bitrate (Mbps)", videoBitrateInput);
        hardwareVideoCheckbox = Toggle("Use hardware video encoding", true);
        Note("Hardware encoding usually reduces CPU load. If recording interferes with the game on your GPU, try CPU compatibility. Software encoding uses more CPU.");
        videoFixedFramerateInput = Toggle("Use a fixed frame rate", false);
        Note("A fixed frame rate duplicates frames when needed and can increase recording load. Leave it off when troubleshooting game stutter.");
        videoLowLatencyInput = Toggle("Prefer low-latency encoding", true);
        Note("Capture stays limited to the selected frame rate. Recording quality controls do not edit League's graphics settings, resolution, or window mode.");
        Wide(AnalysisLabel("Video review", true));
        videoHardwarePlaybackInput = Toggle("Use GPU acceleration for video review (restart required)", true);
        Note("Turn this off to troubleshoot GPU or driver conflicts with the review player. Restart the recorder after changing it. Software playback can increase CPU use.");
        videoPauseBackgroundInput = Toggle("Pause video review when the recorder loses focus", true);
        Note("Stops background video playback when you switch to League or another app. Applies immediately.");
        SetVideoRenderingInputs(new());
    }

    private void SetVideoRenderingInputs(VideoRenderingSettings settings)
    {
        settings = settings.Validate();
        videoResolutionInput.SelectedIndex = Array.IndexOf(new[] { 480, 720, 1080 }, settings.Height);
        videoFramerateInput.SelectedIndex = Array.IndexOf(new[] { 15, 24, 30, 60 }, settings.Framerate);
        videoBitrateInput.Value = settings.Bitrate / 1_000_000m;
        videoFixedFramerateInput.Checked = settings.FixedFramerate;
        videoLowLatencyInput.Checked = settings.LowLatency;
        videoHardwarePlaybackInput.Checked = settings.UseHardwarePlayback;
        videoPauseBackgroundInput.Checked = settings.PauseReviewWhenInactive;
    }

    private VideoRenderingSettings ReadVideoRenderingSettings() => new VideoRenderingSettings
    {
        Height = new[] { 480, 720, 1080 }[Math.Max(0, videoResolutionInput.SelectedIndex)],
        Framerate = new[] { 15, 24, 30, 60 }[Math.Max(0, videoFramerateInput.SelectedIndex)],
        Bitrate = (int)(videoBitrateInput.Value * 1_000_000),
        FixedFramerate = videoFixedFramerateInput.Checked,
        LowLatency = videoLowLatencyInput.Checked,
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
