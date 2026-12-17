namespace League_Data_Recorder;

public partial class Form1
{
    private readonly HashSet<Task> gameReads = [];
    private bool movingRecording;
    private int? analysisStamp, draftStamp;

    private async void TrackGameRead(Task task)
    {
        gameReads.Add(task);
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!IsDisposed && !Disposing) AppendToLog("Game data unavailable. " + ex.Message); }
        finally { gameReads.Remove(task); }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (movingRecording) { e.Cancel = true; return; }
        base.OnFormClosing(e);
    }

    private bool CanMoveRecording() => CanDeleteRecording() && !drainingQueue && !shuttingDownServices &&
        !exportingReport && !cleaningVideos && !editingVideoLimits && !openingSharing && !pollingShares &&
        gameSharingDialog?.Busy != true && videoReview?.ExportingClip != true && replayAudio == null;

    private void InitializeArchive(TableLayoutPanel heading)
    {
        var browse = WorkspaceButton("Archive", 86);
        browse.Dock = DockStyle.Fill;
        browse.Margin = new Padding(4, 0, 0, 0);
        heading.ColumnCount = 3;
        heading.ColumnStyles[1].Width = 94;
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        heading.Controls.Add(browse, 2, 0);
        historyToolTip.SetToolTip(browse, "View or restore archived games. These games are excluded from stats.");
        browse.Click += async (_, _) => await BrowseArchiveAsync();

        var archive = new ToolStripMenuItem("Archive game…")
        { ToolTipText = "Move this game out of active games and stats. You can restore it from Archive." };
        recordingActionsMenu.Items.Insert(recordingActionsMenu.Items.IndexOf(recordingActionsSeparator), new ToolStripSeparator());
        recordingActionsMenu.Items.Insert(recordingActionsMenu.Items.IndexOf(recordingActionsSeparator), archive);
        recordingActionsMenu.Opening += (_, _) =>
        {
            archive.Enabled = GetSelectedRecording() != null && CanMoveRecording();
            archive.ToolTipText = archive.Enabled ? "Keep all files and remove this game from stats." :
                "Finish recording, processing, playback or transfers before archiving.";
        };
        archive.Click += async (_, _) =>
        {
            if (GetSelectedRecording() is not { } game || !CanMoveRecording()) return;
            string match = game.SubItems[2].Text;
            if (MessageBox.Show(this, $"Archive {game.Text}  {match}?\n\nAll files move to Recordings\\Archive. " +
                "The game leaves stats and draft prep until you restore it from Games → Archive.",
                "Archive game", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                await MoveRecordingAsync(game.Name, restore: false);
        };
    }

    private async Task BrowseArchiveAsync()
    {
        string recordings = SharingRecordingsRoot();
        if (string.IsNullOrWhiteSpace(recordings) || !Directory.Exists(recordings))
        { MessageBox.Show(this, "Choose a recording folder on Home first.", "Archive"); return; }
        string root = folderTextBox.Text.Trim();
        using var dialog = new Form
        {
            Text = "Archived games", Font = Font, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(940, 510), MinimumSize = new Size(750, 390), Padding = new Padding(18),
            BackColor = AppTheme.Background, ForeColor = AppTheme.Text, ShowInTaskbar = false
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        var info = AnalysisLabel("Loading archived games…", true);
        var grid = AnalysisGrid("Archived games");
        foreach (var (name, title, width) in new[] { ("Date", "Recorded", 198), ("Match", "Teams", 175),
            ("GameType", "Game type", 110), ("Duration", "Duration", 90), ("Patch", "Patch", 82), ("Game", "Game ID", 122) })
        {
            var column = grid.Columns[grid.Columns.Add(name, title)];
            column.Width = width;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
        }
        grid.Columns["Match"]!.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.Columns["Match"]!.MinimumWidth = 135;
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 10, 0, 0), Margin = Padding.Empty };
        var restore = WorkspaceButton("Restore game", 138, true);
        var close = WorkspaceButton("Close", 90);
        restore.DialogResult = DialogResult.OK;
        restore.Enabled = false;
        close.DialogResult = DialogResult.Cancel;
        dialog.CancelButton = close;
        actions.Controls.AddRange([restore, close]);
        layout.Controls.Add(info, 0, 0);
        layout.Controls.Add(grid, 0, 1);
        layout.Controls.Add(actions, 0, 2);
        dialog.Controls.Add(layout);
        AppTheme.Apply(dialog);
        grid.SelectionChanged += (_, _) => restore.Enabled = grid.SelectedRows.Count == 1;
        dialog.Shown += async (_, _) =>
        {
            try
            {
                var warnings = new List<string>();
                var rows = await Task.Run(() => RecordingArchive.List(recordings)
                    .Select(entry => (entry, game: RecordingSummary.Read(entry.StoredPath, entry.Folder, root, warnings)))
                    .OrderByDescending(row => row.game.Date).ToList());
                if (dialog.IsDisposed || !dialog.Visible) return;
                foreach (var warning in warnings) AppendToLog(warning);
                foreach (var (entry, game) in rows)
                {
                    int index = grid.Rows.Add(game.LocalDate, game.Match.Length == 0 ? "—" : game.Match,
                        game.GameType, game.Duration, game.Patch?.Label ?? "—", Path.GetFileName(game.GamePath)[5..]);
                    grid.Rows[index].Tag = entry.GamePath;
                    grid.Rows[index].Cells[0].ToolTipText = entry.Folder;
                }
                info.Text = rows.Count == 0 ? "No archived games. Select a game and choose More → Archive game." :
                    $"{rows.Count} archived  ·  Excluded from stats, draft prep and automatic video cleanup.";
                grid.ClearSelection();
            }
            catch (Exception ex) { if (!dialog.IsDisposed) info.Text = "Could not load the archive. " + ex.Message; }
        };
        if (dialog.ShowDialog(this) == DialogResult.OK && grid.SelectedRows.Count == 1 &&
            grid.SelectedRows[0].Tag is string gamePath && recordings == SharingRecordingsRoot())
            await MoveRecordingAsync(gamePath, restore: true);
    }

    private async Task MoveRecordingAsync(string path, bool restore)
    {
        if (!CanMoveRecording())
        {
            MessageBox.Show(this, "Finish recording, processing, replay audio or sharing and try again.", "Archive");
            return;
        }
        string recordings = SharingRecordingsRoot();
        if (!string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(path)), recordings, StringComparison.OrdinalIgnoreCase))
        { MessageBox.Show(this, "The recording folder changed. Reopen Games and try again.", "Archive"); return; }

        bool moved = false;
        int index = GetSelectedRecording()?.Index ?? 0;
        movingRecording = deletingRecording = true;
        try
        {
            UpdateFormControls();
            tabControl1.Enabled = navigationLayout.Enabled = devicesNavButton.Enabled = false;
            gameSharingDialog?.RefreshSelection();
            ++historyVersion;
            historyScan?.Cancel();
            ++previewRequestId;
            ++commsRequestId;
            matchHistoryLoad?.Cancel();
            analysisLoadCts?.Cancel();
            ++draftLoadVersion;
            draftStamp = null;
            videoReviewWindow?.Close();
            SetReviewMessage(restore ? "Restoring game…" : "Archiving game…");
            // Wait for pending transcript/role writers and match-history requests to release the paths.
            try { await Task.WhenAll(gameReads.ToArray()); }
            catch (OperationCanceledException) { }
            await Task.Run(() => RecordingArchive.Move(path, restore));
            moved = true;
            historyStamp = analysisStamp = draftStamp = null;
            if (!restore)
            {
                bool IsMoved(AnalysisTeamGame game) => string.Equals(game.RecordingPath, path, StringComparison.OrdinalIgnoreCase);
                analysisDataset.Games.RemoveAll(IsMoved);
                analysisFilteredGames.RemoveAll(IsMoved);
                draftDataset.Games.RemoveAll(IsMoved);
            }
            analysisLoading.SetBusy(true, "Updating game stats…");
            UpdateDraftTeams();
            string action = restore ? "Restored" : "Archived";
            AppendToLog($"{action} {Path.GetFileName(path)}.");
            SetTranscriptionStatus(restore ? "Game restored to active games and stats." : "Game archived. Restore it from Games → Archive.", SuccessText);
        }
        catch (Exception ex)
        {
            string title = moved ? "Game moved. Could not update the display" :
                restore ? "Could not restore game" : "Could not archive game";
            AppendToLog(title + ". " + ex.Message);
            MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        try
        {
            await RefreshRecordingsListAsync(recordings, selectPath: moved && restore ? path : null);
            if (!IsDisposed && moved && !restore && historyScrollView.Items.Count > 0 && GetSelectedRecording() == null)
                historyScrollView.Items[Math.Min(index, historyScrollView.Items.Count - 1)].Selected = true;
        }
        catch (Exception ex)
        {
            historyStamp = null;
            if (!IsDisposed) { historyScrollView.Items.Clear(); historyListStatus.Text = "Reopen Games to refresh."; AppendToLog(ex.Message); }
        }
        finally
        {
            movingRecording = deletingRecording = false;
            tabControl1.Enabled = navigationLayout.Enabled = devicesNavButton.Enabled = true;
            UpdateFormControls();
            gameSharingDialog?.RefreshSelection();
        }
    }
}
