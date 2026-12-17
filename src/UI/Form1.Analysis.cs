using System.Data;
using System.Text.Json;

namespace League_Data_Recorder;

public partial class Form1
{
    private ComboBox analysisTeamCombo = null!;
    private ComboBox analysisTypeCombo = null!;
    private ComboBox analysisOpponentCombo = null!;
    private DateTimePicker analysisFromDate = null!;
    private DateTimePicker analysisToDate = null!;
    private Button analysisRefreshButton = null!;
    private readonly StatsRibbon analysisSummary = new();
    private Label analysisStatusLabel = null!;
    private Label analysisChampionLabel = null!;
    private DarkTranscriptGrid analysisPlayersGrid = null!;
    private DarkTranscriptGrid analysisChampionsGrid = null!;
    private DarkTranscriptGrid analysisObjectivesGrid = null!;
    private AnalysisDataset analysisDataset = new();
    private List<AnalysisTeamGame> analysisFilteredGames = new();
    private CancellationTokenSource? analysisLoadCts;
    private LoadingOverlay analysisLoading = null!;
    private int analysisLoadVersion;
    private bool analysisRendering, statsPending;
    private readonly CheckBox analysisPrimaryOnly = new()
    {
        Text = "Most played per role", AccessibleName = "Show only the most played player per role",
        AutoSize = false, Dock = DockStyle.Fill, Cursor = Cursors.Hand,
        ForeColor = AppTheme.Text, BackColor = AppTheme.Raised, Padding = new Padding(12, 0, 6, 0),
        Margin = new Padding(0, 0, 0, 12), UseVisualStyleBackColor = false
    };
    private RoleSlot[] analysisLeaders = [];
    private static readonly (string Label, string[] Columns)[] AnalysisStatGroups = StatBrowser.Groups;
    private bool playerDetailDirty = true, matchupDirty = true, comparisonDirty = true;
    private ComboBox analysisStatGroup = null!;
    private readonly ComboBox analysisVisitView = AnalysisCombo("Gank and roam perspective");
    private WorkspaceTabs analysisWorkspace = null!;
    private TabPage analysisPlayersPage = null!;
    private TabPage analysisChampionsPage = null!;
    private TabPage analysisChampionTrendPage = null!;
    private PlayerStatTrendControl analysisPlayerTrend = null!, analysisChampionTrend = null!;
    private DarkTranscriptGrid analysisMatchupsGrid = null!;
    private Label analysisChampionTrendLabel = null!;
    private DarkButton analysisFiltersButton = null!;
    private DarkSurface analysisExtraFilters = null!;
    private RowStyle analysisExtraFiltersRow = null!;

    private sealed record AnalysisChoice(string Key, string Name, string Side = "")
    {
        public override string ToString() => Name;
    }

    // Runtime composition keeps calculations and file access out of InitializeComponent.
    // The navigation button and page remain normal, selectable controls in the designer.
    private void InitializeAnalysisPanel()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty,
            BackColor = AppTheme.Background,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        analysisExtraFiltersRow = new RowStyle(SizeType.Absolute, 0);
        layout.RowStyles.Add(analysisExtraFiltersRow);
        var summaryRow = new RowStyle(SizeType.Absolute, 90);
        layout.RowStyles.Add(summaryRow);
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

        var filters = new TableLayoutPanel
        { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 2, Margin = Padding.Empty };
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        filters.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
        filters.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        analysisTeamCombo = AnalysisCombo("Team", emphasized: true);
        ConfigureTeamChoiceColors(analysisTeamCombo);
        analysisTypeCombo = AnalysisCombo("Game type");
        analysisOpponentCombo = AnalysisCombo("Opponent");
        analysisFromDate = AnalysisDate("Start date (check to enable)");
        analysisToDate = AnalysisDate("End date (check to enable)");
        filters.Controls.Add(AnalysisLabel("Team"), 0, 0);
        filters.Controls.Add(analysisTeamCombo, 0, 1);
        filters.Controls.Add(AnalysisLabel("Game type"), 1, 0);
        filters.Controls.Add(analysisTypeCombo, 1, 1);
        analysisFiltersButton = WorkspaceButton("Filters", 118);
        analysisFiltersButton.Glyph = PageIcon.Filters;
        analysisFiltersButton.Dock = DockStyle.Top;
        analysisFiltersButton.Height = 31;
        filters.Controls.Add(analysisFiltersButton, 2, 1);
        analysisTypeCombo.Items.Add(new AnalysisChoice("", "All game types"));
        analysisTypeCombo.SelectedIndex = 0;
        analysisRefreshButton = AnalysisButton("Refresh");
        analysisRefreshButton.Dock = DockStyle.Top;
        analysisRefreshButton.Height = 31;
        analysisRefreshButton.Margin = new Padding(0, 0, 8, 0);
        filters.Controls.Add(analysisRefreshButton, 3, 1);
        var find = WorkspaceButton("Find a stat    Ctrl+F", 178);
        find.Glyph = PageIcon.Search;
        find.Dock = DockStyle.Top;
        find.Margin = new Padding(6, 0, 0, 0);
        find.Height = 31;
        find.Click += (_, _) => OpenStatIndex();
        historyToolTip.SetToolTip(find, "Search player and team metrics, read definitions and go to the right page.");
        filters.Controls.Add(find, 4, 1);
        layout.Controls.Add(filters, 0, 0);

        analysisExtraFilters = new DarkSurface
        { Dock = DockStyle.Fill, BackColor = AppTheme.Surface, Padding = new Padding(10, 5, 10, 5), Margin = new Padding(0, 0, 0, 8), Visible = false };
        var advanced = new TableLayoutPanel
        { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2, Margin = Padding.Empty };
        foreach (float width in new[] { 42F, 29F, 29F }) advanced.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
        advanced.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        advanced.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        advanced.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Control[] extra = { analysisOpponentCombo, analysisFromDate, analysisToDate };
        string[] captions = { "Opponent", "From (optional)", "To (optional)" };
        for (int i = 0; i < extra.Length; i++)
        {
            advanced.Controls.Add(AnalysisLabel(captions[i]), i, 0);
            advanced.Controls.Add(extra[i], i, 1);
        }
        var reset = WorkspaceButton("Reset", 78);
        reset.Dock = DockStyle.Fill;
        advanced.Controls.Add(reset, 3, 1);
        reset.Click += (_, _) =>
        {
            analysisRendering = true;
            try
            {
                if (analysisOpponentCombo.Items.Count > 0) analysisOpponentCombo.SelectedIndex = 0;
                analysisFromDate.Checked = analysisToDate.Checked = false;
            }
            finally { analysisRendering = false; }
            RenderAnalysis();
        };
        analysisExtraFilters.Controls.Add(advanced);
        layout.Controls.Add(analysisExtraFilters, 0, 1);
        analysisFiltersButton.Click += (_, _) =>
        {
            // Use row height as the state: Control.Visible also reflects hidden parent pages.
            bool show = analysisExtraFiltersRow.Height == 0;
            analysisExtraFiltersRow.Height = show ? ThemeDrawing.Px(this, 78) : 0;
            analysisExtraFilters.Visible = show;
            UpdateAnalysisFilterSummary();
        };

        analysisSummary.Margin = new Padding(0, 0, 0, 12);
        layout.Controls.Add(analysisSummary, 0, 2);

        analysisWorkspace = WorkspaceView();
        analysisPlayersPage = WorkspacePage("Players");
        analysisChampionsPage = WorkspacePage("Player");
        analysisChampionTrendPage = WorkspacePage("Champion");
        analysisWorkspace.TabPages.AddRange(new[] { analysisPlayersPage, analysisChampionsPage, analysisChampionTrendPage });
        InitializeGameComparison();
        var teamPage = WorkspacePage("Team & objectives");
        BuildTeamDashboard(teamPage);
        analysisWorkspace.TabPages.Add(teamPage);
        var detailLayout = new TableLayoutPanel
        { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        detailLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        var statFilterRow = new RowStyle(SizeType.Absolute, 56);
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var navButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true, Margin = Padding.Empty };
        var playersTab = WorkspaceButton("Players", 116);
        var comparisonTab = WorkspaceButton("Compare games", 171);
        comparisonTab.Click += (_, _) => analysisWorkspace.SelectedTab = analysisComparisonPage;
        var teamTab = WorkspaceButton("Team & objectives", 184);
        playersTab.Glyph = PageIcon.Players;
        teamTab.Glyph = PageIcon.Team;
        comparisonTab.Glyph = PageIcon.Compare;
        teamTab.Click += (_, _) => analysisWorkspace.SelectedTab = teamPage;
        var statFilter = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10), Padding = new Padding(10, 6, 4, 0),
            ColumnCount = 4, RowCount = 1, BackColor = AppTheme.Surface
        };
        statFilter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 176));
        statFilter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        var visitWidth = new ColumnStyle(SizeType.Absolute, 0);
        statFilter.ColumnStyles.Add(visitWidth);
        statFilter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // Keep the roster switch out of the stats selector and its variable-width hint.
        var playerBar = new TableLayoutPanel
        { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        playerBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        playerBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        playerBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        playerBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 146));
        var focus = WorkspaceButton("Focus view", 136);
        focus.Glyph = PageIcon.Focus;
        focus.Margin = new Padding(10, 0, 0, 10);
        focus.Dock = DockStyle.Fill;
        bool focused = false;
        historyToolTip.SetToolTip(focus, "Hide the summary and category list to give more space to the current stats.");
        playerBar.Controls.Add(focus, 2, 0);
        playerBar.Controls.Add(navButtons, 0, 0);
        playerBar.Controls.Add(analysisPrimaryOnly, 1, 0);
        historyToolTip.SetToolTip(analysisPrimaryOnly, "Show the leader by games on each role in this selection. Most recent appearance breaks ties. Player history follows the selected role.");
        analysisPrimaryOnly.CheckedChanged += (_, _) =>
        {
            analysisPrimaryOnly.BackColor = analysisPrimaryOnly.Checked ? AppTheme.Selection : AppTheme.Raised;
            RenderAnalysis();
        };
        var statTypeLabel = AnalysisLabel("Show stats", true);
        statTypeLabel.AutoEllipsis = true;
        statTypeLabel.Margin = new Padding(0, 0, 6, 6);
        statFilter.Controls.Add(statTypeLabel, 0, 0);
        analysisStatGroup = AnalysisCombo("Stats type", emphasized: true);
        analysisStatGroup.Items.AddRange(AnalysisStatGroups.Select(group => group.Label).ToArray());
        analysisStatGroup.SelectedIndex = 0;
        analysisStatGroup.Margin = Padding.Empty;
        var statSelectors = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        statSelectors.Controls.Add(analysisStatGroup);
        statSelectors.Controls.Add(teamStatGroup);
        statFilter.Controls.Add(statSelectors, 1, 0);
        analysisVisitView.Items.AddRange(["Allied help", "Enemy pressure", "Visits made"]);
        analysisVisitView.Margin = new Padding(10, 0, 0, 0);
        analysisVisitView.SelectedIndex = 0;
        statFilter.Controls.Add(analysisVisitView, 2, 0);
        var groupHint = AnalysisLabel("");
        var topicPane = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        topicPane.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        topicPane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topicPane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var topics = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0,0,12,0) };
        var playerTopics = BuildTopics(analysisStatGroup, StatBrowser.PlayerTopics);
        var teamTopics = BuildTopics(teamStatGroup, StatBrowser.TeamTopics);
        topics.Controls.AddRange([playerTopics, teamTopics]);
        topicPane.Controls.Add(topics,0,0);
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        body.RowStyles.Add(statFilterRow);
        body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        body.Controls.Add(statFilter,0,0);
        body.Controls.Add(analysisWorkspace,0,1);
        topicPane.Controls.Add(body,1,0);
        void ArrangeStats()
        {
            if (topicPane.IsDisposed) return;
            bool team = analysisWorkspace.SelectedTab == teamPage;
            bool trend = analysisWorkspace.SelectedTab == analysisChampionsPage && playerChart ||
                analysisWorkspace.SelectedTab == analysisChampionTrendPage && championChart;
            bool show = analysisWorkspace.SelectedTab != analysisComparisonPage && !trend;
            bool wide = show && StatBrowser.ShowTopics(topicPane.ClientSize.Width, topicPane.DeviceDpi, focused);
            int Px(int n) => ThemeDrawing.Px(topicPane,n);
            topicPane.ColumnStyles[0].Width = wide ? Px(202) : 0;
            topics.Visible = wide;
            teamTopics.Visible = team;
            playerTopics.Visible = !team;
            summaryRow.Height = focused ? 0 : Px(90);
            analysisSummary.Visible = !focused;
            statFilter.Visible = show;
            statFilterRow.Height = show ? Px(56) : 0;
            statSelectors.Visible = !wide;
            statTypeLabel.Visible = wide;
            statFilter.ColumnStyles[0].Width = wide ? Px(179) : 0;
            statFilter.ColumnStyles[1].Width = wide ? 0 : Px(207);
            analysisStatGroup.Visible = !team;
            teamStatGroup.Visible = team;
            statTypeLabel.Text = team ? teamStatGroup.Text : analysisStatGroup.Text;
            historyToolTip.SetToolTip(statTypeLabel,statTypeLabel.Text);
        }
        arrangeStats = ArrangeStats;
        topicPane.SizeChanged += (_, _) => ArrangeStats();
        topicPane.DpiChangedAfterParent += (_, _) => ArrangeStats();
        focus.Click += (_, _) =>
        {
            focused = !focused;
            focus.Text = focus.AccessibleName = focused ? "Full view" : "Focus view";
            focus.BackColor = focused ? AppTheme.Selection : AppTheme.Raised;
            ArrangeStats();
        };
        groupHint.Margin = new Padding(12, 0, 4, 6);
        groupHint.AutoEllipsis = true;
        statFilter.Controls.Add(groupHint, 3, 0);
        void Hint()
        {
            bool team = analysisWorkspace.SelectedTab == teamPage;
            bool visits = !team && analysisStatGroup.Text == "Ganks & roams";
            ArrangeStats();
            analysisVisitView.Visible = visits;
            visitWidth.Width = visits ? ThemeDrawing.Px(this, 184) : 0;
            groupHint.Text = (team ? teamStatGroup.Text : analysisStatGroup.Text) switch
            {
                "Gold by role" => "Game counts are in parentheses. The last two columns use the 500+ lead filter.",
                "Gold & results" => "The last column averages team gold difference at 15 only when this player led their opponent by 500+ at 10.",
                "Wins by gold at 15" => "Win rate by the player's gold difference against the opposing role at 15:00.",
                "Death types" => "Deaths per game. A death to several visitors counts once before 15:00.",
                "Death impact" => "Gold swings cover 30 seconds. Positive values favor the selected player or team.",
                "Ganks & roams" => analysisVisitView.SelectedIndex switch
                {
                    0 => "Kills in your lane with you and a visitor before 15:00.",
                    1 => "Per game · enemy visits that killed you before 15:00.",
                    _ => "Per game · your successful ganks and roams before 15:00."
                },
                "Comms by gold" => "Share of player speech by personal gold difference against the opposing role.",
                "Fights & comms" => "A positive gap means we had more unspent gold than the enemy. The 2k groups include 5k.",
                "Gold & control" => "Positive gold per minute means gaining ground. Within 2k excludes exactly ±2,000.",
                "Objectives" => "W–L and win rate count games with at least one capture. Hover for details.",
                "Laning" => "Player minus opposing role at each checkpoint.",
                "Overview" when analysisWorkspace.SelectedTab == analysisChampionsPage => "Select a champion to explore matchups and trends.",
                "Overview" when analysisWorkspace.SelectedTab == analysisChampionTrendPage => "Each row describes an opposing champion in the same role.",
                "Overview" when !team => "Select a player for champion history and trends. Select a column heading to sort.",
                "Combat" => "Kills, deaths and assists are per game. KP is kill participation.",
                "Damage" => "Damage dealt to champions, damage taken and efficiency per gold earned or death.",
                "Comms" => "Voice share uses speaking time. Calls are counts per eligible game.",
                "Spell calls" => "All spell calls include allied and enemy targets. Enemy columns show the subset.",
                "Economy & vision" => "Per-minute averages use the duration of each game.",
                _ => team ? "Select a metric to see how it’s calculated. The 2k groups include 5k games." : "Hover over a column or value for details."
            };
            historyToolTip.SetToolTip(groupHint, groupHint.Text);
        }
        teamStatGroup.SelectedIndexChanged += (_, _) => Hint();
        historyToolTip.SetToolTip(analysisStatGroup, "Choose which statistics to show in the table below.");
        playersTab.Click += (_, _) => analysisWorkspace.SelectedTab = analysisPlayersPage;
        void UpdateNavigation()
        {
            var selected = analysisWorkspace.SelectedTab ?? analysisPlayersPage;
            bool playerStats = selected == analysisPlayersPage || selected == analysisChampionsPage || selected == analysisChampionTrendPage;
            StyleSectionButton(playersTab, playerStats);
            StyleSectionButton(teamTab, selected == teamPage);
            analysisPrimaryOnly.Visible = selected == analysisPlayersPage;
            StyleSectionButton(comparisonTab, selected == analysisComparisonPage);
            Hint();
            if (selected == analysisComparisonPage && comparisonDirty)
            {
                UpdateGameComparisonChoices();
                comparisonDirty = false;
            }
            if (selected == teamPage) RenderTeamPage();
            else if (selected == analysisChampionsPage || selected == analysisChampionTrendPage)
            {
                RenderAnalysisChampions();
                RenderChampionTrend();
            }
        }
        analysisWorkspace.SelectedIndexChanged += (_, _) => UpdateNavigation();
        analysisWorkspace.HandleCreated += (_, _) => UpdateNavigation();
        UpdateNavigation();
        navButtons.Controls.AddRange(new Control[] { playersTab, teamTab, comparisonTab });
        void UpdateStatsView()
        {
            Hint();
            ApplyAnalysisColumnVisibility(analysisPlayersGrid, false);
            ApplyAnalysisColumnVisibility(analysisChampionsGrid, true);
            ApplyAnalysisColumnVisibility(analysisMatchupsGrid, true);
        }
        analysisStatGroup.SelectedIndexChanged += (_, _) => UpdateStatsView();
        analysisVisitView.SelectedIndexChanged += (_, _) => UpdateStatsView();
        detailLayout.Controls.Add(playerBar, 0, 0);
        detailLayout.Controls.Add(topicPane, 0, 1);
        layout.Controls.Add(detailLayout, 0, 3);

        analysisPlayersGrid = AnalysisGrid("Player stats");
        analysisPlayersPage.Controls.Add(analysisPlayersGrid);

        analysisChampionsGrid = AnalysisGrid("Champion stats");
        ConfigureAnalysisChampionCells();
        analysisMatchupsGrid = AnalysisGrid("Champion matchups and average statistics");
        analysisPlayerTrend = new PlayerStatTrendControl();
        analysisChampionTrend = new PlayerStatTrendControl();
        analysisChampionLabel = AnalysisLabel("Player history", true);
        analysisChampionTrendLabel = AnalysisLabel("Champion history", true);
        analysisChampionLabel.AutoEllipsis = analysisChampionTrendLabel.AutoEllipsis = true;
        var championHeading = HistoryPane(analysisChampionsPage, analysisChampionLabel, analysisChampionsGrid, analysisPlayerTrend, false);
        var trendHeading = HistoryPane(analysisChampionTrendPage, analysisChampionTrendLabel, analysisMatchupsGrid, analysisChampionTrend, true);
        analysisChampionsGrid.SelectionChanged += (_, _) => { matchupDirty = true; RenderChampionTrend(); };
        analysisChampionsGrid.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 &&
                analysisChampionsGrid.Columns[e.ColumnIndex].Name is "Name" or "ChampionIcon")
            {
                showChampionChart(false);
                analysisWorkspace.SelectedTab = analysisChampionTrendPage;
            }
        };
        analysisChampionsGrid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || analysisChampionsGrid.CurrentRow is null) return;
            showChampionChart(false);
            analysisWorkspace.SelectedTab = analysisChampionTrendPage;
            e.Handled = e.SuppressKeyPress = true;
        };

        analysisStatusLabel = AnalysisLabel("Open Stats to load saved games. Per-minute stats use each game's duration.");
        analysisStatusLabel.AutoEllipsis = true;
        layout.Controls.Add(analysisStatusLabel, 0, 4);
        analysisPageTab.Controls.Add(layout);
        analysisLoading = LoadingOverlay.Attach(analysisPageTab);
        analysisRefreshButton.Click += async (_, _) => await RefreshAnalysisAsync(refreshMatchData: true);
        analysisTeamCombo.SelectedIndexChanged += (_, _) =>
        {
            if (analysisRendering) return;
            UpdateAnalysisOpponents();
            RenderAnalysis();
        };
        analysisTypeCombo.SelectedIndexChanged += (_, _) => RenderAnalysis();
        analysisOpponentCombo.SelectedIndexChanged += (_, _) => RenderAnalysis();
        analysisFromDate.ValueChanged += (_, _) => RenderAnalysis();
        analysisToDate.ValueChanged += (_, _) => RenderAnalysis();
        analysisPlayersGrid.SelectionChanged += (_, _) => { playerDetailDirty = true; RenderAnalysisChampions(); };
        analysisPlayersGrid.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && analysisPlayersGrid.Columns[e.ColumnIndex].Name == "Name")
                OpenAnalysisChampionBreakdown();
        };
        analysisPlayersGrid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            OpenAnalysisChampionBreakdown(); e.Handled = e.SuppressKeyPress = true;
        };
        tabControl1.Selected += async (_, e) =>
        {
            if (e.TabPage != analysisPageTab && e.TabPage != developmentPageTab) return;
            if (e.TabPage == developmentPageTab) RenderDevelopment();
            else if (statsPending) RenderAnalysis();
            await RefreshAnalysisAsync(onlyIfChanged: true);
        };
        folderTextBox.TextChanged += async (_, _) =>
        {
            analysisStamp = draftStamp = historyStamp = null;
            historyScan?.Cancel();
            analysisLoadCts?.Cancel();
            if (tabControl1.SelectedTab == analysisPageTab || tabControl1.SelectedTab == developmentPageTab)
                await RefreshAnalysisAsync();
        };
        FormClosed += (_, _) => { ++analysisLoadVersion; analysisLoadCts?.Cancel(); };
        AddStatsLinks(championHeading, trendHeading);
        foreach (var grid in new[] { analysisPlayersGrid, analysisChampionsGrid, analysisMatchupsGrid, teamBreakdown, analysisObjectivesGrid })
        {
            grid.CellPainting += PaintAnalysisIcon;
            grid.CellPainting += PaintStatCell;
            grid.Enter += (_, _) => grid.Invalidate();
            grid.Leave += (_, _) => grid.Invalidate();
            grid.CellToolTipTextNeeded += AnalysisTooltip;
        }
        InitializeAnalysisChampionIcons();

    }

    private void OpenAnalysisChampionBreakdown()
    {
        if (analysisPlayersGrid.CurrentRow == null) return;
        showPlayerChart(false);
        analysisWorkspace.SelectedTab = analysisChampionsPage;
        analysisChampionsGrid.Focus();
    }

    private void UpdateAnalysisFilterSummary()
    {
        int active = (AnalysisSelectedKey(analysisOpponentCombo).Length > 0 ? 1 : 0) +
            (analysisFromDate.Checked ? 1 : 0) + (analysisToDate.Checked ? 1 : 0);
        analysisFiltersButton.Text = analysisFiltersButton.AccessibleName =
            analysisExtraFiltersRow.Height > 0 ? "Hide filters" : active > 0 ? $"Filters ({active})" : "Filters";
        bool filtered = analysisExtraFiltersRow.Height > 0 || active > 0;
        analysisFiltersButton.BackColor = filtered ? AppTheme.Selection : AppTheme.Raised;
        analysisFiltersButton.ForeColor = filtered ? AppTheme.Accent : AppTheme.Text;
    }

    private void analysisNavButton_Click(object? sender, EventArgs e) => tabControl1.SelectedTab = analysisPageTab;

    private Task RefreshAnalysisAsync(bool refreshMatchData = false, bool onlyIfChanged = false)
    {
        if (IsDisposed || Disposing || movingRecording || shuttingDownServices ||
            onlyIfChanged && analysisLoadCts is { IsCancellationRequested: false }) return Task.CompletedTask;
        var pending = LoadAnalysisAsync(refreshMatchData, onlyIfChanged);
        TrackGameRead(pending);
        return pending;
    }

    private async Task LoadAnalysisAsync(bool refreshMatchData, bool onlyIfChanged)
    {
        analysisLoadCts?.Cancel();
        var cts = new CancellationTokenSource();
        analysisLoadCts = cts;
        int version = ++analysisLoadVersion;
        string root = folderTextBox.Text.Trim();
        string team = AnalysisSelectedKey(analysisTeamCombo);
        var settings = transcriptionSettings;
        string recordings = SharingRecordingsRoot();
        if (analysisStamp is null)
        {
            analysisLoading.SetBusy(true, "Loading game stats…");
            developmentLoading.SetBusy(true, "Loading team development…");
        }
        try
        {
            var stamp = await Task.Run(() => HashCode.Combine(RecordingCatalog.Stamp(recordings, true, cts.Token),
                settings.CallDetectionEnabled), cts.Token);
            if (version != analysisLoadVersion || IsDisposed || Disposing || cts.IsCancellationRequested) return;
            if (onlyIfChanged && stamp == analysisStamp) return;
            analysisStamp = null;
            analysisRefreshButton.Enabled = developmentRefresh.Enabled = false;
            analysisStatusLabel.Text = "Updating game stats…";
            var dataset = await Task.Run(() => GameAnalysis.Load(root, cts.Token), cts.Token);
            if (IsDisposed || Disposing || version != analysisLoadVersion) return;
            analysisDataset = dataset;
            analysisRendering = true;
            try
            {
                string previousType = AnalysisSelectedKey(analysisTypeCombo);
                analysisTypeCombo.Items.Clear();
                analysisTypeCombo.Items.Add(new AnalysisChoice("", "All game types"));
                foreach (string type in GameTypes.Suggestions.Concat(dataset.Games.Select(g => g.GameType))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
                    analysisTypeCombo.Items.Add(new AnalysisChoice(type, type));
                analysisTypeCombo.SelectedItem = analysisTypeCombo.Items.Cast<AnalysisChoice>()
                    .FirstOrDefault(t => t.Key.Equals(previousType, StringComparison.OrdinalIgnoreCase)) ?? analysisTypeCombo.Items[0];
                analysisTeamCombo.Items.Clear();
                var teams = dataset.Games.GroupBy(g => g.TeamKey)
                    .OrderByDescending(g => g.Select(x => x.GameId).Distinct().Count())
                    .ThenBy(g => g.First().TeamName, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new AnalysisChoice(g.Key, g.First().TeamName, TeamChoiceSide(g))).ToArray();
                analysisTeamCombo.Items.AddRange(teams.Cast<object>().ToArray());
                var chosen = teams.FirstOrDefault(t => t.Key == team) ??
                    teams.FirstOrDefault(t => t.Name.Equals(allyTeamTextBox.Text.Trim(), StringComparison.OrdinalIgnoreCase)) ??
                    teams.FirstOrDefault();
                if (chosen != null) analysisTeamCombo.SelectedItem = chosen;
            }
            finally { analysisRendering = false; }
            UpdateAnalysisOpponents();
            RenderAnalysis();
            // Game statistics are usable immediately, including on a first run
            // with no comms cache. Enrich them without blocking the workspace.
            analysisLoading.SetBusy(false);
            developmentLoading.SetBusy(false);
            var paths = dataset.Games.Select(g => g.RecordingPath).Distinct().ToArray();
            var token = cts.Token;
            bool updated = false;
            if (refreshMatchData && paths.Any(MissingMatchFiles) &&
                !string.IsNullOrWhiteSpace(await Task.Run(_leagueClientApi.GetGameflowPhaseAsync, token)))
            {
                foreach (var path in paths.Where(MissingMatchFiles))
                {
                    token.ThrowIfCancellationRequested();
                    if (version != analysisLoadVersion || IsDisposed || Disposing) return;
                    analysisStatusLabel.Text = "Checking missing match data · " + Path.GetFileName(path);
                    string name = Path.GetFileName(path);
                    if (name.StartsWith("Game_") && long.TryParse(name[5..], out long id) && id > 0)
                    {
                        var before = GameStatsCache.Stamp(path, default);
                        await Task.Run(() => MatchTimelineStore.EnsureAsync(_leagueClientApi, path, id, LogMatchHistory, token), token);
                        updated |= before != GameStatsCache.Stamp(path, default);
                    }
                }
                if (updated)
                {
                    dataset = await Task.Run(() => GameAnalysis.Load(root, token), token);
                    if (version != analysisLoadVersion || IsDisposed || Disposing) return;
                    analysisDataset = dataset;
                }
            }
            static bool MissingMatchFiles(string path) => !File.Exists(MatchTimelineStore.TimelinePath(path)) ||
                !File.Exists(MatchTimelineStore.DetailsPath(path));
            // Cache hits need no transcript read or role generation. Only attach on the UI thread.
            int done = 0;
            var reports = new (CommsAnalysisReport? Report, string? Warning)[paths.Length];
            IProgress<int> progress = new Progress<int>(count =>
            {
                if (version == analysisLoadVersion && !IsDisposed && !Disposing && analysisLoadCts == cts)
                    analysisStatusLabel.Text = $"Game stats ready · loading comms {count}/{paths.Length}…";
            });
            await Task.Run(() => Parallel.ForEachAsync(Enumerable.Range(0, paths.Length),
                new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 3), CancellationToken = token },
                async (i, ct) =>
                {
                    string path = paths[i];
                    try
                    {
                        string transcript = GetTranscriptOutputPath(path);
                        if (TranscribeAudio.TranscriptCandidates(path, transcript).Any(File.Exists))
                            reports[i].Report = await CommsAnalysisCache.GetAsync(path, transcript,
                                () => ReadTranscriptAsync(path), settings.CallDetectionEnabled, ct, statsOnly: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                        ArgumentException or InvalidOperationException or InvalidDataException or FormatException)
                    {
                        reports[i].Warning = $"{Path.GetFileName(path)} comms: {ex.Message}";
                    }
                    int finished = Interlocked.Increment(ref done);
                    if (finished % 10 == 0) progress.Report(finished);
                }), token);
            if (version != analysisLoadVersion || IsDisposed || Disposing || token.IsCancellationRequested) return;
            var byPath = dataset.Games.Where(g => g.IsPlayerTeam == true).ToLookup(g => g.RecordingPath);
            for (int i = 0; i < paths.Length; ++i)
            {
                if (reports[i].Warning is { } warning) dataset.Warnings.Add(warning);
                if (reports[i].Report is { } report) GameAnalysis.AttachComms(byPath[paths[i]], report);
            }
            if (updated || reports.Any(entry => entry.Report is not null || entry.Warning is not null))
                RenderAnalysis();
            if (updated)
            {
                stamp = await Task.Run(() => HashCode.Combine(RecordingCatalog.Stamp(recordings, true, token),
                    settings.CallDetectionEnabled), token);
                if (version != analysisLoadVersion || IsDisposed || Disposing || token.IsCancellationRequested) return;
            }
            analysisStamp = stamp;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidOperationException)
        {
            if (IsDisposed || Disposing || version != analysisLoadVersion) return;
            analysisStamp = null;
            analysisDataset = new AnalysisDataset();
            analysisDataset.Warnings.Add("Could not load saved games: " + ex.Message);
            analysisRendering = true;
            analysisTeamCombo.Items.Clear();
            analysisRendering = false;
            UpdateAnalysisOpponents();
            RenderAnalysis();
        }
        finally
        {
            if (ReferenceEquals(analysisLoadCts, cts)) analysisLoadCts = null;
            cts.Dispose();
            if (!IsDisposed && !Disposing && version == analysisLoadVersion)
            {
                analysisRefreshButton.Enabled = developmentRefresh.Enabled = true;
                analysisLoading.SetBusy(false);
                developmentLoading.SetBusy(false);
            }
        }
    }

    private void UpdateAnalysisOpponents()
    {
        string previous = AnalysisSelectedKey(analysisOpponentCombo);
        string team = AnalysisSelectedKey(analysisTeamCombo);
        analysisRendering = true;
        try
        {
            analysisOpponentCombo.Items.Clear();
            analysisOpponentCombo.Items.Add(new AnalysisChoice("", "All opponents"));
            foreach (var opponent in analysisDataset.Games.Where(g => g.TeamKey == team)
                .GroupBy(g => g.OpponentKey).Select(g => new AnalysisChoice(g.Key, g.First().OpponentName)).OrderBy(x => x.Name))
                analysisOpponentCombo.Items.Add(opponent);
            analysisOpponentCombo.SelectedItem = analysisOpponentCombo.Items.Cast<AnalysisChoice>()
                .FirstOrDefault(x => x.Key == previous) ?? analysisOpponentCombo.Items[0];
        }
        finally { analysisRendering = false; }
    }

    private void RenderAnalysis()
    {
        if (analysisRendering || analysisPlayersGrid is null) return;
        // Only bind the visible page. Development can be opened before the Stats grids exist.
        statsPending = tabControl1.SelectedTab != analysisPageTab;
        if (statsPending)
        {
            if (tabControl1.SelectedTab == developmentPageTab) RenderDevelopment();
            return;
        }
        tabControl1.BufferNextPaint();
        UpdateAnalysisFilterSummary();
        DateTime? from = analysisFromDate.Checked ? analysisFromDate.Value.Date : null;
        DateTime? to = analysisToDate.Checked ? analysisToDate.Value.Date : null;
        analysisFilteredGames = GameAnalysis.Filter(analysisDataset, AnalysisSelectedKey(analysisTeamCombo),
            AnalysisSelectedKey(analysisTypeCombo), AnalysisSelectedKey(analysisOpponentCombo), from, to);
        comparisonDirty = analysisWorkspace.SelectedTab != analysisComparisonPage;
        if (!comparisonDirty) UpdateGameComparisonChoices();
        string previousPlayer = AnalysisSelectedPlayer();
        var games = analysisFilteredGames;
        analysisSummary.SetGames(games);
        historyToolTip.SetToolTip(analysisSummary, analysisSummary.AccessibleDescription);
        analysisRendering = true;
        try
        {
            analysisLeaders = StatsRoster.Slots(games, false);
            BindAnalysisStats(analysisPlayersGrid, analysisPrimaryOnly.Checked
                ? GameAnalysis.PrimaryPlayerRows(analysisLeaders) : GameAnalysis.PlayerRows(games), "Player");
            if (analysisPlayersGrid.Rows.Count > 0)
            {
                var row = analysisPlayersGrid.Rows.Cast<DataGridViewRow>()
                    .FirstOrDefault(r => (string?)r.Cells["Key"].Value == previousPlayer) ?? analysisPlayersGrid.Rows[0];
                analysisPlayersGrid.ClearSelection();
                analysisPlayersGrid.CurrentCell = row.Cells["Name"];
                row.Selected = true;
            }
            teamPageDirty = playerDetailDirty = matchupDirty = true;
            RenderTeamPage();
        }
        finally { analysisRendering = false; }
        RenderAnalysisChampions();
        analysisStatusLabel.Text = from > to ? "Start date must be on or before end date." :
            analysisDataset.Games.Count == 0 ? analysisDataset.Warnings.FirstOrDefault() ?? "No saved post-game files found in this folder." :
            games.Count == 0 ? "No matching games. Check the game type, opponent and dates." :
            $"{games.Count} games  ·  A dash means no usable data. Hover a value for details." +
            (analysisDataset.Warnings.Count > 0 ? $"  {analysisDataset.Warnings.Count} data issue(s). Hover here for details." : "");
        historyToolTip.SetToolTip(analysisStatusLabel, analysisStatusLabel.Text + "\n" + string.Join("\n", analysisDataset.Warnings.Take(8)));
    }

    private string AnalysisSelectedPlayer() => analysisPlayersGrid.CurrentRow?.Cells["Key"].Value as string ?? "";
    private static string AnalysisSelectedKey(ComboBox combo) => (combo.SelectedItem as AnalysisChoice)?.Key ?? "";

    private (string Identity, IEnumerable<AnalysisTeamGame> Games, string Suffix) AnalysisPlayerScope()
    {
        var key = AnalysisSelectedPlayer();
        if (!analysisPrimaryOnly.Checked) return (key, analysisFilteredGames, "");
        var slot = analysisLeaders.FirstOrDefault(s => s.Key == key);
        return slot == null ? ("", [], "") :
            (slot.Identity, slot.Appearances.Select(p => p.Game), " · " + slot.Role);
    }

    private void RenderAnalysisChampions()
    {
        if (analysisRendering || !playerDetailDirty || analysisChampionsGrid == null ||
            analysisWorkspace.SelectedTab != analysisChampionsPage && analysisWorkspace.SelectedTab != analysisChampionTrendPage) return;
        var (identity, playerGames, role) = AnalysisPlayerScope();
        string player = analysisPlayersGrid.CurrentRow?.Cells["Name"].Value as string ?? "Select a player above";
        analysisChampionLabel.Text = player + role + " · Performance history";
        if (identity.Length == 0 && (analysisWorkspace.SelectedTab == analysisChampionsPage || analysisWorkspace.SelectedTab == analysisChampionTrendPage))
            analysisWorkspace.SelectedTab = analysisPlayersPage;
        string? selectedChampion = analysisChampionsGrid.CurrentRow?.Cells["Key"].Value as string;
        analysisRendering = true;
        try
        {
            BindAnalysisStats(analysisChampionsGrid, GameAnalysis.ChampionRows(playerGames, identity), "Champion");
            var selectedRow = analysisChampionsGrid.Rows.Cast<DataGridViewRow>()
                .FirstOrDefault(r => (string?)r.Cells["Key"].Value == selectedChampion);
            if (selectedRow is not null) analysisChampionsGrid.CurrentCell = selectedRow.Cells["ChampionIcon"];
            playerDetailDirty = false;
            matchupDirty = true;
        }
        finally { analysisRendering = false; }
        analysisPlayerTrend.SetPlayers(playerGames.SelectMany(g => g.Players).Where(p => p.Identity == identity));
        RenderChampionTrend();
    }

    private void RenderChampionTrend()
    {
        if (analysisRendering || !matchupDirty || analysisChampionTrend is null ||
            analysisWorkspace.SelectedTab != analysisChampionTrendPage) return;
        matchupDirty = false;
        var (identity, playerGames, role) = AnalysisPlayerScope();
        string champion = analysisChampionsGrid.CurrentRow?.Cells["Key"].Value as string ?? "";
        string player = analysisPlayersGrid.CurrentRow?.Cells["Name"].Value as string ?? "";
        analysisChampionTrendLabel.Text = player + role + " · " + AnalysisChampionDisplayName(champion) + " history and matchups";
        BindAnalysisStats(analysisMatchupsGrid, GameAnalysis.MatchupRows(playerGames, identity, champion), "Champion");
        analysisMatchupsGrid.Columns["Name"]!.HeaderText = "Opponent";
        analysisChampionTrend.SetPlayers(playerGames.SelectMany(g => g.Players)
            .Where(p => p.Identity == identity && p.Champion.Equals(champion, StringComparison.OrdinalIgnoreCase)));
    }

    private void RenderAnalysisObjectives()
    {
        var table = new DataTable();
        foreach (string title in new[] { "Objective", "Taken", "Taken W–L", "Taken WR", "Lost", "Lost W–L", "Lost WR" })
            table.Columns.Add(title, title.EndsWith("WR", StringComparison.Ordinal) ? typeof(double) : typeof(string));
        var opponents = analysisDataset.Games.GroupBy(g => (g.GameId, g.TeamId))
            .ToDictionary(group => group.Key, group => group.First());
        foreach (string objective in ObjectiveCaptures.Names)
        {
            var row = table.NewRow();
            row["Objective"] = objective == "Dragon" ? "Dragons" : objective;
            foreach (string prefix in new[] { "Taken", "Lost" })
            {
                var samples = analysisFilteredGames.Select(game =>
                {
                    var owner = prefix == "Taken" ? game : opponents.GetValueOrDefault((game.GameId, 300 - game.TeamId));
                    return (game.Won, Tally: owner?.Objectives.GetValueOrDefault(objective));
                }).ToArray();
                int captures = samples.Sum(s => s.Tally?.Count ?? 0);
                bool partial = samples.Any(s => s.Tally?.Complete != true);
                var obtained = samples.Where(s => s.Tally is { Count: > 0 }).ToArray();
                int wins = obtained.Count(g => g.Won == true), losses = obtained.Count(g => g.Won == false);
                row[prefix] = captures == 0 && partial ? "—" : (partial ? "≥" : "") + captures;
                row[prefix + " W–L"] = wins + losses > 0 ? $"{wins}–{losses}" : "—";
                row[prefix + " WR"] = wins + losses > 0 ? (object)((double)wins / (wins + losses)) : DBNull.Value;
            }
            table.Rows.Add(row);
        }
        analysisObjectivesGrid.DataSource = table;
        foreach (DataGridViewColumn column in analysisObjectivesGrid.Columns)
        {
            column.DefaultCellStyle.Alignment = column.Index == 0 ? DataGridViewContentAlignment.MiddleLeft : DataGridViewContentAlignment.MiddleCenter;
            column.HeaderCell.Style.Alignment = column.DefaultCellStyle.Alignment;
            if (column.Name.EndsWith("WR", StringComparison.Ordinal)) column.DefaultCellStyle.Format = "P1";
            column.Resizable = DataGridViewTriState.False;
        }
        foreach (DataGridViewColumn column in analysisObjectivesGrid.Columns)
            if (column.Index > 0)
                column.HeaderCell.Style.ForeColor = column.Index <= 3 ? AppTheme.Accent : AppTheme.Highlight;
        analysisObjectivesGrid.Columns["Taken"]!.ToolTipText = "Total taken by your side. ≥ means some games had incomplete data.";
        analysisObjectivesGrid.Columns["Lost"]!.ToolTipText = "Total taken by the opponent. ≥ means some games had incomplete data.";
        analysisObjectivesGrid.Columns["Taken W–L"]!.ToolTipText = "Game record when your side took at least one.";
        analysisObjectivesGrid.Columns["Lost W–L"]!.ToolTipText = "Game record when the opponent took at least one.";
        analysisObjectivesGrid.Columns["Objective"]!.Frozen = true;
        analysisObjectivesGrid.Columns["Objective"]!.DefaultCellStyle.Padding = new Padding(ThemeDrawing.Px(analysisObjectivesGrid, 34), 0, 0, 0);
        SizeObjectiveColumns();
    }

    private void BindAnalysisStats(DataGridView grid, List<AnalysisStatRow> rows, string title)
    {
        var table = new DataTable();
        table.Columns.Add("Name", typeof(string)); table.Columns.Add("Role", typeof(string));
        string[] metrics = { "Kills", "Deaths", "Assists", "Kda", "DamagePerMinute", "TakenPerMinute", "CsPerMinute",
            "GoldPerMinute", "VisionPerMinute", "WinRate", "CommsShare", "FightCommsShare", "Callouts", "Tracking", "SummonerCallouts", "UltimateCallouts", "EnemyCallouts", "EnemySummonerCallouts", "EnemyUltimateCallouts", "RoamCalls", "ObjectiveCalls" };
        foreach (string metric in metrics) table.Columns.Add(metric, typeof(double));
        table.Columns.Add("Games", typeof(int));
        table.Columns.Add("DamagePerMinutePerDeath", typeof(double)); table.Columns.Add("Key", typeof(string));
        object Value(double? number) => number.HasValue ? number.Value : DBNull.Value;
        foreach (var r in rows)
            table.Rows.Add(title == "Champion" ? AnalysisChampionDisplayName(r.Name) : r.Name, r.Role, Value(r.Kills), Value(r.Deaths), Value(r.Assists), Value(r.Kda),
                Value(r.DamagePerMinute), Value(r.TakenPerMinute), Value(r.CsPerMinute), Value(r.GoldPerMinute),
                Value(r.VisionPerMinute), Value(r.WinRate), Value(r.CommsShare), Value(r.FightCommsShare), Value(r.Callouts),
                Value(r.Tracking), Value(r.SummonerCallouts), Value(r.UltimateCallouts), Value(r.EnemyCallouts),
                Value(r.EnemySummonerCallouts), Value(r.EnemyUltimateCallouts), Value(r.RoamCalls), Value(r.ObjectiveCalls), r.Games, Value(r.DamagePerMinutePerDeath), r.Key);
        foreach (string metric in new[] { "DamagePerGold", "GankDeaths", "Picks", "SoloDeaths", "KillParticipation", "GoldDiff10", "CsDiff10", "XpDiff10", "GoldDiff15", "CsDiff15", "XpDiff15" })
            table.Columns.Add(metric, typeof(double));
        foreach (var col in PlayerMoments.Columns) table.Columns.Add(col.Key, typeof(double));
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i]; var row = table.Rows[i];
            foreach (var col in PlayerMoments.Columns)
                row[col.Key] = Value(r.Context[col.Key].Value);
            row["DamagePerGold"] = Value(r.DamagePerGold);
            row["GankDeaths"] = Value(r.GankDeaths);
            row["Picks"] = Value(r.Picks);
            row["SoloDeaths"] = Value(r.SoloDeaths);
            row["KillParticipation"] = Value(r.KillParticipation);
            row["GoldDiff10"] = Value(r.GoldDiff10); row["CsDiff10"] = Value(r.CsDiff10); row["XpDiff10"] = Value(r.XpDiff10);
            row["GoldDiff15"] = Value(r.GoldDiff15); row["CsDiff15"] = Value(r.CsDiff15); row["XpDiff15"] = Value(r.XpDiff15);
        }
        bool champions = title == "Champion";
        if (champions)
        {
            table.Columns.Add("ChampionIcon", typeof(Image));
            foreach (DataRow row in table.Rows) row["ChampionIcon"] = GetAnalysisChampionIcon((string)row["Name"]);
        }
        if (grid.Columns.Count == table.Columns.Count && grid.Columns.Contains("Key"))
        {
            grid.DataSource = table;
            SetAnalysisSamples(grid, rows);
            return;
        }
        grid.DataSource = null;
        grid.Columns.Clear();
        grid.AutoGenerateColumns = false;
        foreach (DataColumn dataColumn in table.Columns)
        {
            DataGridViewColumn column = dataColumn.ColumnName == "ChampionIcon"
                ? new DataGridViewImageColumn { ImageLayout = DataGridViewImageCellLayout.Zoom }
                : dataColumn.ColumnName == "Name" && !champions
                    ? new DataGridViewLinkColumn { LinkColor = AppTheme.Accent, ActiveLinkColor = AppTheme.Accent,
                        VisitedLinkColor = AppTheme.Accent, TrackVisitedState = false, LinkBehavior = LinkBehavior.HoverUnderline }
                    : new DataGridViewTextBoxColumn();
            column.Name = column.DataPropertyName = dataColumn.ColumnName;
            column.ValueType = dataColumn.DataType;
            grid.Columns.Add(column);
        }
        grid.DataSource = table;
        grid.Columns["Key"]!.Visible = false;
        var headers = new Dictionary<string, string>
        {
            ["DamagePerGold"] = "Damage / gold", ["GankDeaths"] = "Gank / roam deaths", ["Picks"] = "Picked off", ["SoloDeaths"] = "Solo deaths",
            ["KillParticipation"] = "Kill participation", ["GoldDiff10"] = "Gold Δ @10", ["CsDiff10"] = "CS Δ @10", ["XpDiff10"] = "XP Δ @10",
            ["GoldDiff15"] = "Gold Δ @15", ["CsDiff15"] = "CS Δ @15", ["XpDiff15"] = "XP Δ @15",
            ["Name"] = title, ["Kda"] = "KDA", ["DamagePerMinute"] = "Damage/min", ["TakenPerMinute"] = "Taken/min",
            ["CsPerMinute"] = "CS/min", ["GoldPerMinute"] = "Gold/min", ["VisionPerMinute"] = "Vision/min",
            ["WinRate"] = "Win %", ["DamagePerMinutePerDeath"] = "Damage/min per death",
            ["CommsShare"] = "Comms share", ["FightCommsShare"] = "Fight comms share", ["Callouts"] = "All spell calls", ["Tracking"] = "Tracking", ["RoamCalls"] = "Roam calls", ["ObjectiveCalls"] = "Objective calls",
            ["SummonerCallouts"] = "All summoner calls", ["UltimateCallouts"] = "All ultimate calls",
            ["EnemyCallouts"] = "Enemy callouts",
            ["EnemySummonerCallouts"] = "Enemy summoners", ["EnemyUltimateCallouts"] = "Enemy ults",
        };
        foreach (DataGridViewColumn column in grid.Columns)
        {
            column.HeaderText = headers.GetValueOrDefault(column.Name, column.Name);
            column.Width = column.Name == "Name" ? ThemeDrawing.Px(grid, 188) : column.Name == "Role" ? 76 :
                column.Name == "Games" ? 58 : column.Name == "WinRate" ? 78 :
                column.Name is "Kills" or "Deaths" or "Assists" ? 60 :
                column.Name.Contains("PerMinute") ? 106 : 70;
            if (column.Name is "CommsShare" or "FightCommsShare") column.Width = 112;
            if (column.Name is "RoamCalls" or "ObjectiveCalls") column.Width = 112;
            if (column.Name.EndsWith("Callouts", StringComparison.Ordinal)) column.Width = column.Name == "EnemyCallouts" ? 108 : 136;
            column.DefaultCellStyle.Alignment = column.ValueType == typeof(string) ? DataGridViewContentAlignment.MiddleLeft : DataGridViewContentAlignment.MiddleRight;
            column.DefaultCellStyle.Format = column.Name switch
            {
                "WinRate" or "CommsShare" or "FightCommsShare" or "KillParticipation" => "P1",
                "Games" or "DamagePerMinute" or "GoldPerMinute" or "TakenPerMinute" or
                    "GoldDiff10" or "GoldDiff15" or "XpDiff10" or "XpDiff15" => "N0",
                "Kda" or "DamagePerGold" => "0.00",
                _ => "0.0"
            };
            column.HeaderCell.Style.Alignment = column.DefaultCellStyle.Alignment;
            column.SortMode = DataGridViewColumnSortMode.Automatic;
        }
        foreach (var col in PlayerMoments.Columns)
        {
            var column = grid.Columns[col.Key]!;
            column.HeaderText = col.Title;
            column.DefaultCellStyle.Format = col.Format;
            column.ToolTipText = col.Help;
        }
        grid.Columns["Role"]!.Width = ThemeDrawing.Px(grid, 117);
        grid.Columns["Role"]!.DefaultCellStyle.Padding = new Padding(ThemeDrawing.Px(grid, 34), 0, 0, 0);
        string[] first = champions ? ["ChampionIcon", "Name", "Role", "Games"] : ["Name", "Role", "Games"];
        var order = first.Concat(AnalysisStatGroups.SelectMany(g => g.Columns)).Append("Key").Distinct().ToArray();
        for (int i = 0; i < order.Length; i++) grid.Columns[order[i]]!.DisplayIndex = i;
        if (champions) grid.Columns["ChampionIcon"]!.Frozen = true;
        grid.Columns["Name"]!.Frozen = true;
        grid.RowTemplate.Height = ThemeDrawing.Px(grid, WorkspaceStyle.RowHeight(AppTheme.Compact, champions));
        foreach (DataGridViewRow row in grid.Rows) row.Height = grid.RowTemplate.Height;
        if (champions)
        {
            var portraits = grid.Columns["ChampionIcon"]!;
            portraits.HeaderText = "";
            portraits.Width = ThemeDrawing.Px(grid, 42);
            grid.Columns["Name"]!.Width = ThemeDrawing.Px(grid, 116);
            portraits.SortMode = DataGridViewColumnSortMode.NotSortable;
            portraits.DefaultCellStyle.Padding = new Padding(2);
            portraits.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            portraits.DefaultCellStyle.NullValue = GetAnalysisChampionIcon("");
            portraits.DefaultCellStyle.Format = "";
        }
        ApplyAnalysisColumnVisibility(grid, champions);
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        grid.Columns["DamagePerGold"]!.ToolTipText = "Average of each game's champion damage divided by gold earned.";
        grid.Columns["SoloDeaths"]!.ToolTipText = "Deaths to a champion who had no assists on that kill.";
        grid.Columns["CommsShare"]!.ToolTipText = "Average player comms share across games with timed transcripts. Recovered overlap is allocated across identified speakers.";
        grid.Columns["FightCommsShare"]!.ToolTipText = "Average player comms share in estimated fight windows. Games without usable fight timing are excluded.";
        grid.Columns["Callouts"]!.ToolTipText = "Average spell calls about enemies, allied teammates or unresolved targets. The caller's own spells are excluded. Tracking, roams and objective calls are separate.";
        grid.Columns["EnemyCallouts"]!.ToolTipText = "Average per eligible game. " + CommsAnalysis.EnemyCountingRule;
        grid.Columns["EnemySummonerCallouts"]!.ToolTipText = "Average summoner spell calls about enemies, including one count for an unexpanded team-wide call.";
        grid.Columns["EnemyUltimateCallouts"]!.ToolTipText = "Average ultimate calls about enemies.";
        grid.Columns["RoamCalls"]!.ToolTipText = "Average per transcribed game. " + CommsAnalysis.RoamCountingRule;
        grid.Columns["ObjectiveCalls"]!.ToolTipText = "Average per transcribed game. " + CommsAnalysis.ObjectiveCountingRule;
        grid.Columns["Tracking"]!.ToolTipText = "Average tracking calls per eligible game. Recording timestamps are used when game timing is missing. " + CommsAnalysis.JungleCountingRule;
        grid.Columns["SummonerCallouts"]!.ToolTipText = "Average per transcribed game. " + CommsAnalysis.SummonerCountingRule;
        grid.Columns["UltimateCallouts"]!.ToolTipText = "Average per transcribed game. " + CommsAnalysis.UltimateCountingRule;
        grid.Columns["Name"]!.DefaultCellStyle.ForeColor = AppTheme.Accent;
        grid.Columns["Name"]!.DefaultCellStyle.SelectionForeColor = AppTheme.Accent;
        grid.Columns["Name"]!.DefaultCellStyle.Font = new Font("Segoe UI Semibold",10f);
        grid.Columns["Games"]!.DefaultCellStyle.ForeColor = AppTheme.Muted;
        if (!champions)
        {
            grid.Columns["Name"]!.ToolTipText = "Open player history and champion statistics.";
        }
        grid.Columns["DamagePerMinute"]!.ToolTipText = "Damage dealt to champions divided by game minutes, averaged across games.";
        grid.Columns["CsPerMinute"]!.ToolTipText = "Lane minions plus neutral minions; jungle subcategories are not added twice.";
        grid.Columns["DamagePerMinutePerDeath"]!.ToolTipText = "Average of each game’s damage/min divided by deaths. Zero deaths uses a divisor of one.";
        foreach (string metric in new[] { "DamagePerGold", "GankDeaths", "Picks", "SoloDeaths" }) grid.Columns[metric]!.Width = 104;
        grid.Columns["DamagePerGold"]!.ToolTipText = "Champion damage per gold earned, averaged per game.";
        grid.Columns["GankDeaths"]!.ToolTipText = TeamMetrics.GankRule + " One death counts once even if several visitors participated.";
        grid.Columns["Picks"]!.ToolTipText = TeamMetrics.PickRule + " " + TeamMetrics.FightRule;
        grid.Columns["SoloDeaths"]!.ToolTipText = "Deaths to an enemy champion with no assists, per game.";
        grid.Columns["KillParticipation"]!.ToolTipText = "Average (kills + assists) / team kills per game. Games with no team kills are excluded.";
        foreach (string metric in new[] { "GoldDiff10", "CsDiff10", "XpDiff10", "GoldDiff15", "CsDiff15", "XpDiff15" })
        {
            grid.Columns[metric]!.ToolTipText = "Player minus opposing role at the named minute, averaged over available measured frames. Missing data is excluded.";
        }
        grid.Columns["Kda"]!.ToolTipText = "(Total kills + total assists) / total deaths. A deathless sample uses a divisor of one.";
        grid.Columns["WinRate"]!.ToolTipText = "Wins / games with a known result. Unknown results are excluded.";
        SetAnalysisSamples(grid, rows);
    }

    private static void SetAnalysisSamples(DataGridView grid, List<AnalysisStatRow> rows)
    {
        grid.Tag = rows.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);
    }

    private static void AnalysisTooltip(object? sender, DataGridViewCellToolTipTextNeededEventArgs e)
    {
        if (sender is not DataGridView grid || e.RowIndex < 0 || e.ColumnIndex < 0 ||
            grid.Tag is not Dictionary<string, AnalysisStatRow> rows || grid.Rows[e.RowIndex].Cells["Key"].Value is not string key ||
            !rows.TryGetValue(key, out var stats)) return;
        var col = grid.Columns[e.ColumnIndex];
        string metric = col.Name;
        if (metric == "ChampionIcon") return;
        e.ToolTipText = col.ToolTipText;
        if (stats.Context.TryGetValue(metric, out var amount))
        {
            string unit = metric.StartsWith("Voice") ? "speaking seconds" :
                metric is "Bank" or "Pressure" or "LaneWon" or "LaneLost" ? "deaths" : "games";
            e.ToolTipText += metric.EndsWith("WinRate") ? $"\n{amount.Sum:N0} wins in {amount.Weight:N0} games." :
                $"\nSample: {amount.Weight:0.##} {unit}.";
        }
        else if (metric is "CommsShare" or "FightCommsShare" or "Tracking" or "RoamCalls" or "ObjectiveCalls" || metric.EndsWith("Callouts"))
        {
            int count = metric == "FightCommsShare" ? stats.FightCommsGames : metric == "Tracking" ? stats.TrackingGames : stats.CommsGames;
            e.ToolTipText += $"\nAvailable in {count} of {stats.Games} games.";
        }
    }

    private void ApplyAnalysisColumnVisibility(DataGridView grid, bool champions)
    {
        if (!grid.Columns.Contains("Name")) return;
        int group = Math.Max(0, analysisStatGroup.SelectedIndex);
        var shown = AnalysisStatGroups[group].Columns.ToHashSet();
        if (AnalysisStatGroups[group].Label == "Ganks & roams")
            shown.RemoveWhere(key => StatBrowser.Perspective(key) != analysisVisitView.SelectedIndex);
        grid.SuspendLayout();
        try
        {
            foreach (DataGridViewColumn c in grid.Columns)
                if (c.Visible && c.Name is not ("Name" or "Role" or "ChampionIcon" or "Games") && !shown.Contains(c.Name))
                    c.Visible = false;
            if (grid.IsHandleCreated) grid.HorizontalScrollingOffset = 0;
            foreach (DataGridViewColumn column in grid.Columns)
            {
                bool identity = column.Name is "Name" or "Games" or "ChampionIcon" ||
                    column.Name == "Role" && (!champions || grid == analysisMatchupsGrid);
                bool metric = shown.Contains(column.Name);
                column.Visible = identity || metric;
                if (!metric && column.Name != "Games") continue;
                int minWidth = column.Name switch
                {
                    "Games" => 74,
                    "Team15" => 240,
                    "Share15" or "ShareEnd" => 134,
                    "Kills" or "Deaths" or "Kda" or "Assists" => 82,
                    "DamagePerMinutePerDeath" or "FightCommsShare" => 134,
                    _ => shown.Count >= 6 ? 99 : 115
                };
                ConfigureFillColumn(column, ThemeDrawing.Px(grid, minWidth));
            }
        }
        finally { grid.ResumeLayout(); }
    }

    // Set both widths before enabling Fill. A hidden tab may have no
    // display rectangle when WinForms tries to redistribute column widths.
    private static void ConfigureFillColumn(DataGridViewColumn column, int minimumWidth)
    {
        column.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        column.Width = Math.Max(column.Width, minimumWidth);
        column.MinimumWidth = minimumWidth;
        column.FillWeight = minimumWidth;
        column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
    }

    private static DarkTranscriptGrid AnalysisGrid(string name)
    {
        var grid = new DarkTranscriptGrid
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, AccessibleName = name, ReadOnly = true,
            Font = new Font("Segoe UI", 10F),
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            AutoGenerateColumns = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            BackgroundColor = AppTheme.Surface, BorderStyle = BorderStyle.None, GridColor = AppTheme.Border,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            EnableHeadersVisualStyles = false, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 44, ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText,
        };
        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = AppTheme.Surface, ForeColor = AppTheme.Text, SelectionBackColor = AppTheme.Selection,
            SelectionForeColor = AppTheme.Text, NullValue = "—", Padding = new Padding(9, 3, 9, 3),
        };
        grid.AlternatingRowsDefaultCellStyle.BackColor = AppTheme.AlternateRow;
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = AppTheme.Raised, ForeColor = AppTheme.Text, SelectionBackColor = AppTheme.Raised,
            SelectionForeColor = AppTheme.Text, Padding = new Padding(8, 6, 8, 6), WrapMode = DataGridViewTriState.True,
            Font = new Font("Segoe UI Semibold", 9.5F),
        };
        grid.RowTemplate.Height = 46;

        grid.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex < 0 || e.Value is not double n) return;
            string key = grid.Columns[e.ColumnIndex].Name;
            Color? color = null;
            if (key.EndsWith("WinRate", StringComparison.Ordinal) || key.EndsWith(" WR", StringComparison.Ordinal))
                color = n >= .6 ? AppTheme.Success : n < .4 ? AppTheme.Error : null;
            else if (key is "GoldDiff10" or "GoldDiff15" or "Team15" or "Pressure" or "LaneWon" or "LaneLost")
                color = n > 0 ? AppTheme.Success : n < 0 ? AppTheme.Error : null;
            if (color.HasValue) e.CellStyle!.ForeColor = e.CellStyle.SelectionForeColor = color.Value;
        };
        return grid;
    }

    private static Label AnalysisLabel(string text, bool heading = false) => new()
    {
        Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 8, 0),
        Font = heading ? new Font("Segoe UI Semibold", 10F) : new Font("Segoe UI", 9.5F),
        ForeColor = heading ? AppTheme.Text : AppTheme.Muted, UseMnemonic = false,
    };
    private static ComboBox AnalysisCombo(string name, bool emphasized = false) => new DarkComboBox()
    {
        Dock = DockStyle.Top, Margin = new Padding(0, 0, 10, 0), DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat, BackColor = AppTheme.Raised, ForeColor = AppTheme.Text, AccessibleName = name,
        DropDownWidth = 350, Emphasized = emphasized,
    };
    private static DateTimePicker AnalysisDate(string name) => new DarkDateTimePicker()
    {
        Dock = DockStyle.Top, Margin = new Padding(0, 0, 10, 0), Format = DateTimePickerFormat.Short,
        ShowCheckBox = true, Checked = false, AccessibleName = name, MinimumSize = new Size(0, 31),
    };
    private static Button AnalysisButton(string text)
    {
        var button = new DarkButton
        {
            Text = text, AccessibleName = text, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
            Margin = new Padding(4, 0, 0, 8), BackColor = AppTheme.Raised, ForeColor = AppTheme.Text, Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderColor = AppTheme.Border;
        return button;
    }

}
