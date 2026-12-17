using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace League_Data_Recorder;

public partial class Form1
{
    private ToolStripMenuItem? exportReportMenuItem;
    private ToolStripMenuItem? shareScorecardMenuItem;
    private ToolStripMenuItem? reprocessTranscriptMenuItem;
    private bool exportingReport;
    private bool sharingScorecard;
    private (TranscriptMatch Hit, bool Play)? pendingSearchResult;

    private void InitializeGameTools()
    {
        var search = WorkspaceButton("Search transcripts", 152);
        search.Dock = DockStyle.Fill;
        search.Margin = new Padding(8, 0, 0, 2);
        search.Click += (_, _) => SearchTranscripts();
        int column = commsHeadingLayout.ColumnCount++;
        commsHeadingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ThemeDrawing.Px(this, 160)));
        commsHeadingLayout.Controls.Add(search, column, 0);
        historyToolTip.SetToolTip(search, "Find words or phrases in the selected game or across saved games.");

        exportReportMenuItem = new ToolStripMenuItem("Export report…")
        {
            ToolTipText = "Save a self-contained HTML report and open it in your browser."
        };
        exportReportMenuItem.Click += async (_, _) => await ExportReportAsync();
        recordingActionsMenu.Items.Insert(copyGameDataMenuItem is { } copy ? recordingActionsMenu.Items.IndexOf(copy) + 1 : 0, exportReportMenuItem);
        shareScorecardMenuItem = new ToolStripMenuItem("Share Scorecard")
        {
            ToolTipText = "Copy a game scorecard image to paste into Discord."
        };
        shareScorecardMenuItem.Click += async (_, _) => await ShareScorecardAsync();
        recordingActionsMenu.Items.Insert(recordingActionsMenu.Items.IndexOf(exportReportMenuItem) + 1, shareScorecardMenuItem);
        reprocessTranscriptMenuItem = new ToolStripMenuItem("Reprocess saved transcript")
        {
            ToolTipText = "Rebuild cleanup and speaker analysis from saved words using the current SpellMapper setting. Skips Whisper.",
            Enabled = false,
        };
        reprocessTranscriptMenuItem.Click += async (_, _) => await RunTranscriptAsync(savedOnly: true);
        recordingActionsMenu.Items.Insert(recordingActionsMenu.Items.IndexOf(shareScorecardMenuItem) + 1, reprocessTranscriptMenuItem);
        if (editTeamNamesMenuItem != null)
        {
            var menu = recordingActionsMenu.Items;
            menu.Remove(editTeamNamesMenuItem);
            menu.Remove(openFolderMenuItem);
            menu.Insert(1, editTeamNamesMenuItem);
            menu.Insert(2, openFolderMenuItem);
            menu.Insert(3, new ToolStripSeparator());
        }
        recordingActionsMenu.BackColor = AppTheme.Raised;
        deleteGameMenuItem.ForeColor = AppTheme.Error;
        foreach (var action in recordingActionsMenu.Items.OfType<ToolStripMenuItem>())
            action.Padding = new Padding(8, 6, 12, 6);
        UpdateWorkspaceHistoryActions();
    }

    private async Task ShareScorecardAsync()
    {
        if (sharingScorecard || copyingGameData || deletingRecording || shuttingDownServices ||
            GetSelectedRecording() is not { } selected) return;

        string path = selected.Name;
        string root = folderTextBox.Text.Trim();
        var token = backgroundServices.Token;
        var portraits = new Dictionary<string, string>(analysisChampionIconPaths, StringComparer.OrdinalIgnoreCase);
        sharingScorecard = true;
        UpdateWorkspaceHistoryActions();
        ShowGameCopyStatus("Preparing scorecard…", AppTheme.Muted);
        try
        {
            using var image = await Task.Run(() =>
            {
                var data = GameAnalysis.LoadRecording(path, root, token);
                token.ThrowIfCancellationRequested();
                return GameScorecard.Render(data, portraits);
            }, token);
            if (IsDisposed || Disposing || shuttingDownServices || token.IsCancellationRequested) return;
            if (deletingRecording || !string.Equals(GetSelectedRecording()?.Name, path, StringComparison.OrdinalIgnoreCase))
            {
                ShowGameCopyStatus("Selection changed. Share the new game.", AppTheme.Muted);
                return;
            }

            using var png = new MemoryStream();
            image.Save(png, ImageFormat.Png);
            png.Position = 0;
            var clipboard = new DataObject();
            clipboard.SetData("PNG", false, png);
            clipboard.SetData(DataFormats.Bitmap, true, image);
            Clipboard.SetDataObject(clipboard, true, 3, 100);
            ShowGameCopyStatus("Scorecard copied. Ctrl+V in Discord.", AppTheme.Success);
            if (copiedGameStatus is not null)
                historyToolTip.SetToolTip(copiedGameStatus, "Paste the scorecard image into Discord with Ctrl+V.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing || shuttingDownServices) return;
            string message = ex switch
            {
                ExternalException => "Clipboard busy. Try Share Scorecard again.",
                InvalidDataException => "No usable game stats for the scorecard.",
                _ => "Could not copy the scorecard."
            };
            ShowGameCopyStatus(message, AppTheme.Error);
            if (copiedGameStatus is not null) historyToolTip.SetToolTip(copiedGameStatus, ex.Message);
            LogMatchHistory("Could not share scorecard: " + ex.Message);
        }
        finally
        {
            sharingScorecard = false;
            if (!IsDisposed && !Disposing && !shuttingDownServices) UpdateWorkspaceHistoryActions();
        }
    }

    private async Task ExportReportAsync()
    {
        if (exportingReport || deletingRecording || GetSelectedRecording() is not { } item) return;
        string path = item.Name, root = folderTextBox.Text.Trim();
        var settings = transcriptionSettings;
        using var dialog = new SaveFileDialog { Title = "Export game report", Filter = "HTML report|*.html", DefaultExt = "html",
            FileName = Path.GetFileName(path) + "_Report.html", AddExtension = true, OverwritePrompt = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (!Path.GetExtension(dialog.FileName).Equals(".html", StringComparison.OrdinalIgnoreCase))
        { MessageBox.Show(this, "Use an .html filename.", "Export game report"); return; }
        var portraits = new Dictionary<string, string>(analysisChampionIconPaths, StringComparer.OrdinalIgnoreCase);
        exportingReport = true;
        UpdateWorkspaceHistoryActions();
        ShowGameCopyStatus("Preparing game report…", MutedText);
        string file = dialog.FileName;
        var token = backgroundServices.Token;
        try
        {
            await Task.Run(async () =>
            {
                var data = GameAnalysis.LoadRecording(path, root, token);
                try
                {
                    if (await CommsAnalysisCache.GetAsync(path, GetTranscriptOutputPath(path), () => ReadTranscriptAsync(path),
                        settings.CallDetectionEnabled, token) is { } report)
                        GameAnalysis.AttachComms(data, path, report);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { LogMatchHistory("Report has no comms metrics. " + ex.Message); }
                string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllTextAsync(temp, GameHtmlReport.Build(data, portraits), token);
                    File.Move(temp, file, true);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }, token);
            if (IsDisposed || shuttingDownServices) return;
            ShowGameCopyStatus("Saved " + Path.GetFileName(file), AppTheme.Success);
            try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); }
            catch (Exception ex) { Recovery("Report saved", file + "\n" + ex.Message, "Open folder", () =>
                Process.Start(new ProcessStartInfo(Path.GetDirectoryName(file)!) { UseShellExecute = true })); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            ShowGameCopyStatus("Could not save report", ErrorText);
            Recovery("Report export failed", ex.Message, "Save as…", async () =>
            { if (GetSelectedRecording()?.Name == path) await ExportReportAsync(); });
        }
        finally { exportingReport = false; if (!IsDisposed) UpdateWorkspaceHistoryActions(); }
    }

    private void SearchTranscripts()
    {
        var games = historyScrollView.Items.Cast<ListViewItem>().Select(i => (Path: i.Name,
            Label: Path.GetFileName(i.Name).Replace('_', ' ') + " · " + i.SubItems[2].Text)).ToArray();
        var current = GetSelectedRecording()?.Name;
        using var dialog = new Form { Text = "Search transcripts", ClientSize = new Size(980, 570), MinimumSize = new Size(760, 380),
            StartPosition = FormStartPosition.CenterParent, Padding = new Padding(16), Font = Font };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        var input = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Word or phrase, for example play for dragon", MaxLength = 180 };
        var only = new CheckBox { Text = "Selected game only", Enabled = current != null, Dock = DockStyle.Fill };
        var find = WorkspaceButton("Search", 106);
        var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 188));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
        top.Controls.Add(input, 0, 0); top.Controls.Add(only, 1, 0); top.Controls.Add(find, 2, 0);
        var grid = AnalysisGrid("Transcript search results");
        grid.Columns.Add("Game", "Game"); grid.Columns.Add("Time", "Time"); grid.Columns.Add("Speaker", "Speaker"); grid.Columns.Add("Text", "Match");
        grid.Columns[0].Width = 215; grid.Columns[1].Width = 70; grid.Columns[2].Width = 122;
        grid.Columns[3].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.Columns[3].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells;
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
        var status = AnalysisLabel($"{games.Length} games · Searches saved transcripts only.");
        var open = WorkspaceButton("Open transcript", 150);
        var jump = WorkspaceButton("Jump to video", 136);
        footer.Controls.Add(status, 0, 0); footer.Controls.Add(open, 1, 0); footer.Controls.Add(jump, 2, 0);
        layout.Controls.Add(top, 0, 0); layout.Controls.Add(grid, 0, 1); layout.Controls.Add(footer, 0, 2);
        dialog.Controls.Add(layout); dialog.AcceptButton = find;
        CancellationTokenSource? running = null;
        dialog.FormClosed += (_, _) => running?.Cancel();
        TranscriptMatch? selected = null;
        bool play = false;
        void UpdateButtons()
        {
            var hit = grid.CurrentRow?.Tag as TranscriptMatch;
            open.Enabled = hit != null;
            jump.Enabled = hit?.Start != null && File.Exists(hit.Path + "_Video.mp4");
        }
        void Choose(bool video)
        {
            if (grid.CurrentRow?.Tag is not TranscriptMatch hit) return;
            selected = hit; play = video; dialog.Close();
        }
        open.Click += (_, _) => Choose(false); jump.Click += (_, _) => Choose(true);
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Choose(false); };
        grid.SelectionChanged += (_, _) => UpdateButtons();
        UpdateButtons();
        find.Click += async (_, _) =>
        {
            if (running != null) { running.Cancel(); return; }
            string query = input.Text.Trim();
            if (TranscriptTools.Normalize(query).Length == 0) { status.Text = "Enter a word or phrase."; return; }
            var scope = games.Where(g => !only.Checked || current == g.Path).ToArray();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(backgroundServices.Token);
            running = cts; find.Text = "Cancel"; input.Enabled = only.Enabled = false; grid.Rows.Clear();
            int skipped = 0;
            try
            {
                for (int i = 0; i < scope.Length; i++)
                {
                    var g = scope[i];
                    status.Text = $"Searching {i+1} / {scope.Length} · {grid.Rows.Count} results";
                    try
                    {
                        var hits = await Task.Run(() => TranscriptTools.SearchAsync(g.Path, GetTranscriptOutputPath(g.Path), query, cts.Token), cts.Token);
                        cts.Token.ThrowIfCancellationRequested();
                        if (hits.Count == 0) continue;
                        var resultRows = hits.Select(hit =>
                        {
                            var row = new DataGridViewRow { Tag = hit };
                            row.CreateCells(grid, g.Label, hit.Time, hit.Speaker, hit.Excerpt);
                            return row;
                        }).ToArray();
                        grid.Rows.AddRange(resultRows);
                        UpdateButtons();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    { skipped++; AppendToLog($"Could not search {Path.GetFileName(g.Path)}. {ex.Message}"); }
                }
                status.Text = $"{grid.Rows.Count} results in {scope.Length} games" + (skipped > 0 ? $" · {skipped} unreadable" : "");
            }
            catch (OperationCanceledException) { if (!dialog.IsDisposed) status.Text = "Search stopped."; }
            finally
            {
                running = null;
                if (!dialog.IsDisposed) { find.Text = "Search"; input.Enabled = true; only.Enabled = current != null; UpdateButtons(); }
            }
        };
        AppTheme.Apply(dialog);
        dialog.ShowDialog(this);
        running?.Cancel();
        if (selected is null || IsDisposed) return;
        var item = historyScrollView.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Name == selected.Path);
        if (item is null) return;
        pendingSearchResult = (selected, play);
        if (item.Selected) ApplyTranscriptMatch(item.Name);
        else { item.Selected = true; item.EnsureVisible(); }
    }

    private void ApplyTranscriptMatch(string path)
    {
        if (pendingSearchResult is not { } request || request.Hit.Path != path || gameWorkspace == null) return;
        if (request.Play && request.Hit.Start is double seconds && videoReview != null)
        {
            gameWorkspace.SelectedIndex = 0;
            videoReview.SeekToComms(seconds);
        }
        else
        {
            gameWorkspace.SelectedTab = gameCommsPage;
            if (commsGrid.Rows.Count == 0) return;
            int i = request.Hit.Start.HasValue && commsRowStarts.Count > 0
                ? Enumerable.Range(0, commsRowStarts.Count).MinBy(i => Math.Abs(commsRowStarts[i] - request.Hit.Start.Value)) : request.Hit.Index;
            i = Math.Clamp(i, 0, commsGrid.Rows.Count - 1);
            commsGrid.CurrentCell = commsGrid.Rows[i].Cells[commsTextColumn.Index];
            commsGrid.FirstDisplayedScrollingRowIndex = Math.Max(0, i - 2);
            commsGrid.Focus();
        }
        pendingSearchResult = null;
    }
}
