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
    private readonly TeamStatTile[] analysisSummary = new TeamStatTile[4];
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
    private bool analysisRendering;
    private static readonly (string Label, string[] Columns)[] AnalysisStatGroups =
    [
        ("Overview", ["WinRate", "Kda", "KillParticipation", "CsPerMinute", "DamagePerMinute"]),
        ("Combat", ["Kills", "Deaths", "Assists", "Kda", "KillParticipation", "GankDeaths", "Picks", "SoloDeaths"]),
        ("Laning", ["GoldDiff10", "CsDiff10", "XpDiff10", "GoldDiff15", "CsDiff15", "XpDiff15"]),
        ("Economy & vision", ["CsPerMinute", "GoldPerMinute", "DamagePerGold", "DamagePerMinute", "TakenPerMinute", "DamagePerMinutePerDeath", "VisionPerMinute"]),
        ("Comms", ["CommsShare", "FightCommsShare", "Tracking", "RoamCalls", "ObjectiveCalls"]),
        ("Spell calls", ["Callouts", "SummonerCallouts", "UltimateCallouts", "EnemyCallouts", "EnemySummonerCallouts", "EnemyUltimateCallouts"])
    ];
    private ComboBox analysisStatGroup = null!;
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
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Margin = Padding.Empty,
            BackColor = AppTheme.Background,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        analysisExtraFiltersRow = new RowStyle(SizeType.Absolute, 0);
        layout.RowStyles.Add(analysisExtraFiltersRow);
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        heading.Controls.Add(AnalysisLabel("Team stats", true), 0, 0);
        analysisRefreshButton = AnalysisButton("Refresh");
        heading.Controls.Add(analysisRefreshButton, 1, 0);
        layout.Controls.Add(heading, 0, 0);

        var filters = new TableLayoutPanel
        { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = Padding.Empty };
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        filters.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        filters.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        analysisTeamCombo = AnalysisCombo("Team", emphasized: true);
        ConfigureTeamChoiceColors();
        analysisTypeCombo = AnalysisCombo("Game type");
        analysisOpponentCombo = AnalysisCombo("Opponent");
        analysisFromDate = AnalysisDate("Start date (check to enable)");
        analysisToDate = AnalysisDate("End date (check to enable)");
        filters.Controls.Add(AnalysisLabel("Team"), 0, 0);
        filters.Controls.Add(analysisTeamCombo, 0, 1);
        filters.Controls.Add(AnalysisLabel("Game type"), 1, 0);
        filters.Controls.Add(analysisTypeCombo, 1, 1);
        analysisFiltersButton = WorkspaceButton("Filters", 118);
        analysisFiltersButton.Dock = DockStyle.Top;
        analysisFiltersButton.Height = 31;
        filters.Controls.Add(analysisFiltersButton, 2, 1);
        analysisTypeCombo.Items.Add(new AnalysisChoice("", "All game types"));
        analysisTypeCombo.SelectedIndex = 0;
        layout.Controls.Add(filters, 0, 1);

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
        layout.Controls.Add(analysisExtraFilters, 0, 2);
        analysisFiltersButton.Click += (_, _) =>
        {
            // Use row height as the state: Control.Visible also reflects hidden parent pages.
            bool show = analysisExtraFiltersRow.Height == 0;
            analysisExtraFiltersRow.Height = show ? ThemeDrawing.Px(this, 78) : 0;
            analysisExtraFilters.Visible = show;
            UpdateAnalysisFilterSummary();
        };

        var summary = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = new Padding(0, 0, 0, 8) };
        for (int i = 0; i < analysisSummary.Length; i++)
        {
            summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            var tile = new TeamStatTile { Dock = DockStyle.Fill, Margin = new Padding(0, 0, i == 3 ? 0 : 8, 0) };
            analysisSummary[i] = tile;
            summary.Controls.Add(tile, i, 0);
        }
        layout.Controls.Add(summary, 0, 3);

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
        { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        detailLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var statFilterRow = new RowStyle(SizeType.Absolute, 42);
        detailLayout.RowStyles.Add(statFilterRow);
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var navButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        var playersTab = WorkspaceButton("Players", 100);
        var comparisonTab = WorkspaceButton("Compare games", 135);
        comparisonTab.Click += (_, _) => analysisWorkspace.SelectedTab = analysisComparisonPage;
        var teamTab = WorkspaceButton("Team + objectives", 168);
        teamTab.Click += (_, _) => analysisWorkspace.SelectedTab = teamPage;
        var statFilter = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 6), Padding = new Padding(10, 3, 0, 0),
            ColumnCount = 3, RowCount = 1, BackColor = AppTheme.Surface
        };
        statFilter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        statFilter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 204));
        statFilter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var statTypeLabel = AnalysisLabel("Show stats", true);
        statTypeLabel.Margin = new Padding(0, 0, 6, 3);
        statFilter.Controls.Add(statTypeLabel, 0, 0);
        analysisStatGroup = AnalysisCombo("Stats type", emphasized: true);
        analysisStatGroup.Items.AddRange(AnalysisStatGroups.Select(group => group.Label).ToArray());
        analysisStatGroup.SelectedIndex = 0;
        analysisStatGroup.Margin = Padding.Empty;
        statFilter.Controls.Add(analysisStatGroup, 1, 0);
        historyToolTip.SetToolTip(analysisStatGroup, "Choose which statistics to show in the table below.");
        playersTab.Click += (_, _) => analysisWorkspace.SelectedTab = analysisPlayersPage;
        void UpdateNavigation()
        {
            var selected = analysisWorkspace.SelectedTab ?? analysisPlayersPage;
            bool playerStats = selected == analysisPlayersPage || selected == analysisChampionsPage || selected == analysisChampionTrendPage;
            StyleSectionButton(playersTab, playerStats);
            StyleSectionButton(teamTab, selected == teamPage);
            StyleSectionButton(comparisonTab, selected == analysisComparisonPage);
            statFilter.Visible = playerStats;
            statFilterRow.Height = playerStats ? ThemeDrawing.Px(this, 42) : 0;
        }
        analysisWorkspace.SelectedIndexChanged += (_, _) => UpdateNavigation();
        analysisWorkspace.HandleCreated += (_, _) => UpdateNavigation();
        UpdateNavigation();
        navButtons.Controls.AddRange(new Control[] { playersTab, teamTab, comparisonTab });
        analysisStatGroup.SelectedIndexChanged += (_, _) =>
        {
            ApplyAnalysisColumnVisibility(analysisPlayersGrid, false);
            ApplyAnalysisColumnVisibility(analysisChampionsGrid, true);
            ApplyAnalysisColumnVisibility(analysisMatchupsGrid, true);
        };
        detailLayout.Controls.Add(navButtons, 0, 0);
        detailLayout.Controls.Add(statFilter, 0, 1);
        detailLayout.Controls.Add(analysisWorkspace, 0, 2);
        layout.Controls.Add(detailLayout, 0, 4);

        var playersLayout = new TableLayoutPanel
        { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        playersLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        playersLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        playersLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var playerHeading = AnalysisLabel("Player averages   ·   Select a name for champion history", true);
        playerHeading.AutoEllipsis = true;
        analysisPlayersGrid = AnalysisGrid("Player averages");
        playersLayout.Controls.Add(playerHeading, 0, 0);
        playersLayout.Controls.Add(analysisPlayersGrid, 0, 1);
        analysisPlayersPage.Controls.Add(playersLayout);

        var championsLayout = new TableLayoutPanel
        { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
        championsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        championsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var playerTrendHeight = new RowStyle(SizeType.Absolute, ThemeDrawing.Px(this, 150));
        championsLayout.RowStyles.Add(playerTrendHeight);
        championsLayout.SizeChanged += (_, _) => playerTrendHeight.Height = Math.Max(ThemeDrawing.Px(this, 150),
            (championsLayout.ClientSize.Height - ThemeDrawing.Px(this, 74)) * .275F);
        championsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        championsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 72.5F));
        var championHeading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        championHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        championHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var back = WorkspaceButton("Back to players", 118);
        back.Click += (_, _) => { analysisWorkspace.SelectedTab = analysisPlayersPage; analysisPlayersGrid.Focus(); };
        championHeading.Controls.Add(back, 0, 0);
        analysisChampionLabel = AnalysisLabel("Player history", true);
        analysisChampionLabel.AutoEllipsis = true;
        championHeading.Controls.Add(analysisChampionLabel, 1, 0);
        analysisChampionsGrid = AnalysisGrid("Champion averages");
        ConfigureAnalysisChampionCells();
        analysisPlayerTrend = new PlayerStatTrendControl();
        analysisChampionTrend = new PlayerStatTrendControl();
        championsLayout.Controls.Add(championHeading, 0, 0);
        championsLayout.Controls.Add(analysisPlayerTrend, 0, 1);
        championsLayout.Controls.Add(AnalysisLabel("Champion averages", true), 0, 2);
        championsLayout.Controls.Add(analysisChampionsGrid, 0, 3);
        analysisChampionsPage.Controls.Add(championsLayout);

        var championTrendLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
        championTrendLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        championTrendLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var championTrendHeight = new RowStyle(SizeType.Absolute, ThemeDrawing.Px(this, 150));
        championTrendLayout.RowStyles.Add(championTrendHeight);
        championTrendLayout.SizeChanged += (_, _) => championTrendHeight.Height = Math.Max(ThemeDrawing.Px(this, 150),
            (championTrendLayout.ClientSize.Height - ThemeDrawing.Px(this, 74)) * .5F);
        championTrendLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        championTrendLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var trendHeading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        trendHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        trendHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var backToPlayer = WorkspaceButton("Back to player", 118);
        backToPlayer.Click += (_, _) => analysisWorkspace.SelectedTab = analysisChampionsPage;
        analysisChampionTrendLabel = AnalysisLabel("Champion history", true);
        trendHeading.Controls.Add(backToPlayer, 0, 0);
        trendHeading.Controls.Add(analysisChampionTrendLabel, 1, 0);
        championTrendLayout.Controls.Add(trendHeading, 0, 0);
        championTrendLayout.Controls.Add(analysisChampionTrend, 0, 1);
        analysisMatchupsGrid = AnalysisGrid("Champion matchups and average statistics");
        championTrendLayout.Controls.Add(analysisMatchupsGrid, 0, 3);
        analysisChampionTrendPage.Controls.Add(championTrendLayout);
        analysisChampionsGrid.SelectionChanged += (_, _) => RenderChampionTrend();
        analysisChampionsGrid.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 &&
                analysisChampionsGrid.Columns[e.ColumnIndex].Name is "Name" or "ChampionIcon")
                analysisWorkspace.SelectedTab = analysisChampionTrendPage;
        };
        analysisChampionsGrid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || analysisChampionsGrid.CurrentRow is null) return;
            analysisWorkspace.SelectedTab = analysisChampionTrendPage;
            e.Handled = e.SuppressKeyPress = true;
        };

        analysisStatusLabel = AnalysisLabel("Open Stats to load saved games. Per-minute stats use each game's duration.");
        analysisStatusLabel.AutoEllipsis = true;
        layout.Controls.Add(analysisStatusLabel, 0, 5);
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
        analysisPlayersGrid.SelectionChanged += (_, _) => RenderAnalysisChampions();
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
        { if (e.TabPage == analysisPageTab) await RefreshAnalysisAsync(onlyIfChanged: true); };
        folderTextBox.TextChanged += async (_, _) =>
        {
            analysisStamp = draftStamp = historyStamp = null;
            historyScan?.Cancel();
            analysisLoadCts?.Cancel();
            if (tabControl1.SelectedTab == analysisPageTab) await RefreshAnalysisAsync();
        };
        FormClosed += (_, _) => { ++analysisLoadVersion; analysisLoadCts?.Cancel(); };
        AddStatsLinks(championHeading, trendHeading, championTrendLayout);
        InitializeAnalysisChampionIcons();
        BindAnalysisStats(analysisPlayersGrid, new List<AnalysisStatRow>(), "Player");
        BindAnalysisStats(analysisChampionsGrid, new List<AnalysisStatRow>(), "Champion");
    }

    private void OpenAnalysisChampionBreakdown()
    {
        if (analysisPlayersGrid.CurrentRow == null) return;
        RenderAnalysisChampions();
        analysisWorkspace.SelectedTab = analysisChampionsPage;
        analysisChampionsGrid.Focus();
    }

    private void UpdateAnalysisFilterSummary()
    {
        int active = (AnalysisSelectedKey(analysisOpponentCombo).Length > 0 ? 1 : 0) +
            (analysisFromDate.Checked ? 1 : 0) + (analysisToDate.Checked ? 1 : 0);
        analysisFiltersButton.Text = active > 0 ? $"Filters ({active})" : "Filters";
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
        if (analysisStamp is null) analysisLoading.SetBusy(true, "Loading game stats…");
        try
        {
            var stamp = await Task.Run(() => HashCode.Combine(RecordingCatalog.Stamp(recordings, true, cts.Token),
                settings.CallDetectionEnabled, settings.Emotion.Enabled), cts.Token);
            if (version != analysisLoadVersion || IsDisposed || Disposing || cts.IsCancellationRequested) return;
            if (onlyIfChanged && stamp == analysisStamp) return;
            analysisStamp = null;
            analysisRefreshButton.Enabled = false;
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
            var paths = dataset.Games.Select(g => g.RecordingPath).Distinct().ToArray();
            var token = cts.Token;
            if (refreshMatchData && paths.Any(MissingMatchFiles) &&
                !string.IsNullOrWhiteSpace(await Task.Run(_leagueClientApi.GetGameflowPhaseAsync, token)))
            {
                bool updated = false;
                foreach (var path in paths.Where(MissingMatchFiles))
                {
                    token.ThrowIfCancellationRequested();
                    if (version != analysisLoadVersion || IsDisposed || Disposing) return;
                    analysisStatusLabel.Text = "Checking missing match data · " + Path.GetFileName(path);
                    string name = Path.GetFileName(path);
                    if (name.StartsWith("Game_") && long.TryParse(name[5..], out long id))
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
            var reports = new (CommsAnalysisReport? Report, ObjectivePreparationReport? Preparation, string? Warning)[paths.Length];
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
                        reports[i].Report = await CommsAnalysisCache.GetAsync(path, GetTranscriptOutputPath(path),
                            () => ReadTranscriptAsync(path), settings.CallDetectionEnabled, settings.Emotion.Enabled, ct);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                        ArgumentException or InvalidOperationException or InvalidDataException or FormatException)
                    {
                        reports[i].Warning = $"{Path.GetFileName(path)} comms: {ex.Message}";
                        // A missing role file or a read-only report folder must not hide
                        // the same measurable preparation blocks shown in the player.
                        if (settings.CallDetectionEnabled)
                        {
                            try
                            {
                                var transcript = await TranscribeAudio.LoadExistingTranscriptAsync(path, GetTranscriptOutputPath(path), cancellationToken: ct);
                                if (transcript != null)
                                    reports[i].Preparation = ObjectivePreparation.Analyze(path, transcript,
                                        CommsAnalysis.AudioToGameOffset(path, transcript, new CommsAnalysisReport()));
                            }
                            catch (Exception fallback) when (fallback is not OperationCanceledException)
                            { reports[i].Warning += " · Preparation unavailable. " + fallback.Message; }
                        }
                    }
                    progress.Report(Interlocked.Increment(ref done));
                }), token);
            if (version != analysisLoadVersion || IsDisposed || Disposing || token.IsCancellationRequested) return;
            for (int i = 0; i < paths.Length; ++i)
            {
                if (reports[i].Warning is { } warning) dataset.Warnings.Add(warning);
                if (reports[i].Report is { } report) GameAnalysis.AttachComms(dataset, paths[i], report);
                else if (reports[i].Preparation is { } prep) GameAnalysis.AttachPreparation(dataset, paths[i], prep);
            }
            RenderAnalysis();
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
            { analysisRefreshButton.Enabled = true; analysisLoading.SetBusy(false); }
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
        if (analysisRendering || analysisSummary[0] is null) return;
        tabControl1.BufferNextPaint();
        UpdateAnalysisFilterSummary();
        DateTime? from = analysisFromDate.Checked ? analysisFromDate.Value.Date : null;
        DateTime? to = analysisToDate.Checked ? analysisToDate.Value.Date : null;
        analysisFilteredGames = GameAnalysis.Filter(analysisDataset, AnalysisSelectedKey(analysisTeamCombo),
            AnalysisSelectedKey(analysisTypeCombo), AnalysisSelectedKey(analysisOpponentCombo), from, to);
        UpdateGameComparisonChoices();
        string previousPlayer = AnalysisSelectedPlayer();
        var games = analysisFilteredGames;
        int wins = games.Count(g => g.Won == true), losses = games.Count(g => g.Won == false);
        string Rate(int w, int count) => count == 0 ? "—" : ((double)w / count).ToString("P1");
        string Duration(IEnumerable<AnalysisTeamGame> items) => GameAnalysis.Average(items.Select(g => g.Minutes)) is double minutes
            ? $"{(int)Math.Round(minutes * 60) / 60}:{(int)Math.Round(minutes * 60) % 60:00}" : "—";
        int players = games.SelectMany(g => g.Players).Select(p => p.Identity).Distinct().Count();
        int unknown = games.Count - wins - losses;
        string record = $"{wins} wins · {losses} losses" + (unknown > 0 ? $" · {unknown} unknown" : "");
        analysisSummary[0].SetMetric("Win rate", Rate(wins, wins + losses), "", AppTheme.Accent, record);
        analysisSummary[1].SetMetric("Games", games.Count.ToString(), $"{players} players", AppTheme.Accent, record);
        string byResult = $"Wins {Duration(games.Where(g => g.Won == true))} · Losses {Duration(games.Where(g => g.Won == false))}";
        analysisSummary[2].SetMetric("Avg. game duration", Duration(games), "", AppTheme.Accent, byResult);
        double? outlook = GameAnalysis.Average(games.Select(g => g.Outlook));
        analysisSummary[3].SetMetric("Team Outlook", OutlookScore(outlook), "", AppTheme.Accent,
            "Average Outlook across games with comms analysis.");
        historyToolTip.SetToolTip(analysisSummary[0], record);
        historyToolTip.SetToolTip(analysisSummary[2], byResult);
        analysisRendering = true;
        try
        {
            BindAnalysisStats(analysisPlayersGrid, GameAnalysis.PlayerRows(games), "Player");
            if (analysisPlayersGrid.Rows.Count > 0)
            {
                var row = analysisPlayersGrid.Rows.Cast<DataGridViewRow>()
                    .FirstOrDefault(r => (string?)r.Cells["Key"].Value == previousPlayer) ?? analysisPlayersGrid.Rows[0];
                analysisPlayersGrid.ClearSelection();
                analysisPlayersGrid.CurrentCell = row.Cells["Name"];
                row.Selected = true;
            }
            RenderAnalysisObjectives();
            UpdateTeamDashboard(TeamMetrics.Summarize(games));
        }
        finally { analysisRendering = false; }
        RenderAnalysisChampions();
        analysisStatusLabel.Text = from > to ? "Start date must be on or before end date." :
            analysisDataset.Games.Count == 0 ? analysisDataset.Warnings.FirstOrDefault() ?? "No saved post-game files found in this folder." :
            $"{games.Count} games shown · — indicates insufficient data." +
            (analysisDataset.Warnings.Count > 0 ? $"  {analysisDataset.Warnings.Count} data issue(s); hover here for details." : "");
        historyToolTip.SetToolTip(analysisStatusLabel, analysisStatusLabel.Text + "\n" + string.Join("\n", analysisDataset.Warnings.Take(8)));
    }

    private string AnalysisSelectedPlayer() => analysisPlayersGrid.CurrentRow?.Cells["Key"].Value as string ?? "";
    private static string AnalysisSelectedKey(ComboBox combo) => (combo.SelectedItem as AnalysisChoice)?.Key ?? "";

    private void RenderAnalysisChampions()
    {
        if (analysisRendering) return;
        string identity = AnalysisSelectedPlayer();
        string player = analysisPlayersGrid.CurrentRow?.Cells["Name"].Value as string ?? "Select a player above";
        analysisChampionLabel.Text = player + " · Performance history";
        if (identity.Length == 0 && (analysisWorkspace.SelectedTab == analysisChampionsPage || analysisWorkspace.SelectedTab == analysisChampionTrendPage))
            analysisWorkspace.SelectedTab = analysisPlayersPage;
        string? selectedChampion = analysisChampionsGrid.CurrentRow?.Cells["Key"].Value as string;
        BindAnalysisStats(analysisChampionsGrid, GameAnalysis.ChampionRows(analysisFilteredGames, identity), "Champion");
        var selectedRow = analysisChampionsGrid.Rows.Cast<DataGridViewRow>()
            .FirstOrDefault(r => (string?)r.Cells["Key"].Value == selectedChampion);
        if (selectedRow is not null) analysisChampionsGrid.CurrentCell = selectedRow.Cells["ChampionIcon"];
        analysisPlayerTrend.SetPlayers(analysisFilteredGames.SelectMany(g => g.Players).Where(p => p.Identity == identity));
        RenderChampionTrend();
    }

    private void RenderChampionTrend()
    {
        if (analysisRendering || analysisChampionTrend is null) return;
        string identity = AnalysisSelectedPlayer();
        string champion = analysisChampionsGrid.CurrentRow?.Cells["Key"].Value as string ?? "";
        string player = analysisPlayersGrid.CurrentRow?.Cells["Name"].Value as string ?? "";
        analysisChampionTrendLabel.Text = player + " · " + AnalysisChampionDisplayName(champion) + " history and matchups";
        BindAnalysisStats(analysisMatchupsGrid, GameAnalysis.MatchupRows(analysisFilteredGames, identity, champion), "Champion");
        analysisMatchupsGrid.Columns["Name"]!.HeaderText = "Opponent";
        analysisChampionTrend.SetPlayers(analysisFilteredGames.SelectMany(g => g.Players)
            .Where(p => p.Identity == identity && p.Champion.Equals(champion, StringComparison.OrdinalIgnoreCase)));
    }

    private void RenderAnalysisObjectives()
    {
        var table = new DataTable();
        table.Columns.Add("Objective", typeof(string));
        table.Columns.Add("PrepSeconds", typeof(double));
        table.Columns.Add("Samples", typeof(int));
        foreach (string prefix in new[] { "With", "Vs" })
        {
            table.Columns.Add(prefix + "Record", typeof(string));
            table.Columns.Add(prefix + "WinRate", typeof(double));
        }
        foreach (string objective in GameAnalysis.ObjectiveNames)
        {
            var row = table.NewRow();
            row["Objective"] = objective;
            foreach (string prefix in new[] { "With", "Vs" })
            {
                var obtained = analysisFilteredGames.Where(g =>
                {
                    var owner = prefix == "With" ? g : analysisDataset.Games.FirstOrDefault(o =>
                        o.GameId == g.GameId && o.TeamId != g.TeamId);
                    return owner != null && owner.Objectives.TryGetValue(objective, out var taken) && taken == true;
                }).ToList();
                int wins = obtained.Count(g => g.Won == true), losses = obtained.Count(g => g.Won == false);
                row[prefix + "Record"] = obtained.Count > 0 ? $"{wins}–{losses}" +
                    (obtained.Count > wins + losses ? $" (+{obtained.Count - wins - losses} ?)" : "") : "—";
                row[prefix + "WinRate"] = wins + losses == 0 ? DBNull.Value : (object)((double)wins / (wins + losses));
            }
            string kind = objective.ToLowerInvariant();
            var prep = analysisFilteredGames.SelectMany(g => g.Preparation.Windows)
                .Where(w => w.Kind == kind || kind == "soul" && w.IsSoul).ToArray();
            row["Samples"] = prep.Count(w => w.LeadSeconds.HasValue);
            row["PrepSeconds"] = GameAnalysis.Average(prep.Select(w => w.LeadSeconds)) is double lead ? lead : DBNull.Value;
            table.Rows.Add(row);
        }
        analysisObjectivesGrid.DataSource = table;
        var titles = new[] { "Objective", "Prep lead time", "Samples", "Taken W–L", "Taken WR", "Lost W–L", "Lost WR" };
        foreach (DataGridViewColumn column in analysisObjectivesGrid.Columns)
        {
            column.HeaderText = titles[column.Index];
            column.DefaultCellStyle.Alignment = column.Index == 0 ? DataGridViewContentAlignment.MiddleLeft : DataGridViewContentAlignment.MiddleCenter;
            column.HeaderCell.Style.Alignment = column.DefaultCellStyle.Alignment;
            if (column.Name.EndsWith("WinRate", StringComparison.Ordinal)) column.DefaultCellStyle.Format = "P1";
            column.Resizable = DataGridViewTriState.False;
        }
        analysisObjectivesGrid.Columns["PrepSeconds"]!.DefaultCellStyle.Format = "0.0' s'";
        analysisObjectivesGrid.Columns["Samples"]!.ToolTipText = "Captures with a measured first mention and known spawn time.";
        analysisObjectivesGrid.Columns["PrepSeconds"]!.ToolTipText = ObjectivePreparation.Method + "\n" +
            string.Join("\n", analysisFilteredGames.Select(g => g.Preparation.Status.Replace(ObjectivePreparation.Method, "").Trim()).Where(s => s.Length > 0).Distinct().Take(3));
        analysisObjectivesGrid.Columns["Objective"]!.Frozen = true;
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
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i]; var row = table.Rows[i];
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
        grid.DataSource = null;
        grid.Columns.Clear();
        grid.AutoGenerateColumns = false;
        foreach (DataColumn dataColumn in table.Columns)
        {
            DataGridViewColumn column = dataColumn.ColumnName == "ChampionIcon"
                ? new DataGridViewImageColumn { ImageLayout = DataGridViewImageCellLayout.Zoom }
                : dataColumn.ColumnName == "Name" && !champions
                    ? new DataGridViewLinkColumn { LinkColor = AppTheme.Accent, ActiveLinkColor = AppTheme.Accent,
                        VisitedLinkColor = AppTheme.Accent, TrackVisitedState = false, LinkBehavior = LinkBehavior.AlwaysUnderline }
                    : new DataGridViewTextBoxColumn();
            column.Name = column.DataPropertyName = dataColumn.ColumnName;
            column.ValueType = dataColumn.DataType;
            grid.Columns.Add(column);
        }
        grid.DataSource = table;
        grid.Columns["Key"]!.Visible = false;
        var headers = new Dictionary<string, string>
        {
            ["DamagePerGold"] = "Damage / gold", ["GankDeaths"] = "Gank deaths", ["Picks"] = "Picked off", ["SoloDeaths"] = "Solo deaths",
            ["KillParticipation"] = "KP %", ["GoldDiff10"] = "Gold Δ @10", ["CsDiff10"] = "CS Δ @10", ["XpDiff10"] = "XP Δ @10",
            ["GoldDiff15"] = "Gold Δ @15", ["CsDiff15"] = "CS Δ @15", ["XpDiff15"] = "XP Δ @15",
            ["Name"] = title, ["Kda"] = "KDA", ["DamagePerMinute"] = "Damage/min", ["TakenPerMinute"] = "Taken/min",
            ["CsPerMinute"] = "CS/min", ["GoldPerMinute"] = "Gold/min", ["VisionPerMinute"] = "Vision/min",
            ["WinRate"] = "Win %", ["DamagePerMinutePerDeath"] = "Dmg/min/death",
            ["CommsShare"] = "Comms share", ["FightCommsShare"] = "Fight comms share", ["Callouts"] = "All spell calls", ["Tracking"] = "Tracking", ["RoamCalls"] = "Roam calls", ["ObjectiveCalls"] = "Objective calls",
            ["SummonerCallouts"] = "All summoner calls", ["UltimateCallouts"] = "All ultimate calls",
            ["EnemyCallouts"] = "Enemy callouts",
            ["EnemySummonerCallouts"] = "Enemy summoners", ["EnemyUltimateCallouts"] = "Enemy ults",
        };
        foreach (DataGridViewColumn column in grid.Columns)
        {
            column.HeaderText = headers.GetValueOrDefault(column.Name, column.Name);
            column.Width = column.Name == "Name" ? 200 : column.Name == "Role" ? 76 :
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
        string[] first = champions ? ["ChampionIcon", "Name", "Role", "Games"] : ["Name", "Role", "Games"];
        var order = first.Concat(AnalysisStatGroups.SelectMany(g => g.Columns)).Append("Key").Distinct().ToArray();
        for (int i = 0; i < order.Length; i++) grid.Columns[order[i]]!.DisplayIndex = i;
        if (champions) grid.Columns["ChampionIcon"]!.Frozen = true;
        grid.Columns["Name"]!.Frozen = true;
        grid.RowTemplate.Height = ThemeDrawing.Px(grid, champions ? 42 : 34);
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
        grid.Columns["Tracking"]!.ToolTipText = "Average tracking calls per game with usable clock timing. " + CommsAnalysis.JungleCountingRule;
        grid.Columns["SummonerCallouts"]!.ToolTipText = "Average per transcribed game. " + CommsAnalysis.SummonerCountingRule;
        grid.Columns["UltimateCallouts"]!.ToolTipText = "Average per transcribed game. " + CommsAnalysis.UltimateCountingRule;
        var byKey = rows.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in grid.Rows)
            if (row.Cells["Key"].Value is string key && byKey.TryGetValue(key, out var stats))
                foreach (string metric in new[] { "CommsShare", "FightCommsShare", "Callouts", "Tracking", "SummonerCallouts", "UltimateCallouts", "EnemyCallouts", "EnemySummonerCallouts", "EnemyUltimateCallouts", "RoamCalls", "ObjectiveCalls" })
                {
                    int coverage = metric == "FightCommsShare" ? stats.FightCommsGames : metric == "Tracking" ? stats.TrackingGames : stats.CommsGames;
                    row.Cells[metric].ToolTipText = grid.Columns[metric]!.ToolTipText + $"\nAvailable in {coverage} of {stats.Games} games. Missing games are excluded.";
                }
        grid.Columns["Name"]!.DefaultCellStyle.ForeColor = AppTheme.Accent;
        if (!champions)
        {
            grid.Columns["Name"]!.ToolTipText = "Open player history and champion statistics.";
            foreach (DataGridViewRow row in grid.Rows) row.Cells["Name"].ToolTipText = grid.Columns["Name"]!.ToolTipText;
        }
        grid.Columns["DamagePerMinute"]!.ToolTipText = "Damage dealt to champions divided by game minutes, averaged across games.";
        grid.Columns["CsPerMinute"]!.ToolTipText = "Lane minions plus neutral minions; jungle subcategories are not added twice.";
        grid.Columns["DamagePerMinutePerDeath"]!.ToolTipText = "Average of each game’s damage/min divided by deaths. Zero deaths uses a divisor of one.";
        foreach (string metric in new[] { "DamagePerGold", "GankDeaths", "Picks", "SoloDeaths" }) grid.Columns[metric]!.Width = 104;
        grid.Columns["DamagePerGold"]!.ToolTipText = "Champion damage per gold earned, averaged per game.";
        grid.Columns["GankDeaths"]!.ToolTipText = TeamMetrics.GankRule + " " + TeamMetrics.FightRule;
        grid.Columns["Picks"]!.ToolTipText = TeamMetrics.PickRule + " " + TeamMetrics.FightRule;
        grid.Columns["SoloDeaths"]!.ToolTipText = "Deaths to an enemy champion with no assists, per game.";
        grid.Columns["KillParticipation"]!.ToolTipText = "Average (kills + assists) / team kills per game. Games with no team kills are excluded.";
        foreach (string metric in new[] { "GoldDiff10", "CsDiff10", "XpDiff10", "GoldDiff15", "CsDiff15", "XpDiff15" })
        {
            grid.Columns[metric]!.Width = 108;
            grid.Columns[metric]!.ToolTipText = "Player minus opposing role at the named minute, averaged over available measured frames. Missing data is excluded.";
        }
        grid.Columns["Kda"]!.ToolTipText = "(Total kills + total assists) / total deaths. A deathless sample uses a divisor of one.";
        grid.Columns["WinRate"]!.ToolTipText = "Wins / games with a known result. Unknown results are excluded.";
    }

    private void ApplyAnalysisColumnVisibility(DataGridView grid, bool champions)
    {
        if (!grid.Columns.Contains("Name")) return;
        int group = Math.Max(0, analysisStatGroup.SelectedIndex);
        var shown = AnalysisStatGroups[group].Columns.ToHashSet();
        foreach (DataGridViewColumn column in grid.Columns)
        {
            bool identity = column.Name is "Name" or "Games" or "ChampionIcon" ||
                column.Name == "Role" && (!champions || grid == analysisMatchupsGrid);
            bool metric = shown.Contains(column.Name);
            column.Visible = identity || metric;
            if (metric || column.Name == "Games")
            {
                int minWidth = column.Name is "Games" or "Kills" or "Deaths" or "Kda" ? 54 :
                    column.Name is "EnemySummonerCallouts" or "EnemyUltimateCallouts" or "FightCommsShare" ? 94 : 76;
                ConfigureFillColumn(column, ThemeDrawing.Px(grid, minWidth));
            }
        }
    }

    // Set both widths before enabling Fill. A hidden tab may have no
    // display rectangle when WinForms tries to redistribute column widths.
    private static void ConfigureFillColumn(DataGridViewColumn column, int minimumWidth)
    {
        column.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        column.Width = Math.Max(column.Width, minimumWidth);
        column.MinimumWidth = minimumWidth;
        column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
    }

    private static DarkTranscriptGrid AnalysisGrid(string name)
    {
        var grid = new DarkTranscriptGrid
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, AccessibleName = name, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            AutoGenerateColumns = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            BackgroundColor = AppTheme.Surface, BorderStyle = BorderStyle.None, GridColor = AppTheme.Border,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            EnableHeadersVisualStyles = false, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 40, ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText,
        };
        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = AppTheme.Surface, ForeColor = AppTheme.Text, SelectionBackColor = AppTheme.Selection,
            SelectionForeColor = AppTheme.Text, NullValue = "—", Padding = new Padding(6, 0, 6, 0),
        };
        grid.AlternatingRowsDefaultCellStyle.BackColor = AppTheme.Inset;
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = AppTheme.Raised, ForeColor = AppTheme.Text, SelectionBackColor = AppTheme.Raised,
            SelectionForeColor = AppTheme.Text, Padding = new Padding(6), WrapMode = DataGridViewTriState.True,
        };
        grid.RowTemplate.Height = 32;
        grid.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex < 0 || !grid.Columns[e.ColumnIndex].Name.EndsWith("WinRate", StringComparison.Ordinal)
                || e.Value is not double rate) return;
            e.CellStyle!.BackColor = rate >= .6 ? Color.FromArgb(30, 65, 52) :
                rate < .4 ? Color.FromArgb(75, 38, 46) : Color.FromArgb(70, 60, 35);
            e.CellStyle.ForeColor = AppTheme.Text;
        };
        return grid;
    }

    private static Label AnalysisLabel(string text, bool heading = false) => new()
    {
        Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 8, 0),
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
