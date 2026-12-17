namespace League_Data_Recorder;

public partial class Form1
{
    private readonly CheckBox compactTables = new() { Text = "Compact tables", AutoSize = true };
    private readonly CheckBox dataBars = new() { Text = "Show percentage bars", AutoSize = true };
    private readonly List<SchemeChoice> paletteChoices = [];
    private TabPage[] workspacePages = [];
    private TextBox gameSearch = null!;

    private void InitializeWorkspaceDesign()
    {
        workspacePages = [recordingPageTab, historyPageTab, analysisPageTab, developmentPageTab, draftTab, devicesPageTab];
        appLayout.RowStyles[0].Height = 62;
        appHeaderLayout.Margin = Padding.Empty;
        appHeaderLayout.BackColor = AppTheme.Surface;
        appHeaderLayout.Padding = new Padding(18, 0, 12, 0);
        appHeaderLayout.ColumnStyles[1].Width = 616;
        appHeaderLayout.ColumnStyles[2].Width = 118;
        tabControl1.Margin = new Padding(18, 12, 18, 14);
        brandLayout.Margin = Padding.Empty;
        brandLayout.BackColor = AppTheme.Surface;
        brandLayout.ColumnCount = 2;
        brandLayout.ColumnStyles.Insert(0, new ColumnStyle(SizeType.Absolute, 45));
        brandLayout.SetCellPosition(appTitle, new(1,0));
        brandLayout.SetCellPosition(appSubtitle, new(1,1));
        brandLayout.RowStyles[0].Height = 34;
        brandLayout.RowStyles[1].Height = 25;
        appTitle.Font = new Font("Segoe UI", 12.5F, FontStyle.Bold);
        appTitle.TextAlign = ContentAlignment.BottomLeft;
        appSubtitle.TextAlign = ContentAlignment.TopLeft;
        var mark = new RecorderMark { Dock = DockStyle.Fill, Margin = Padding.Empty };
        brandLayout.Controls.Add(mark, 0, 0);
        brandLayout.SetRowSpan(mark, 2);
        navigationLayout.Dock = DockStyle.Fill;
        navigationLayout.BackColor = AppTheme.Surface;
        navigationLayout.RowStyles[0].SizeType = SizeType.Percent;
        navigationLayout.RowStyles[0].Height = 100;
        int[] widths = [96, 100, 90, 194, 136];
        string[] guide = ["Set up a recording", "Review saved games", "Explore team and player stats",
            "Review coaching cards and targets", "Scout players and compare drafts", "Configure the recorder"];
        PageIcon[] icons = [PageIcon.Home, PageIcon.Games, PageIcon.Stats, PageIcon.Development, PageIcon.Draft, PageIcon.Settings];
        for (int i = 0; i < workspacePages.Length; i++)
        {
            if (i < 5) navigationLayout.ColumnStyles[i].Width = widths[i];
            var button = i == 5 ? devicesNavButton : navigationLayout.Controls.OfType<DarkButton>().Single(b => navigationLayout.GetColumn(b) == i);
            button.MainTab = true;
            button.Glyph = icons[i];
            button.Dock = DockStyle.Fill;
            button.Font = new Font("Segoe UI Semibold", 10);
            button.Margin = Padding.Empty;
            button.TabIndex = i;
            button.AccessibleDescription = guide[i];
            historyToolTip.SetToolTip(button, $"{guide[i]}   ·   Ctrl+{i + 1}");
        }
        void FitHeader()
        {
            if (appHeaderLayout.IsDisposed || appHeaderLayout.ClientSize.Width <= 0) return;
            int Px(int n) => ThemeDrawing.Px(appHeaderLayout,n);
            int total = appHeaderLayout.ClientSize.Width - appHeaderLayout.Padding.Horizontal;
            // Allow the brand to shrink before cutting into the page names.
            int settings = Px(118);
            int primary = Math.Min(Px(650), Math.Max(Px(570),total-settings-Px(248)));
            appLayout.RowStyles[0].Height = Px(62);
            appHeaderLayout.ColumnStyles[1].Width = primary;
            appHeaderLayout.ColumnStyles[2].Width = settings;
            brandLayout.ColumnStyles[0].Width = Px(45);
            brandLayout.RowStyles[0].Height = Px(34);
            brandLayout.RowStyles[1].Height = Px(25);
        }
        appHeaderLayout.ClientSizeChanged += (_, _) => FitHeader();
        appHeaderLayout.DpiChangedAfterParent += (_, _) => FitHeader();
        FitHeader();
        void UpdateHeader() => appSubtitle.Text = tabControl1.SelectedTab == recordingPageTab ? "Session setup" :
            tabControl1.SelectedTab == historyPageTab ? "Game review" :
            tabControl1.SelectedTab == analysisPageTab ? "Performance analysis" :
            tabControl1.SelectedTab == developmentPageTab ? "Coaching and targets" :
            tabControl1.SelectedTab == draftTab ? "Draft and scouting" : "Recorder settings";
        tabControl1.SelectedIndexChanged += (_, _) => UpdateHeader();
        UpdateHeader();

        sessionActionsLayout.Padding = new Padding(0, 0, 0, 0);
        recordingLayout.RowStyles[0].Height = 60;
        recordingLayout.RowStyles[1].Height = 83;
        recordingSummary!.Font = new Font("Segoe UI Semibold", 10.5F);
        recordingSummary.TextAlign = ContentAlignment.MiddleLeft;
        recordingSummary.Margin = new Padding(0, 0, 0, 8);
        statusCardTitle.Text = "Recording status";
        gameCardTitle.Text = "Current game";
        countCardTitle.Text = "Saved games";
        foreach (var (panel, label, icon) in new[] { (statusCard, statusCardTitle, PageIcon.Home),
            (gameCard, gameCardTitle, PageIcon.Draft), (countCard, countCardTitle, PageIcon.Games) })
        {
            label.Font = new Font("Segoe UI Semibold", 9.5f);
            panel.Margin = new Padding(panel == statusCard ? 0 : 1, 0, 0, 12);
            panel.Padding = new Padding(52, 8, 10, 8);
            panel.Paint += (_, e) =>
            {
                int unit = ThemeDrawing.Px(panel, 22);
                var area = new Rectangle(ThemeDrawing.Px(panel, 16), (panel.Height-unit)/2, unit, unit);
                RecorderArt.Draw(e.Graphics, icon, area, icon == PageIcon.Home ? AppTheme.Highlight : AppTheme.Accent);
            };
        }
        InitializeGameSearch();
    }

    private void InitializeGameSearch()
    {
        // Find within existing rows so a search never rebuilds the video list.
        historyListLayout.SuspendLayout();
        int last = historyListLayout.RowCount++;
        for (int i = last - 1; i >= 2; i--)
            foreach (Control c in historyListLayout.Controls)
                if (historyListLayout.GetRow(c) == i) historyListLayout.SetRow(c, i+1);
        historyListLayout.RowStyles.Insert(2, new RowStyle(SizeType.Absolute, 42));
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,66));
        row.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        gameSearch = new TextBox { PlaceholderText = "Team, date or patch", AccessibleName = "Find a saved game",
            Font = new Font("Segoe UI", 10.5f), Dock = DockStyle.Top, Margin = new Padding(0,2,7,0) };
        var next = WorkspaceButton("Find", 66);
        next.Dock = DockStyle.Fill;
        next.Margin = new Padding(0,0,0,10);
        next.Enabled = false;
        gameSearch.TextChanged += (_, _) =>
        {
            next.Enabled = !string.IsNullOrWhiteSpace(gameSearch.Text);
            next.Text = "Find";
            gameSearch.ForeColor = AppTheme.Text;
        };
        void FindGame(int direction)
        {
            var items = historyScrollView.Items;
            int start = historyScrollView.SelectedIndices.Count == 0 ? direction > 0 ? -1 : 0 : historyScrollView.SelectedIndices[0];
            int i = StatBrowser.FindNext(items.Count, start, direction, index =>
            {
                var item = items[index];
                return StatBrowser.Matches(string.Join(" ", item.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text))
                    + " " + item.ToolTipText, gameSearch.Text);
            });
            if (i < 0) { next.Text = "None"; gameSearch.ForeColor = AppTheme.Error; return; }
            gameSearch.ForeColor = AppTheme.Text;
            next.Text = "Next";
            items[i].Selected = true;
            items[i].Focused = true;
            items[i].EnsureVisible();
        }
        next.Click += (_, _) => FindGame(1);
        gameSearch.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && next.Enabled) FindGame(e.Shift ? -1 : 1);
            else if (e.KeyCode == Keys.Escape) gameSearch.Clear();
            else return;
            e.SuppressKeyPress = true;
        };
        historyToolTip.SetToolTip(gameSearch, "Enter finds the next game. Shift+Enter goes back. Escape clears the search.");
        row.Controls.Add(gameSearch, 0, 0);
        row.Controls.Add(next, 1, 0);
        historyListLayout.Controls.Add(row, 0, 2);
        int listRow = historyListLayout.GetRow(historyScrollView);
        historyListLayout.Controls.Remove(historyScrollView);
        historyListLayout.Controls.Add(new RecordingListHost(historyScrollView), 0, listRow);
        historyListLayout.ResumeLayout(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (tabControl1 == null || !tabControl1.Enabled) return base.ProcessCmdKey(ref msg, keyData);
        int page = (int)(keyData & Keys.KeyCode) - (int)Keys.D1;
        if ((keyData & Keys.Modifiers) == Keys.Control && page >= 0 && page < workspacePages.Length)
        {
            tabControl1.SelectedTab = workspacePages[page];
            return true;
        }
        if (keyData == (Keys.Control | Keys.F))
        {
            if (tabControl1.SelectedTab == analysisPageTab) { OpenStatIndex(); return true; }
            if (tabControl1.SelectedTab == historyPageTab) { gameSearch.Select(); gameSearch.SelectAll(); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void BuildAppearance(TabPage appearance)
    {
        var scroll = new DarkSurface { Dock = DockStyle.Fill, AutoScroll = true };
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 7,
            Padding = new Padding(18, 12, 18, 16), BackColor = AppTheme.Surface };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 36, 174, 44, 42, 38, 38, 46 })
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        void Heading(string text, int row)
        {
            var label = AnalysisLabel(text, true);
            label.Font = new Font("Segoe UI Semibold", 12);
            panel.Controls.Add(label, 0, row);
        }
        Heading("Color scheme", 0);
        var choices = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = WorkspaceStyle.All.Length, RowCount = 1, Margin = Padding.Empty };
        choices.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < WorkspaceStyle.All.Length; i++)
        {
            choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 1));
            int index = i;
            var choice = new SchemeChoice(index);
            paletteChoices.Add(choice);
            choice.Click += (_, _) => ApplyScheme(index);
            choices.Controls.Add(choice, i, 0);
        }
        panel.Controls.Add(choices, 0, 1);
        panel.Controls.Add(AnalysisLabel("The recorder and new scorecards use your selection. Changes save automatically."), 0, 2);
        Heading("Stats display", 3);
        foreach (var box in new[] { compactTables, dataBars })
        {
            box.Font = new Font("Segoe UI", 10f);
            box.ForeColor = AppTheme.Text;
            box.Cursor = Cursors.Hand;
            box.Anchor = AnchorStyles.Left;
        }
        panel.Controls.Add(compactTables, 0, 4);
        panel.Controls.Add(dataBars, 0, 5);
        panel.Controls.Add(AnalysisLabel("Compact tables fit more rows on screen. Bars show the percentage on a fixed 0–100% scale."), 0, 6);
        scroll.Controls.Add(panel);
        appearance.Controls.Add(scroll);
    }

    private void ApplyScheme(int index)
    {
        if (index == AppTheme.Scheme) return;
        tabControl1.BufferNextPaint();
        AppTheme.SetScheme(this, index);
        RefreshThemeAssets();
        UpdateNavigation();
        foreach (ListViewItem item in historyScrollView.Items) ApplyRecordingPatch(item);
        RenderAnalysis();
        EvaluateDraft();
        ApplyTableStyle();
        appPreferencesDirty = true;
        SaveAppPreferences();
    }

    private void ApplyTableStyle()
    {
        AppTheme.Compact = compactTables.Checked;
        AppTheme.DataBars = dataBars.Checked;
        foreach (var choice in paletteChoices) choice.RefreshState();
        foreach (var grid in new[] { analysisPlayersGrid, analysisChampionsGrid, analysisMatchupsGrid,
            analysisObjectivesGrid, teamBreakdown, comparisonGrid, commsAnalysisPlayers, commsAnalysisCalls })
        {
            if (grid == null) continue;
            bool portrait = grid == analysisChampionsGrid || grid == analysisMatchupsGrid;
            int height = ThemeDrawing.Px(grid, WorkspaceStyle.RowHeight(AppTheme.Compact, portrait));
            grid.RowTemplate.MinimumHeight = Math.Min(height, grid.RowTemplate.MinimumHeight);
            grid.RowTemplate.Height = height;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (grid.AutoSizeRowsMode == DataGridViewAutoSizeRowsMode.None)
                {
                    row.MinimumHeight = Math.Min(row.MinimumHeight, height);
                    row.Height = height;
                }
                else row.MinimumHeight = height;
            }
            grid.Invalidate();
        }
        comparisonGrid.RowTemplate.MinimumHeight = ThemeDrawing.Px(comparisonGrid, AppTheme.Compact ? 34 : 42);
        teamPageDirty = true;
    }
}
