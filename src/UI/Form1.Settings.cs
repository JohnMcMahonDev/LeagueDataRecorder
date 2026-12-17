using System.Diagnostics;
using System.Text;

namespace League_Data_Recorder;

public partial class Form1
{
    private TranscriptionSettings transcriptionSettings = new();
    private readonly Dictionary<string, NumericUpDown> transcriptionSettingsInputs = new();
    private Control? transcriptionSettingsEditor;
    private Control? analysisSettingsEditor;
    private Label? transcriptionSettingsStatus;
    private CheckBox parallelInput = null!;
    private CheckBox spellMapperInput = null!;
    private CheckBox vadEnabledInput = null!, customDiarizationInput = null!, recordedDiarizationContextInput = null!, retryChunksInput = null!, callDetectionInput = null!;
    private bool loadingTranscriptionSettings;

    private void InitializeTranscriptionSettings()
    {
        transcriptionSettings = TranscriptionSettingsPreferences.Load();
        var settingsTabs = WorkspaceView();
        var speechPage = WorkspacePage("Speech");
        var analysisPage = WorkspacePage("Analysis");
        var devicePage = WorkspacePage("Devices");
        var renderingPage = WorkspacePage("Video");
        var appearance = WorkspacePage("Appearance");
        settingsTabs.TabPages.AddRange([speechPage, analysisPage, renderingPage, devicePage, appearance]);
        InitializeRenderingSettings(renderingPage);

        devicesPageTab.Controls.Remove(devicesLayout);
        devicesLayout.Controls.Remove(devicesTitle);
        devicesLayout.RowStyles[0].Height = 0;
        devicePage.Controls.Add(devicesLayout);
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty,
            BackColor = AppTheme.Background,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(devicesTitle, 0, 0);
        root.Controls.Add(SectionNavigation(settingsTabs, (speechPage, "Speech"), (analysisPage, "Analysis"), (renderingPage, "Video"), (devicePage, "Devices"), (appearance, "Appearance")), 0, 1);
        root.Controls.Add(settingsTabs, 0, 2);
        devicesPageTab.Controls.Add(root);

        var scroll = new DarkSurface { Dock = DockStyle.Fill, AutoScroll = true, BackColor = AppTheme.Background };
        var editor = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 3, Padding = new Padding(2), Margin = Padding.Empty,
        };
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (int i = 0; i < 3; i++) editor.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        transcriptionSettingsEditor = editor;
        scroll.Controls.Add(editor);
        speechPage.Controls.Add(scroll);

        TableLayoutPanel Card(string title)
        {
            var card = new TableLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2, RowCount = 0, Padding = new Padding(18), Margin = new Padding(6, 6, 10, 12),
                BackColor = AppTheme.Surface,
            };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
            Wide(card, new Label
            {
                Text = title, Font = new Font(Font.FontFamily, 12, FontStyle.Bold),
                AutoSize = true, Margin = new Padding(0, 0, 0, 12), ForeColor = AppTheme.Text,
            });
            return card;
        }
        void Wide(TableLayoutPanel card, Control control)
        {
            int row = card.RowCount++;
            card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            card.Controls.Add(control, 0, row);
            card.SetColumnSpan(control, 2);
        }
        void Number(TableLayoutPanel card, string key, string label, decimal min, decimal max, int decimals = 0)
        {
            int row = card.RowCount++;
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            card.Controls.Add(new Label
            {
                Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = AppTheme.Text, AutoEllipsis = true, Margin = new Padding(0, 0, 8, 0),
            }, 0, row);
            var input = new NumericUpDown
            {
                Name = "transcriptionSettings_" + key, AccessibleName = label,
                Minimum = min, Maximum = max, DecimalPlaces = decimals,
                Increment = decimals == 0 ? 1 : 0.01m,
                Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 3),
                BackColor = AppTheme.Inset, ForeColor = AppTheme.Text,
            };
            transcriptionSettingsInputs.Add(key, input);
            card.Controls.Add(input, 1, row);
        }
        CheckBox Toggle(TableLayoutPanel card, string label)
        {
            var input = new CheckBox
            {
                Text = label, AccessibleName = label, AutoSize = true,
                Margin = new Padding(0, 4, 0, 8), ForeColor = AppTheme.Text,
            };
            Wide(card, input);
            return input;
        }
        void Note(TableLayoutPanel card, string text)
        {
            var label = new Label
            {
                Text = text, AutoSize = true, Dock = DockStyle.Top,
                Margin = new Padding(0, 5, 0, 10), ForeColor = AppTheme.Muted,
            };
            card.SizeChanged += (_, _) => label.MaximumSize = new Size(Math.Max(100, card.ClientSize.Width - 36), 0);
            Wide(card, label);
        }
        BuildAppearance(appearance);

        var asr = Card("Transcription · Whisper medium Q5");
        Number(asr, "BeamSize", "Beam size", 1, 20);
        Number(asr, "ChunkSeconds", "Chunk duration (seconds)", 1, 120);
        Number(asr, "OverlapSeconds", "Context on each side (seconds)", 0, 13);
        vadEnabledInput = Toggle(asr, "Enable speech detection (VAD)");
        Number(asr, "VadThreshold", "Speech threshold", 0.01m, 0.99m, 2);
        Number(asr, "VadMinSpeech", "Minimum speech (ms)", 0, 60000);
        Number(asr, "VadMinSilence", "Minimum silence (ms)", 1, 60000);
        Number(asr, "VadPadding", "Padding on each side (ms)", 0, 60000);
        retryChunksInput = Toggle(asr, "Retry repetitive / collapsed chunks");
        Note(asr, "VAD skips windows with no detected speech. DTW limits each audio window to 28 seconds including context.");
        parallelInput = Toggle(asr, "Run Whisper and speaker diarization together");
        Note(asr, "Uses more memory when both models run. Turn off if GPU memory is limited. Saved speaker timings are still reused.");
        editor.Controls.Add(asr, 0, 0);

        var diar = Card("Diarization · NeMo");
        recordedDiarizationContextInput = Toggle(diar, "Use more context for speaker identification");
        Note(diar, "Keeps speaker identities stable across the recording. Turn off to compare shorter model-default context. This does not change the precision of speech boundaries.");
        customDiarizationInput = Toggle(diar, "Use custom segmentation settings");
        Number(diar, "DiarOnset", "Speech start threshold", 0.01m, 0.99m, 2);
        Number(diar, "DiarOffset", "Speech end threshold", 0.01m, 0.99m, 2);
        Number(diar, "DiarMinOn", "Minimum speech (seconds)", 0, 60, 2);
        Number(diar, "DiarMinOff", "Fill silence gaps below (seconds)", 0, 60, 2);
        Number(diar, "DiarPadOnset", "Start padding (seconds)", 0, 60, 2);
        Number(diar, "DiarPadOffset", "End padding (seconds)", 0, 60, 2);
        Note(diar, "Speaker count: automatic. The current Nemotron-3 model supports up to 8 speakers; a fixed count is unavailable.");
        Note(diar, "Custom segmentation requires a NeMo build that supports all six controls. Turn it off to use runtime defaults.");
        editor.Controls.Add(diar, 1, 0);

        var termCard = Card("Transcript cleanup and team vocabulary");
        spellMapperInput = Toggle(termCard, "Correct League terms with SpellMapper");
        Note(termCard, "Adds local ONNX suggestions to the built-in term rules. To update an existing game without running Whisper, choose More → Reprocess saved transcript.");
        Note(termCard, "Enter one term per line, most important first. About 100 characters fit in the speech prompt. " +
            "For a recurring mishearing, enter Rakahn = Rakan. Spelling corrections require a champion on the roster and a nearby call.");
        var termInput = new System.Windows.Forms.TextBox
        {
            AccessibleName = "Team vocabulary", Multiline = true, Height = 115, Dock = DockStyle.Top,
            Text = LocalLeagueTerms.Read(), BackColor = AppTheme.Inset, ForeColor = AppTheme.Text,
            ScrollBars = ScrollBars.Vertical, AcceptsReturn = true
        };
        Wide(termCard, termInput);
        var saveTermsButton = new DarkButton { Text = "Save vocabulary", Width = 190, Height = 36 };
        Wide(termCard, saveTermsButton);
        editor.Controls.Add(termCard, 0, 1);
        editor.SetColumnSpan(termCard, 2);
        saveTermsButton.Click += async (_, _) =>
        {
            saveTermsButton.Enabled = false;
            termInput.ReadOnly = true;
            try
            {
                var catalog = await LeagueAliasCatalog.LoadAsync();
                if (IsDisposed || termInput.IsDisposed) return;
                LocalLeagueTerms.Save(termInput.Text, catalog);
                analysisLoadCts?.Cancel();
                await RefreshCommsAsync(GetSelectedRecording());
                if (!IsDisposed)
                    MessageBox.Show(this, "Vocabulary saved. Reopen other reviews to update call detection. " +
                        "Choose Reprocess saved transcript for corrections or Redo transcription for new speech hints.", "Team vocabulary");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!IsDisposed) MessageBox.Show(this, ex.Message, "Team vocabulary", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (!termInput.IsDisposed) termInput.ReadOnly = false;
                if (!saveTermsButton.IsDisposed) saveTermsButton.Enabled = true;
            }
        };

        var analysisScroll = new DarkSurface { Dock = DockStyle.Fill, AutoScroll = true, BackColor = AppTheme.Background };
        var analysisEditor = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, RowCount = 3, Padding = new Padding(2), Margin = Padding.Empty,
        };
        analysisEditor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        analysisSettingsEditor = analysisEditor;
        for (int i = 0; i < 3; i++) analysisEditor.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        analysisScroll.Controls.Add(analysisEditor);
        analysisPage.Controls.Add(analysisScroll);
        var calls = Card("Comms analysis · Calls");
        callDetectionInput = Toggle(calls, "Enable call detection");
        Note(calls, "Detect summoner spells, abilities, tracking, objective calls, timers, missing warnings and roams from saved transcripts. Turning this off skips call detection and clears calls from the analysis and video timeline. Speaking time and fight shares remain available.");
        analysisEditor.Controls.Add(calls, 0, 0);


        transcriptionSettingsStatus = new Label
        {
            Text = "Use Save vocabulary for team terms. Other changes save automatically.",
            AutoSize = true, Dock = DockStyle.Top, ForeColor = AppTheme.Muted,
            Margin = new Padding(0, 0, 10, 16),
        };
        root.SizeChanged += (_, _) => transcriptionSettingsStatus.MaximumSize = new Size(Math.Max(100, root.Width - 20), 0);
        root.Controls.Add(transcriptionSettingsStatus, 0, 3);

        loadingTranscriptionSettings = true;
        SetTranscriptionInputs(transcriptionSettings);
        SetDiarizationInputs(transcriptionSettings.Diarization);
        callDetectionInput.Checked = transcriptionSettings.CallDetectionEnabled;
        loadingTranscriptionSettings = false;
        foreach (var input in transcriptionSettingsInputs.Values) input.ValueChanged += (_, _) => SaveTranscriptionSettings();
        foreach (var input in new[] { parallelInput, spellMapperInput, vadEnabledInput, customDiarizationInput, recordedDiarizationContextInput, retryChunksInput, callDetectionInput })
            input.CheckedChanged += (_, _) => SaveTranscriptionSettings();
        UpdateTranscriptionSettingsInputs();
    }

    private void SetTranscriptionSettingNumber(string key, double value)
    {
        var input = transcriptionSettingsInputs[key];
        input.Value = Math.Clamp((decimal)value, input.Minimum, input.Maximum);
    }

    private void SetTranscriptionInputs(TranscriptionSettings settings)
    {
        SetTranscriptionSettingNumber("BeamSize", settings.BeamSize);
        SetTranscriptionSettingNumber("ChunkSeconds", settings.ChunkSeconds);
        SetTranscriptionSettingNumber("OverlapSeconds", settings.OverlapSeconds);
        parallelInput.Checked = settings.ParallelInference;
        spellMapperInput.Checked = settings.SpellMapperEnabled;
        vadEnabledInput.Checked = settings.EnableVad;
        retryChunksInput.Checked = settings.RetryRepetitiveChunks;
        SetTranscriptionSettingNumber("VadThreshold", settings.Vad.Threshold);
        SetTranscriptionSettingNumber("VadMinSpeech", settings.Vad.MinSpeechDurationMs);
        SetTranscriptionSettingNumber("VadMinSilence", settings.Vad.MinSilenceDurationMs);
        SetTranscriptionSettingNumber("VadPadding", settings.Vad.SpeechPaddingMs);
    }

    private void SetDiarizationInputs(DiarizationSegmentationOptions settings)
    {
        recordedDiarizationContextInput.Checked = settings.UseRecordedAudioContext;
        customDiarizationInput.Checked = settings.Enabled;
        SetTranscriptionSettingNumber("DiarOnset", settings.Onset);
        SetTranscriptionSettingNumber("DiarOffset", settings.Offset);
        SetTranscriptionSettingNumber("DiarMinOn", settings.MinDurationOnSeconds);
        SetTranscriptionSettingNumber("DiarMinOff", settings.MinDurationOffSeconds);
        SetTranscriptionSettingNumber("DiarPadOnset", settings.PadOnsetSeconds);
        SetTranscriptionSettingNumber("DiarPadOffset", settings.PadOffsetSeconds);
    }

    private TranscriptionSettings ReadTranscriptionSettings()
    {
        double Number(string key) => (double)transcriptionSettingsInputs[key].Value;
        return new()
        {
            ParallelInference = parallelInput.Checked,
            SpellMapperEnabled = spellMapperInput.Checked,
            CallDetectionEnabled = callDetectionInput.Checked,
            BeamSize = (int)Number("BeamSize"), ChunkSeconds = (int)Number("ChunkSeconds"),
            OverlapSeconds = (int)Number("OverlapSeconds"), EnableVad = vadEnabledInput.Checked,
            Vad = new()
            {
                Threshold = Number("VadThreshold"), MinSpeechDurationMs = (int)Number("VadMinSpeech"),
                MinSilenceDurationMs = (int)Number("VadMinSilence"), SpeechPaddingMs = (int)Number("VadPadding"),
            },
            Diarization = new()
            {
                UseRecordedAudioContext = recordedDiarizationContextInput.Checked,
                Enabled = customDiarizationInput.Checked, Onset = Number("DiarOnset"), Offset = Number("DiarOffset"),
                MinDurationOnSeconds = Number("DiarMinOn"), MinDurationOffSeconds = Number("DiarMinOff"),
                PadOnsetSeconds = Number("DiarPadOnset"), PadOffsetSeconds = Number("DiarPadOffset"),
            },
            RetryRepetitiveChunks = retryChunksInput.Checked,
        };
    }

    private void UpdateTranscriptionSettingsInputs()
    {
        foreach (var (key, input) in transcriptionSettingsInputs)
            input.Enabled = key.StartsWith("Vad", StringComparison.Ordinal) ? vadEnabledInput.Checked
                : !key.StartsWith("Diar", StringComparison.Ordinal) || customDiarizationInput.Checked;
    }

    private void SaveTranscriptionSettings()
    {
        if (loadingTranscriptionSettings || transcriptionSettingsStatus is null) return;
        UpdateTranscriptionSettingsInputs();
        try
        {
            var settings = ReadTranscriptionSettings();
            TranscribeAudio.ValidateInferenceOptions(settings.ToOptions());
            bool analysisChanged = transcriptionSettings.CallDetectionEnabled != settings.CallDetectionEnabled;
            transcriptionSettings = settings;
            if (analysisChanged)
            {
                analysisLoadCts?.Cancel();
                _ = RefreshCommsAsync(GetSelectedRecording());
            }
            TranscriptionSettingsPreferences.Save(settings);
            transcriptionSettingsStatus.Text = "Settings saved. Use Save vocabulary for team terms. Speech changes apply on the next transcription.";
            transcriptionSettingsStatus.ForeColor = SuccessText;
        }
        catch (ArgumentException ex)
        {
            transcriptionSettingsStatus.Text = "Settings are invalid: " + ex.Message;
            transcriptionSettingsStatus.ForeColor = ErrorText;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            transcriptionSettingsStatus.Text = "Settings apply for this session, but could not be saved: " + ex.Message;
            transcriptionSettingsStatus.ForeColor = ErrorText;
        }
    }

    private TranscriptionCapabilities? accelerationCapabilities;
    private NemoCapabilities? nemoCapabilities;
    private TranscriptionExecutionInfo? lastAccelerationExecution, lastNemoExecution;
    private bool checkingAcceleration;

    private TranscriptionDeviceMode SelectedDeviceMode =>
        transcriptionDeviceCombo.SelectedIndex == 1
            ? TranscriptionDeviceMode.CpuOnly
            : TranscriptionDeviceMode.Auto;
    private TranscriptionDeviceMode SelectedNemoMode =>
        nemoDeviceCombo.SelectedIndex == 1
            ? TranscriptionDeviceMode.CpuOnly
            : TranscriptionDeviceMode.Auto;

    private NemoBackend SelectedNemoBackend => nemoDeviceCombo.SelectedIndex switch
    {
        2 => NemoBackend.Cuda, 3 => NemoBackend.Vulkan, _ => NemoBackend.Auto
    };
    private string SelectedNemoRuntime => NemoRuntime.Select(SelectedNemoMode, SelectedNemoBackend,
        accelerationCapabilities?.Gpus.Length > 0, File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll")));

    private TranscriptionOptions DeviceOptions() =>
        transcriptionSettings.ToOptions() with { DeviceMode = SelectedDeviceMode, NemoDeviceMode = SelectedNemoMode, NemoRuntimeId = SelectedNemoRuntime };

    private void InitializeAccelerationPanel()
    {
        InitializeTranscriptionSettings();
        var preferences = TranscriptionDevicePreferences.Load();
        transcriptionDeviceCombo.SelectedIndex = preferences.Mode == TranscriptionDeviceMode.CpuOnly ? 1 : 0;
        nemoDeviceCombo.SelectedIndex = preferences.NemoMode == TranscriptionDeviceMode.CpuOnly ? 1 :
            preferences.PreferredNemoBackend switch { NemoBackend.Cuda => 2, NemoBackend.Vulkan => 3, _ => 0 };
        TranscriptionAcceleration.ConfigureRuntime(preferences.Mode);
        async void Changed(object? sender, EventArgs e)
        {
            try
            {
                new TranscriptionDevicePreferences
                {
                    Mode = SelectedDeviceMode,
                    NemoMode = SelectedNemoMode,
                    PreferredNemoBackend = SelectedNemoBackend,
                }.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppendToLog("Device preferences could not be saved: " + ex.Message);
            }
            TranscriptionAcceleration.ConfigureRuntime(SelectedDeviceMode);
            ShowAccelerationForecast();
            await RefreshAccelerationStatusAsync();
        }
        transcriptionDeviceCombo.SelectedIndexChanged += Changed;
        nemoDeviceCombo.SelectedIndexChanged += Changed;
        checkGpuButton.Click += async (_, _) => await RefreshAccelerationStatusAsync();
        gpuSetupButton.Click += (_, _) => ShowGpuSetup();
    }

    private void UpdateAccelerationActions()
    {
        if (transcriptionDeviceCombo is null)
            return;
        bool enabled =
            transcribingGamePath is null && !checkingAcceleration;
        transcriptionDeviceCombo.Enabled = enabled;
        nemoDeviceCombo.Enabled = enabled;
        checkGpuButton.Enabled = enabled;
        gpuSetupButton.Enabled = enabled;
        if (transcriptionSettingsEditor is not null) transcriptionSettingsEditor.Enabled = enabled;
        if (analysisSettingsEditor is not null) analysisSettingsEditor.Enabled = enabled;
    }

    private async Task RefreshAccelerationStatusAsync()
    {
        if (checkingAcceleration)
            return;
        checkingAcceleration = true;
        UpdateHistoryActions();
        accelerationStatusLabel.Text = "Checking availability…";
        nemoStatusLabel.Text = "Checking availability…";
        try
        {
            accelerationCapabilities = await TranscriptionAcceleration.CheckAsync();
            if (IsDisposed || Disposing) return;
            var options = DeviceOptions() with { NemoSpeechExecutable = NemoRuntime.PathFor(SelectedNemoRuntime) };
            nemoCapabilities = await NemoAcceleration.CheckAsync(options, refresh: true);
            if (IsDisposed || Disposing) return;
            ShowAccelerationForecast();
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                accelerationStatusLabel.Text = "Availability check incomplete";
                nemoStatusLabel.Text = "Availability check incomplete";
                accelerationDetailLabel.Text = "Could not check device availability: " + ex.Message;
            }
        }
        finally
        {
            checkingAcceleration = false;
            if (!IsDisposed && !Disposing)
                UpdateHistoryActions();
        }
    }

    private void ShowAccelerationForecast()
    {
        if (accelerationCapabilities is not null)
        {
            accelerationStatusLabel.Text = TranscriptionAcceleration.Forecast(
                accelerationCapabilities,
                SelectedDeviceMode,
                TranscriptionAcceleration.LoadedRuntime
            );
            accelerationStatusLabel.ForeColor =
                accelerationCapabilities.GpuExpected
                && SelectedDeviceMode == TranscriptionDeviceMode.Auto
                    ? SuccessText
                    : MutedText;
        }
        if (nemoCapabilities is not null)
        {
            string backend = NemoRuntime.Label(SelectedNemoRuntime);
            nemoStatusLabel.Text = !nemoCapabilities.Exists ? $"{backend} · install on first use"
                : SelectedNemoRuntime != NemoRuntime.Cpu && !NemoRuntime.Compatible(SelectedNemoRuntime, nemoCapabilities)
                    ? $"{backend} unavailable · CPU fallback" : nemoCapabilities.Forecast(SelectedNemoMode);
            nemoStatusLabel.ForeColor =
                nemoCapabilities.Exists && nemoCapabilities.DiarizationCompiled == false
                    ? ErrorText
                : nemoCapabilities.GpuExpected && SelectedNemoMode == TranscriptionDeviceMode.Auto
                    ? SuccessText
                : MutedText;
        }
    }

    private void ShowAccelerationExecution(TranscriptionExecutionInfo info)
    {
        if (IsDisposed || Disposing)
            return;
        bool nemo = info.Stage.Equals("NeMo", StringComparison.OrdinalIgnoreCase);
        if (nemo) lastNemoExecution = info;
        else lastAccelerationExecution = info;
        var label = nemo ? nemoJobLabel : whisperJobLabel;
        bool gpu = info.Confirmed && info.Device is "cuda" or "gpu";
        string outcome =
            gpu ? "GPU confirmed · " + info.Backend
            : info.Confirmed && info.Device == "cpu" ? "CPU confirmed"
            : info.Device == "not_run" ? "Existing speaker timings reused"
            : "Backend not reported · view diagnostics";
        label.Text =
            outcome
            + "  ·  "
            + info.RequestedMode
            + "  ·  "
            + info.ObservedUtc.ToLocalTime().ToString("t");
        label.ForeColor = gpu ? SuccessText : MutedText;
        historyToolTip.SetToolTip(label, info.Detail);
        accelerationDetailLabel.Text = info.Stage + " · " + info.Detail;
        accelerationDetailLabel.ForeColor = MutedText;
        ShowAccelerationForecast();
    }

    private TranscriptionOptions CreateUiTranscriptionOptions(string gamePath)
    {
        // Validate visible values too: an invalid intermediate edit must never run older settings.
        var settings = ReadTranscriptionSettings();
        TranscribeAudio.ValidateInferenceOptions(settings.ToOptions());
        transcriptionSettings = settings;
        whisperJobLabel.Text = "Checking whether this job needs inference…";
        nemoJobLabel.Text = "Checking whether this job needs inference…";
        return DeviceOptions() with
        {
            DownloadOnDemand = true,
            ExecutionProgress = new Progress<TranscriptionExecutionInfo>(info =>
            {
                if (transcribingGamePath == gamePath && !IsDisposed && !Disposing)
                    ShowAccelerationExecution(info);
            }),
        };
    }

    private void ShowReusedTranscriptionDevices()
    {
        whisperJobLabel.Text = "Saved transcript reused · Whisper skipped";
        nemoJobLabel.Text = "Saved speaker timings reused · NeMo skipped";
        whisperJobLabel.ForeColor = nemoJobLabel.ForeColor = MutedText;
    }

    private void ShowGpuSetup()
    {
        using var dialog = new Form
        {
            Text = "Whisper and NeMo device setup",
            StartPosition = FormStartPosition.CenterParent,
            Size = new Size(870, 740),
            MinimumSize = new Size(680, 540),
            BackColor = AppTheme.Background,
            ForeColor = AppTheme.Text,
            Font = new Font("Segoe UI", 9),
            ShowInTaskbar = false,
        };
        dialog.HandleCreated += (_, _) => AppTheme.ApplyNative(dialog);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            RowCount = 3,
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 126));
        var title = new Label
        {
            Dock = DockStyle.Fill,
            Text =
                "Device availability and the backend used for the latest transcription.",
            Font = new Font("Segoe UI", 11, FontStyle.Bold),
            ForeColor = AppTheme.Text,
        };
        var details = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Surface,
            ForeColor = AppTheme.Text,
            Text = BuildAccelerationGuide(),
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = true,
            Padding = new Padding(0, 8, 0, 0),
        };
        Button Add(string text, Action action)
        {
            var b = new DarkButton
            {
                Text = text,
                AutoSize = true,
                Height = 30,
                BackColor = AppTheme.Raised,
                ForeColor = AppTheme.Text,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 8, 6),
            };
            b.Click += (_, _) => action();
            buttons.Controls.Add(b);
            return b;
        }
        Add(
            "NVIDIA driver",
            () => OpenAccelerationLink("https://www.nvidia.com/Download/index.aspx")
        );
        Add(
            "CUDA setup",
            () => OpenAccelerationLink("https://developer.nvidia.com/cuda-toolkit-archive")
        );
        Add(
            "NeMo runtimes",
            () => OpenAccelerationLink("https://github.com/NVIDIA/NeMo-Speech.cpp/releases")
        );
        Add(
            "NeMo build guide",
            () =>
                OpenAccelerationLink(
                    "https://github.com/NVIDIA/NeMo-Speech.cpp/blob/main/docs/build.md"
                )
        );
        Add(
            "Whisper requirements",
            () =>
                OpenAccelerationLink(
                    "https://github.com/sandrohanea/whisper.net#whispernetruntimecuda12"
                )
        );
        Add(
            "Copy report",
            () =>
            {
                try
                {
                    Clipboard.SetText(details.Text);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(dialog, ex.Message, "Could not copy report");
                }
            }
        );
        Add("Close", () => dialog.Close());
        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(details, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        dialog.Controls.Add(layout);
        AppTheme.Apply(dialog);
        dialog.ShowDialog(this);
    }

    private void OpenAccelerationLink(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not open setup link");
        }
    }

    private string BuildAccelerationGuide()
    {
        var text = new StringBuilder();
        text.AppendLine("Whisper: " + (accelerationCapabilities?.Describe() ?? "Availability not checked."));
        text.AppendLine("Preference: " + SelectedDeviceMode + "; loaded runtime: " + TranscriptionAcceleration.LoadedRuntime);
        text.AppendLine();
        text.AppendLine("NeMo: " + (nemoCapabilities?.Describe() ?? "Availability not checked."));
        text.AppendLine("Preference: " + nemoDeviceCombo.Text + " · selected runtime " + NemoRuntime.Label(SelectedNemoRuntime));
        text.AppendLine();
        text.AppendLine("Auto prefers a supported GPU and can fall back to CPU. Whisper and NeMo require separate compatible runtimes. Restart after installing a driver or changing runtime files.");
        foreach (var execution in new[] { lastAccelerationExecution, lastNemoExecution })
        {
            if (execution is null) continue;
            text.AppendLine();
            text.AppendLine(execution.Stage + " · " + execution.ObservedUtc.ToLocalTime().ToString("g"));
            text.AppendLine("Device: " + execution.Device + "; backend: " + execution.Backend);
            text.AppendLine(execution.Detail);
            foreach (string line in execution.Diagnostics) text.AppendLine(line);
        }
        return text.ToString();
    }
}
