using System.Text.Json;

namespace League_Data_Recorder;

public partial class Form1
{
    private CheckBox hardwareVideoCheckbox = null!;
    private bool appPreferencesLoaded;
    private bool appPreferencesDirty;
    private bool appPreferencesSaveError;
    private System.Windows.Forms.Timer? appPreferencesTimer;

    private static ComboBox CreateGameTypeCombo(string value)
    {
        var combo = new DarkComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDown,
            AccessibleName = "Game type", MaxLength = 80 };
        combo.Items.AddRange(GameTypes.Suggestions);
        combo.Text = GameTypes.Normalize(value);
        return combo;
    }

    private void InitializeSessionGameType()
    {
        sessionGameTypeCombo = CreateGameTypeCombo(GameTypes.Unspecified);
        Shown += (_, _) => BeginInvoke((Action)(() =>
        {
            if (IsDisposed || Disposing || sessionGameTypeCombo.DroppedDown) return;
            if (sessionGameTypeCombo.ContainsFocus) startRecordingButton.Select();
            sessionGameTypeCombo.Select(0, 0);
        }));
        historyToolTip.SetToolTip(sessionGameTypeCombo, "Choose or type a game type. Choose Scrim to include these games in Draft prep.");
    }

    private void LoadAppPreferences()
    {
        if (appPreferencesLoaded) return;
        var saved = new AppPreferences();
        try
        {
            saved = PreferenceFiles.Load<AppPreferences>("app-settings.json");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { AppendToLog("Could not restore saved preferences: " + ex.Message); }
        int scheme = WorkspaceStyle.Resolve(saved.ColorScheme);
        compactTables.Checked = saved.CompactTables;
        dataBars.Checked = saved.ShowDataBars;
        AppTheme.SetScheme(this, scheme, initial: true);
        ApplyTableStyle();
        RefreshThemeAssets();
        folderTextBox.Text = string.IsNullOrWhiteSpace(saved.RecordingsFolder)
            ? PreferenceFiles.PathFor("Game data") : saved.RecordingsFolder;
        if (string.IsNullOrWhiteSpace(saved.RecordingsFolder) || Directory.Exists(folderTextBox.Text))
        {
            try { CreateRecordingFolders(folderTextBox.Text); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { AppendToLog("Choose a writable recording folder in Session setup. " + ex.Message); }
        }
        allyTeamTextBox.Text = saved.AllyTeam ?? "Allies";
        enemyTeamTextBox.Text = saved.EnemyTeam ?? "Enemies";
        sessionGameTypeCombo.Text = GameTypes.Normalize(saved.GameType);
        sessionGameTypeCombo.Select(0, 0);
        recordVideoCheckbox.Checked = saved.RecordVideo;
        hardwareVideoCheckbox.Checked = saved.UseHardwareVideoEncoding;
        SetVideoRenderingInputs(saved.Rendering ?? new());
        recordAudioCheckbox.Checked = saved.RecordAudio;
        voiceSourceInput.SelectedItem = VoiceAudioSource.FromId(saved.VoiceSource);
        analyzeAfterSave.Checked = saved.AnalyzeAfterSave;
        saveReplayCheckbox.Checked = saved.SaveReplay;
        saveRawDataCheckbox.Checked = saved.SaveRawData;
        pollingIntervalInput.Value = Math.Clamp(saved.PollingIntervalMs, pollingIntervalInput.Minimum, pollingIntervalInput.Maximum);
        gameExpireTimeInput.Value = Math.Clamp(saved.GameExpirySeconds, gameExpireTimeInput.Minimum, gameExpireTimeInput.Maximum);
        appPreferencesTimer = new System.Windows.Forms.Timer(components) { Interval = 400 };
        appPreferencesTimer.Tick += (_, _) => SaveAppPreferences();
        void Changed(object? sender, EventArgs e)
        {
            appPreferencesDirty = true;
            appPreferencesTimer.Stop(); appPreferencesTimer.Start();
        }
        foreach (var text in new[] { folderTextBox, allyTeamTextBox, enemyTeamTextBox }) text.TextChanged += Changed;
        sessionGameTypeCombo.TextChanged += Changed;
        voiceSourceInput.SelectedIndexChanged += Changed;
        foreach (var check in new[] { recordVideoCheckbox, hardwareVideoCheckbox, recordAudioCheckbox, saveReplayCheckbox, saveRawDataCheckbox, analyzeAfterSave })
            check.CheckedChanged += Changed;
        pollingIntervalInput.ValueChanged += Changed; gameExpireTimeInput.ValueChanged += Changed;
        videoResolutionInput.SelectedIndexChanged += Changed;
        videoFramerateInput.SelectedIndexChanged += Changed;
        videoBitrateInput.ValueChanged += Changed;
        videoFixedFramerateInput.CheckedChanged += Changed;
        videoLowLatencyInput.CheckedChanged += Changed;
        videoCaptureMethodInput.SelectedIndexChanged += Changed;
        videoRateControlInput.SelectedIndexChanged += Changed;
        videoQualityInput.ValueChanged += Changed;
        videoProfileInput.SelectedIndexChanged += Changed;
        videoCursorInput.CheckedChanged += Changed;
        videoFallbackInput.CheckedChanged += Changed;
        videoDiagnosticsInput.CheckedChanged += Changed;
        videoHardwarePlaybackInput.CheckedChanged += Changed;
        videoPauseBackgroundInput.CheckedChanged += Changed;
        compactTables.CheckedChanged += (_, _) => { ApplyTableStyle(); Changed(null, EventArgs.Empty); };
        dataBars.CheckedChanged += (_, _) => { ApplyTableStyle(); Changed(null, EventArgs.Empty); };
        appPreferencesLoaded = true;
        appPreferencesDirty = true;
        SaveAppPreferences();
    }

    private void RefreshThemeAssets()
    {
        videoReview?.ApplyAppearance();
        recordingActionsMenu.BackColor = AppTheme.Raised;
        recordingActionsMenu.ForeColor = AppTheme.Text;
        foreach (ToolStripItem action in recordingActionsMenu.Items)
            action.ForeColor = action == deleteGameMenuItem ? AppTheme.Error : AppTheme.Text;
        foreach (var image in statIcons.Values) image?.Dispose();
        statIcons.Clear();
    }

    private void SaveAppPreferences()
    {
        appPreferencesTimer?.Stop();
        if (!appPreferencesLoaded || !appPreferencesDirty) return;
        try
        {
            PreferenceFiles.Save("app-settings.json", new AppPreferences
            {
                ColorScheme = AppTheme.Schemes[AppTheme.Scheme],
                CompactTables = compactTables.Checked, ShowDataBars = dataBars.Checked,
                RecordingsFolder = folderTextBox.Text, AllyTeam = allyTeamTextBox.Text, EnemyTeam = enemyTeamTextBox.Text,
                GameType = GameTypes.Normalize(sessionGameTypeCombo.Text), RecordVideo = recordVideoCheckbox.Checked,
                UseHardwareVideoEncoding = hardwareVideoCheckbox.Checked,
                Rendering = ReadVideoRenderingSettings(),
                AnalyzeAfterSave = analyzeAfterSave.Checked, RecordAudio = recordAudioCheckbox.Checked, SaveReplay = saveReplayCheckbox.Checked, SaveRawData = saveRawDataCheckbox.Checked,
                VoiceSource = SelectedVoiceSource.Id,
                PollingIntervalMs = pollingIntervalInput.Value, GameExpirySeconds = gameExpireTimeInput.Value,
            });
            appPreferencesDirty = appPreferencesSaveError = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!appPreferencesSaveError) AppendToLog("Preferences could not be saved: " + ex.Message);
            appPreferencesSaveError = true;
        }
    }
}
