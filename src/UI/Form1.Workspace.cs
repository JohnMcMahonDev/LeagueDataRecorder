using System.Runtime.InteropServices;

namespace League_Data_Recorder;

public partial class Form1
{
    private Control? recordingHomePanel;
    private Label? recordingAutomationHint;
    private Label? recordingSummary;
    private WorkspaceTabs? gameWorkspace;
    private TabPage? gameCommsPage;
    private ToolStripMenuItem? copyGameDataMenuItem;
    private ComboBox sessionGameTypeCombo = null!;
    private Label? copiedGameStatus;
    private System.Windows.Forms.Timer? copyStatusTimer;
    private CancellationTokenSource? gameCopyCts;
    private bool copyingGameData;
    private bool layingOutDraft;
    private bool? draftTeamsSideBySide;
    private int draftLayoutDpi;

    private void InitializeConsolidatedWorkspace()
    {
        historyNavButton.Text = "Games";
        historyNavButton.AccessibleName = "Games";
        historyPageTab.Text = "Games";
        devicesNavButton.Text = "Settings";
        devicesNavButton.AccessibleName = "Settings";
        devicesPageTab.Text = "Settings";
        devicesTitle.Text = "Settings";
        appSubtitle.Text = "Team recordings and analysis";
        navigationLayout.Controls.Remove(devicesNavButton);
        navigationLayout.ColumnCount = 5;
        navigationLayout.ColumnStyles.Clear();
        foreach (int width in new[] { 94, 94, 94, 168, 116 })
            navigationLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
        navigationLayout.Width = 566;
        appHeaderLayout.ColumnCount = 3;
        appHeaderLayout.ColumnStyles[1].Width = 566;
        appHeaderLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        devicesNavButton.Dock = DockStyle.None;
        devicesNavButton.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        devicesNavButton.Size = new Size(88, 34);
        devicesNavButton.Margin = new Padding(12, 0, 0, 0);
        AddWorkspaceControl(appHeaderLayout, devicesNavButton, 2, 0);

        ConsolidateRecordingWorkspace();
        ConsolidateGamesWorkspace();
        UpdateWorkspaceRecordingAction();
        UpdateWorkspaceHistoryActions();
        FormClosed += (_, _) => gameCopyCts?.Cancel();
    }

    private void ConsolidateRecordingWorkspace()
    {
        recordingNavButton.Text = "Home";
        recordingNavButton.AccessibleName = recordingPageTab.Text = "Home";
        ResetWorkspaceTable(recordingLayout, 1, 3);
        recordingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        recordingLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        recordingLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        recordingLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        ResetWorkspaceTable(sessionActionsLayout, 2, 1);
        sessionActionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 245));
        sessionActionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sessionActionsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var command = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 8, 16, 8) };
        startRecordingButton.Margin = stopRecordingButton.Margin = Padding.Empty;
        startRecordingButton.Text = "Start auto-recording";
        startRecordingButton.AccessibleName = "Start automatic game recording";
        startRecordingButton.BackColor = Color.FromArgb(37, 113, 78);
        startRecordingButton.ForeColor = Color.White;
        startRecordingButton.FlatAppearance.BorderSize = 1;
        startRecordingButton.NavigationSelected = false;
        stopRecordingButton.Text = "Disable auto-recording";
        stopRecordingButton.BackColor = Color.FromArgb(139, 49, 61);
        stopRecordingButton.ForeColor = Color.White;
        command.Controls.Add(startRecordingButton);
        command.Controls.Add(stopRecordingButton);
        historyToolTip.SetToolTip(startRecordingButton, "Connect to League and automatically record each game as it starts. Leave enabled across your session.");
        recordingAutomationHint = new Label { Dock = DockStyle.Fill, ForeColor = AppTheme.Muted,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        AddWorkspaceControl(sessionActionsLayout, command, 0, 0);
        AddWorkspaceControl(sessionActionsLayout, recordingAutomationHint, 1, 0);
        AddWorkspaceControl(recordingLayout, sessionActionsLayout, 0, 0);
        AddWorkspaceControl(recordingLayout, sessionStatsLayout, 0, 1);

        var home = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        home.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        home.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        home.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        recordingHomePanel = home;
        AddWorkspaceControl(recordingLayout, home, 0, 2);
        settingsTitle.Text = "Session setup";
        InitializeSessionGameType();
        InitializeAudioSourceSettings();
        InitializeGlobalRegion();
        BuildSessionSetup();
        home.Controls.Add(settingsPanel, 0, 0);
        var activity = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        activity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        activity.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        activity.RowStyles.Add(new RowStyle(SizeType.Absolute, 124));
        activity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        recordingSummary = new Label { Dock = DockStyle.Fill, ForeColor = AppTheme.Muted,
            AutoEllipsis = true, Padding = new Padding(12, 6, 12, 6), BackColor = AppTheme.Surface };
        activity.Controls.Add(recordingSummary, 0, 0);
        activity.Controls.Add(CreateReadinessPanel(), 0, 1);
        activity.Controls.Add(logPanel, 0, 2);
        logTitle.Text = "Activity log";
        home.Controls.Add(activity, 1, 0);
        void UpdateSummary()
        {
            string[] captures = { recordVideoCheckbox.Checked ? "Video" : "", recordAudioCheckbox.Checked ? "Voice comms" : "",
                saveReplayCheckbox.Checked ? "Replay" : "", saveRawDataCheckbox.Checked ? "Raw data" : "" };
            string teams = string.Join(" vs ", new[] { allyTeamTextBox.Text.Trim(), enemyTeamTextBox.Text.Trim() }.Where(t => t.Length > 0));
            string capture = string.Join(" · ", captures.Where(t => t.Length > 0));
            recordingSummary.Text = (teams.Length > 0 ? teams + "  ·  " : "") + GameTypes.Normalize(sessionGameTypeCombo.Text) +
                "\n" + (capture.Length > 0 ? capture : "Game data only");
            historyToolTip.SetToolTip(recordingSummary, recordingSummary.Text);
        }
        foreach (TextBox box in new[] { allyTeamTextBox, enemyTeamTextBox }) box.TextChanged += (_, _) => UpdateSummary();
        foreach (CheckBox box in new[] { recordVideoCheckbox, recordAudioCheckbox, saveReplayCheckbox, saveRawDataCheckbox })
            box.CheckedChanged += (_, _) => UpdateSummary();
        sessionGameTypeCombo.TextChanged += (_, _) => UpdateSummary();
        UpdateSummary();
    }

    private void BuildSessionSetup()
    {
        // Keep frequently changed match settings together above the capture options.
        settingsPanel.Margin = new Padding(0, 0, 18, 0);
        settingsPanel.AutoScroll = true;
        settingsPanel.Padding = new Padding(16, 10, 16, 12);
        settingsLayout.SuspendLayout();
        try
        {
            ResetWorkspaceTable(settingsLayout, 1, 14);
            settingsLayout.AutoSize = true;
            settingsLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            settingsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 40, 28, 58, 68, 64, 36, 96, 28, 36, 0, 30, 42, 38, 56 })
                settingsLayout.RowStyles.Add(height == 0 ? new RowStyle(SizeType.AutoSize) : new RowStyle(SizeType.Absolute, height));

            teamsTitle.Text = "Match details";
            captureTitle.Text = "Capture options";
            timingTitle.Text = "Recording timing";
            foreach (var heading in new[] { teamsTitle, captureTitle, timingTitle }) heading.ForeColor = AppTheme.Accent;
            AddWorkspaceControl(settingsLayout, settingsTitle, 0, 0);
            AddWorkspaceControl(settingsLayout, teamsTitle, 0, 1);
            AddWorkspaceControl(settingsLayout, teamNamesLayout, 0, 2);
            var match = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
            match.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            match.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            match.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
            match.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            match.Controls.Add(AnalysisLabel("Game type"), 0, 0);
            match.Controls.Add(regionCaption, 1, 0);
            sessionGameTypeCombo.Margin = regionBox.Margin = new Padding(0, 2, 6, 2);
            sessionGameTypeCombo.TabIndex = 0;
            regionBox.TabIndex = 1;
            match.Controls.Add(sessionGameTypeCombo, 0, 1);
            match.Controls.Add(regionBox, 1, 1);
            settingsLayout.Controls.Add(match, 0, 3);
            var perspective = CreateRecordingPerspectiveControls();
            settingsLayout.Controls.Add(perspective, 0, 4);
            AddWorkspaceControl(settingsLayout, captureTitle, 0, 5);
            captureLayout.RowCount = 3;
            captureLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            captureLayout.Controls.Add(analyzeAfterSave, 0, 2);
            captureLayout.SetColumnSpan(analyzeAfterSave, 2);
            historyToolTip.SetToolTip(analyzeAfterSave, "Queue each saved game for stats and voice analysis. With no voice audio, only game stats are processed.");
            AddWorkspaceControl(settingsLayout, captureLayout, 0, 6);
            settingsLayout.Controls.Add(AnalysisLabel("Voice source"), 0, 7);
            voiceSourceInput.Margin = new Padding(0, 2, 6, 0);
            settingsLayout.Controls.Add(voiceSourceInput, 0, 8);
            settingsLayout.Controls.Add(voiceSourceHint, 0, 9);
            AddWorkspaceControl(settingsLayout, folderLabel, 0, 10);
            var location = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            location.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            location.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));
            location.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            browseFolderButton.Text = "Browse…";
            browseFolderButton.Margin = new Padding(4, 0, 6, 5);
            folderTextBox.Margin = new Padding(0, 4, 4, 4);
            location.Controls.Add(folderTextBox, 0, 0);
            location.Controls.Add(browseFolderButton, 1, 0);
            settingsLayout.Controls.Add(location, 0, 11);
            AddWorkspaceControl(settingsLayout, timingTitle, 0, 12);
            AddWorkspaceControl(settingsLayout, timingLayout, 0, 13);
            int tab = 0;
            foreach (var group in new Control[] { teamNamesLayout, match, perspective, captureLayout, voiceSourceInput, location, timingLayout })
                group.TabIndex = tab++;
        }
        finally { settingsLayout.ResumeLayout(true); }
    }

    private void UpdateWorkspaceRecordingAction()
    {
        if (recordingHomePanel is null) return;
        startRecordingButton.BackColor = startRecordingButton.Enabled ? Color.FromArgb(37, 113, 78) : AppTheme.Inset;
        startRecordingButton.FlatAppearance.BorderColor = Color.FromArgb(67, 163, 112);
        stopRecordingButton.BackColor = Color.FromArgb(139, 49, 61);
        stopRecordingButton.Text = savingSession ? "Saving games…" : stoppingSession ? "Disabling…" :
            startingSession ? "Cancel connection" : currentSessionData != null && !recordingSession ? "Retry save" : "Disable auto-recording";
        recordingAutomationHint!.Text = recordingSession
            ? "Auto-recording is on. Each game saves when it ends."
            : recordingPerspective.SelectedIndex == 1
                ? "Recording starts when the spectator window opens, with or without stream delay."
                : "Enable once per session. Recording starts when each game begins.";
        bool active = startingSession || recordingSession || stoppingSession || savingSession || currentSessionData != null;
        startRecordingButton.Visible = !active;
        stopRecordingButton.Visible = active;
        (active ? stopRecordingButton : startRecordingButton).BringToFront();
    }

    private void ConsolidateGamesWorkspace()
    {
        historyListTitle.Text = "Games";
        ResetWorkspaceTable(historyDetailLayout, 1, 5);
        historyDetailLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (float height in new[] { 64F, 84F })
            historyDetailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        historyDetailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        historyDetailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        historyDetailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 4));
        AddWorkspaceControl(historyDetailLayout, matchHeadingLayout, 0, 0);
        AddWorkspaceControl(historyDetailLayout, historyToolbarLayout, 0, 1);

        gameWorkspace = WorkspaceView();
        var overview = WorkspacePage("Overview");
        gameCommsPage = WorkspacePage("Transcript");
        gameWorkspace.TabPages.AddRange(new[] { overview, gameCommsPage });
        gameWorkspace.SelectedTab = overview;
        gameWorkspace.SelectedIndexChanged += (_, _) => videoReview?.Pause();
        InitializeCommsAnalysisPage();
        AddWorkspaceControl(historyDetailLayout, gameWorkspace, 0, 2);
        ResetWorkspaceTable(matchOverviewLayout, 1, 3);
        matchOverviewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        matchOverviewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        matchOverviewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
        matchOverviewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        AddWorkspaceControl(matchOverviewLayout, previewPanel, 0, 0);
        AddWorkspaceControl(matchOverviewLayout, draftPanel, 0, 2);
        InitializeCompactDraftLayout();
        overview.Controls.Add(matchOverviewLayout);
        gameCommsPage.Controls.Add(commsPanel);

        ResetWorkspaceTable(historyToolbarLayout, 4, 1);
        historyToolbarLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (float width in new[] { 186F, 130F, 98F })
            historyToolbarLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        historyToolbarLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        historyToolbarLayout.RowCount = 2;
        historyToolbarLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        var viewNavigation = SectionNavigation(gameWorkspace, (overview, "Overview"), (gameCommsPage, "Transcript"),
            (gameCommsAnalysisPage!, "Comms stats"), (gameCommsCallsPage!, "Callouts"));
        viewNavigation.AutoScroll = true;
        viewNavigation.AccessibleName = "Game review sections";
        historyToolbarLayout.Controls.Add(viewNavigation, 0, 1);
        historyToolbarLayout.SetColumnSpan(viewNavigation, 4);
        AddWorkspaceControl(historyToolbarLayout, transcribeButton, 1, 0);
        copyGameDataMenuItem = new ToolStripMenuItem("Copy game data") { Enabled = false,
            ToolTipText = "Copy both teams' statistics. Paste into Google Sheets with Ctrl+V." };
        copyGameDataMenuItem.Click += async (_, _) => await CopySelectedGameDataAsync();
        recordingActionsMenu.Items.Insert(0, copyGameDataMenuItem);
        AddWorkspaceControl(historyToolbarLayout, openReplayButton, 2, 0);
        AddWorkspaceControl(historyToolbarLayout, moreActionsButton, 3, 0);
        moreActionsButton.Text = "More  ▾";
        moreActionsButton.AccessibleName = "More game actions";

        InitializeTeamNameEditing();
        transcribeButton.Click += (_, _) => { if (gameWorkspace is not null) gameWorkspace.SelectedTab = gameCommsPage; };

        var footer = new TableLayoutPanel
        { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        transcriptionStatusLabel.AutoEllipsis = true;
        copiedGameStatus = new Label
        { Dock = DockStyle.Fill, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true, ForeColor = AppTheme.Muted };
        AddWorkspaceControl(footer, transcriptionStatusLabel, 0, 0);
        AddWorkspaceControl(footer, copiedGameStatus, 1, 0);
        AddWorkspaceControl(historyDetailLayout, footer, 0, 3);
        AddWorkspaceControl(historyDetailLayout, transcriptionProgressBar, 0, 4);
        copyStatusTimer = new System.Windows.Forms.Timer(components) { Interval = 6000 };
        copyStatusTimer.Tick += (_, _) => { copiedGameStatus.Text = ""; copyStatusTimer.Stop(); };
    }

    private void InitializeCompactDraftLayout()
    {
        draftLayout.Controls.Remove(draftTitle);
        draftTitle.Visible = false;
        components.Add(draftTitle);
        draftPanel.AccessibleName = "Match picks";
        foreach (var (_, boxes) in GetDraftIconRows())
            foreach (PictureBox box in boxes)
            {
                box.Dock = DockStyle.Fill;
                box.Padding = Padding.Empty;
                box.SizeMode = PictureBoxSizeMode.Zoom;
            }
        draftPanel.ClientSizeChanged += (_, _) => UpdateCompactDraftLayout();
        draftPanel.DpiChangedAfterParent += (_, _) => UpdateCompactDraftLayout();
        draftPanel.HandleCreated += (_, _) => UpdateCompactDraftLayout();
        UpdateCompactDraftLayout();
    }

    private void UpdateCompactDraftLayout()
    {
        if (layingOutDraft || IsDisposed || Disposing) return;
        int Px(int value) => ThemeDrawing.Px(draftPanel, value);
        int portrait = Px(44), pickGap = Px(6);
        int stripWidth = portrait * 5 + pickGap * 4;
        var padding = new Padding(Px(12), Px(8), Px(12), Px(10));
        bool sideBySide = draftPanel.ClientSize.Width - padding.Horizontal >= stripWidth * 2 + Px(20);
        if (draftTeamsSideBySide == sideBySide && draftLayoutDpi == draftPanel.DeviceDpi) return;

        layingOutDraft = true;
        matchOverviewLayout.SuspendLayout();
        draftPanel.SuspendLayout();
        draftLayout.SuspendLayout();
        try
        {
            draftTeamsSideBySide = sideBySide;
            draftLayoutDpi = draftPanel.DeviceDpi;
            draftPanel.Padding = padding;
            foreach (var (_, boxes) in GetDraftIconRows())
                for (int i = 0; i < boxes.Length; i++)
                    boxes[i].Margin = new Padding(0, 0, i == boxes.Length - 1 ? 0 : pickGap, 0);
            foreach (TableLayoutPanel strip in new[] { bPicksLayout, rPicksLayout })
            {
                strip.Margin = Padding.Empty;
                strip.ColumnStyles.Clear();
                for (int i = 0; i < 5; i++)
                    strip.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, portrait + (i < 4 ? pickGap : 0)));
                strip.RowStyles.Clear();
                strip.RowStyles.Add(new RowStyle(SizeType.Absolute, portrait));
            }

            if (sideBySide)
            {
                ResetWorkspaceTable(draftLayout, 4, 2);
                draftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, stripWidth));
                draftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(20)));
                draftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, stripWidth));
                draftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                draftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(20)));
                draftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, portrait));
                AddWorkspaceControl(draftLayout, alliesLabel, 0, 0);
                AddWorkspaceControl(draftLayout, enemiesLabel, 2, 0);
                AddWorkspaceControl(draftLayout, bPicksLayout, 0, 1);
                AddWorkspaceControl(draftLayout, rPicksLayout, 2, 1);
            }
            else
            {
                ResetWorkspaceTable(draftLayout, 3, 3);
                draftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(56)));
                draftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, stripWidth));
                draftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                draftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, portrait));
                draftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, pickGap));
                draftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, portrait));
                AddWorkspaceControl(draftLayout, alliesLabel, 0, 0);
                AddWorkspaceControl(draftLayout, enemiesLabel, 0, 2);
                AddWorkspaceControl(draftLayout, bPicksLayout, 1, 0);
                AddWorkspaceControl(draftLayout, rPicksLayout, 1, 2);
            }
            matchOverviewLayout.RowStyles[1].Height = Px(8);
            matchOverviewLayout.RowStyles[2].Height = padding.Vertical +
                (sideBySide ? Px(20) + portrait : portrait * 2 + pickGap);
        }
        finally
        {
            draftLayout.ResumeLayout(true);
            draftPanel.ResumeLayout(true);
            matchOverviewLayout.ResumeLayout(true);
            layingOutDraft = false;
        }
    }

    private void UpdateWorkspaceHistoryActions()
    {
        if (copyGameDataMenuItem is null) return;
        var selected = GetSelectedRecording();
        bool hasStats = selected != null && !deletingRecording && File.Exists(selected.Name + "_ParsedPostGameData.json");
        bool canCopy = hasStats && !copyingGameData && !sharingScorecard;
        copyGameDataMenuItem.Enabled = canCopy;
        if (shareScorecardMenuItem != null) shareScorecardMenuItem.Enabled = canCopy;
        if (exportReportMenuItem != null) exportReportMenuItem.Enabled = hasStats && !exportingReport;
    }

    private async Task CopySelectedGameDataAsync()
    {
        if (copyingGameData || sharingScorecard || deletingRecording || GetSelectedRecording() is not { } selected) return;
        string path = selected.Name, root = folderTextBox.Text.Trim();
        using var cts = new CancellationTokenSource();
        gameCopyCts = cts;
        copyingGameData = true;
        UpdateHistoryActions();
        ShowGameCopyStatus("Preparing game data…", AppTheme.Muted);
        try
        {
            var result = await Task.Run(() =>
            {
                var data = GameAnalysis.LoadRecording(path, root, cts.Token);
                return (Export: GameSheetExport.Build(data), Warnings: data.Warnings);
            }, cts.Token);
            for (int attempt = 0; ; attempt++)
            {
                if (IsDisposed || Disposing || cts.IsCancellationRequested) return;
                if (!string.Equals(GetSelectedRecording()?.Name, path, StringComparison.OrdinalIgnoreCase))
                { ShowGameCopyStatus("Selection changed. Copy the new game.", AppTheme.Muted); return; }
                try { Clipboard.SetText(result.Export.Text, TextDataFormat.UnicodeText); break; }
                catch (ExternalException) when (attempt < 2) { await Task.Delay(100, cts.Token); }
            }
            ShowGameCopyStatus($"Copied {result.Export.PlayerCount} players · {result.Export.GameId}", AppTheme.Success);
            if (copiedGameStatus is not null)
                historyToolTip.SetToolTip(copiedGameStatus, "Paste into Google Sheets with Ctrl+V. Missing stats are blank.\n" + string.Join("\n", result.Warnings));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                ShowGameCopyStatus(ex is ExternalException ? "Clipboard busy. Try copying again." : "Game data could not be copied.", AppTheme.Error);
                if (copiedGameStatus is not null) historyToolTip.SetToolTip(copiedGameStatus, ex.Message);
                AppendToLog("Could not copy game data: " + ex.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(gameCopyCts, cts)) gameCopyCts = null;
            copyingGameData = false;
            if (!IsDisposed && !Disposing)
            {
                UpdateHistoryActions();
                if (copiedGameStatus?.Text.Length > 0) copyStatusTimer?.Start();
            }
        }
    }

    private void ShowGameCopyStatus(string text, Color color)
    {
        if (copiedGameStatus is null || IsDisposed || Disposing) return;
        copiedGameStatus.Text = text;
        copiedGameStatus.ForeColor = color;
        copyStatusTimer?.Stop();
        if (!copyingGameData) copyStatusTimer?.Start();
    }

    private static void AddWorkspaceControl(TableLayoutPanel table, Control control, int column, int row)
    {
        // Set cell coordinates before reparenting into a fixed-size table.
        Control? previous = control.Parent;
        bool separateParent = previous != null && !ReferenceEquals(previous, table);
        table.SuspendLayout();
        if (separateParent) previous!.SuspendLayout();
        try
        {
            previous?.Controls.Remove(control);
            table.SetColumnSpan(control, 1);
            table.SetRowSpan(control, 1);
            table.SetCellPosition(control, new TableLayoutPanelCellPosition(column, row));
            table.Controls.Add(control);
        }
        finally
        {
            if (separateParent) previous!.ResumeLayout(true);
            table.ResumeLayout(true);
        }
    }

    private static void ResetWorkspaceTable(TableLayoutPanel table, int columns, int rows)
    {
        table.Controls.Clear();
        table.ColumnStyles.Clear(); table.RowStyles.Clear();
        table.ColumnCount = columns; table.RowCount = rows;
    }

    private static WorkspaceTabs WorkspaceView()
    {
        var tabs = new WorkspaceTabs { Dock = DockStyle.Fill, Margin = Padding.Empty };
        tabs.UseRuntimeNavigation();
        return tabs;
    }

    private static TabPage WorkspacePage(string name) => new(name)
    { BackColor = AppTheme.Background, Padding = new Padding(6, 10, 6, 6), Margin = Padding.Empty };

    private static DarkButton WorkspaceButton(string text, int width, bool primary = false) => new()
    {
        Text = text, AccessibleName = text, Size = new Size(width, 34), Margin = new Padding(0, 0, 8, 0),
        BackColor = primary ? AppTheme.Primary : AppTheme.Raised
    };

    private static void StyleSectionButton(DarkButton button, bool selected)
    {
        button.SectionTab = true;
        button.NavigationSelected = selected;
        button.FlatAppearance.BorderSize = 1;
        button.BackColor = selected ? AppTheme.Selection : AppTheme.Surface;
        button.ForeColor = selected ? AppTheme.Accent : AppTheme.Text;
    }

    private static FlowLayoutPanel SectionNavigation(WorkspaceTabs tabs, params (TabPage Page, string Text)[] items)
    {
        var layout = new FlowLayoutPanel
        { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty, AutoSize = false };
        var buttons = items.Select(item => (Button: WorkspaceButton(item.Text, Math.Max(82, item.Text.Length * 8 + 22)), item.Page)).ToArray();
        void Update()
        {
            var selected = tabs.SelectedTab ?? (tabs.TabPages.Count > 0 ? tabs.TabPages[0] : null);
            foreach (var item in buttons) StyleSectionButton(item.Button, selected == item.Page);
        }
        foreach (var item in buttons)
        {
            item.Button.Click += (_, _) => tabs.SelectedTab = item.Page;
            layout.Controls.Add(item.Button);
        }
        tabs.SelectedIndexChanged += (_, _) => Update();
        tabs.HandleCreated += (_, _) => Update();
        layout.HandleCreated += (_, _) => Update();
        Update();
        return layout;
    }
}
