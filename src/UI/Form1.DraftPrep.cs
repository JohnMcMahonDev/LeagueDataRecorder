using System.Diagnostics;

namespace League_Data_Recorder;

public partial class Form1
{
    private ComboBox draftTeam = null!;
    private sealed record DraftCard(ComboBox Player, ComboBox Pick, PictureBox Portrait, Label Record, Label SoloRecord, Label PublicRecord);
    private sealed record DraftSlot(string Role, DraftCard Ally, DraftCard Enemy, Label Matchup, Panel MatchupLine, Label ScrimMatchup,
        LinkLabel StatsLink)
    {
        internal ComboBox AllyPlayer => Ally.Player;
        internal ComboBox AllyPick => Ally.Pick;
        internal ComboBox EnemyPlayer => Enemy.Player;
        internal ComboBox EnemyPick => Enemy.Pick;
    }
    private sealed record DraftPlayerChoice(AnalysisPlayerGame? Player)
    {
        public override string ToString() => Player?.Name ?? "Any recorded player";
    }
    private readonly List<DraftSlot> slots = [];
    private readonly Dictionary<(string Role, string Pick, string Opponent), PublicLane> publicLanes = new();
    private PublicPlayer[] scoutedPlayers = [];
    private string? scoutedRegion;
    private CancellationTokenSource? scoutRequest;
    private Label scoutStatus = null!;
    private Button draftEstimateButton = null!;
    private Panel draftScroll = null!;
    private DraftSynergyLinks draftSynergies = null!;
    private TableLayoutPanel draftBreakdown = null!, draftOddsBar = null!;
    private Label draftResultTitle = null!;
    private readonly Dictionary<DraftFactor, (string Label, TeamStatTile Tile)> draftFactors = new();
    private readonly Dictionary<(string Region, string Account), PublicPlayer> draftProfiles = new();
    private readonly Dictionary<string, string> draftAllyAccounts = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? draftEstimateRequest;
    private string? draftEstimatedFor, draftLoadingFor;
    private AnalysisPlayerGame[] draftAllies = [];
    private string[] draftChampions = [];
    private System.Windows.Forms.Timer draftEditTimer = null!;
    private TextBox scoutRoster = null!;
    private DarkTranscriptGrid scoutingGrid = null!;
    private Label draftNote = null!, draftSummary = null!;
    private bool changingDraft;
    private AnalysisDataset draftDataset = new();
    private int draftLoadVersion;
    private TabPage draftTab = null!;

    private void OpenStats(string? url)
    {
        if (url == null)
        {
            MessageBox.Show(this, "Choose a known champion or a full Riot ID (name#tag) first.", "OP.GG");
            return;
        }
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Recovery("Browser unavailable", ex.Message, "Retry", () => OpenStats(url)); }
    }

    private void AddStatsLinks(TableLayoutPanel player, TableLayoutPanel champ, TableLayoutPanel match)
    {
        static string Selected(DataGridView grid, string col) => grid.CurrentRow?.Cells[col].Value as string ?? "";
        player.ColumnCount = 3;
        player.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 138));
        var profile = WorkspaceButton("Open OP.GG", 130);
        profile.Click += (_, _) => OpenStats(OpGg.Player(Selected(analysisPlayersGrid, "Name"), GlobalRegion));
        player.Controls.Add(profile, 2, 0);
        champ.ColumnCount = 3;
        champ.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 174));
        var stats = WorkspaceButton("Open champ stats", 166);
        stats.Click += (_, _) => OpenStats(OpGg.Champion(Selected(analysisChampionsGrid, "Name"), Selected(analysisChampionsGrid, "Role"), region: GlobalRegion));
        champ.Controls.Add(stats, 2, 0);
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 194));
        row.Controls.Add(AnalysisLabel("Matchups played", true), 0, 0);
        var matchup = WorkspaceButton("Open matchup stats", 186);
        matchup.Height = 30;
        matchup.Click += (_, _) => OpenStats(OpGg.Champion(Selected(analysisChampionsGrid, "Name"),
            Selected(analysisMatchupsGrid, "Role"), Selected(analysisMatchupsGrid, "Name"), GlobalRegion));
        row.Controls.Add(matchup, 1, 0);
        match.Controls.Add(row, 0, 2);
    }

    private void InitializeDraftWorkspace()
    {
        draftTab = WorkspacePage("Draft prep");
        tabControl1.TabPages.Add(draftTab);
        var button = WorkspaceButton("Draft prep", 108);
        button.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        navigationLayout.ColumnCount = 4;
        navigationLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        navigationLayout.Width = 456;
        appHeaderLayout.ColumnStyles[1].Width = 456;
        navigationLayout.Controls.Add(button, 3, 0);
        button.Click += (_, _) => tabControl1.SelectedTab = draftTab;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, Padding = new(16, 8, 16, 10) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        draftTab.Controls.Add(root);

        var teamRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        teamRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        teamRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        teamRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
        draftTeam = AnalysisCombo("Recorded scrim team", emphasized: true);
        var reload = WorkspaceButton("Reload scrims", 138);
        teamRow.Controls.Add(AnalysisLabel("Scrim team", true), 0, 0);
        teamRow.Controls.Add(draftTeam, 1, 0);
        teamRow.Controls.Add(reload, 2, 0);
        root.Controls.Add(teamRow, 0, 0);

        var pages = WorkspaceView();
        var draft = WorkspacePage("Draft board");
        var scout = WorkspacePage("Scouting");
        pages.TabPages.AddRange([draft, scout]);
        root.Controls.Add(SectionNavigation(pages, (draft, "Draft board"), (scout, "Scouting")), 0, 1);
        root.Controls.Add(pages, 0, 2);
        draftNote = AnalysisLabel("");
        root.Controls.Add(draftNote, 0, 3);
        BuildDraftBoard(draft);
        BuildPublicScouting(scout, () => pages.SelectedTab = draft);
        pages.SelectedIndexChanged += (_, _) =>
        {
            bool board = pages.SelectedTab == draft;
            teamRow.Visible = draftNote.Visible = board;
            root.RowStyles[0].Height = board ? ThemeDrawing.Px(root, 40) : 0;
            root.RowStyles[3].Height = board ? ThemeDrawing.Px(root, 30) : 0;
        };

        draftTeam.SelectedIndexChanged += (_, _) => PopulateDraft();
        async Task LoadDraftAsync(bool onlyIfChanged = false)
        {
            if (movingRecording || shuttingDownServices) return;
            int version = ++draftLoadVersion;
            string folder = folderTextBox.Text.Trim(), recordings = SharingRecordingsRoot();
            var token = backgroundServices.Token;
            try
            {
                var stamp = await Task.Run(() => RecordingCatalog.Stamp(recordings, true, token), token);
                if (IsDisposed || version != draftLoadVersion || folder != folderTextBox.Text.Trim()) return;
                if (onlyIfChanged && draftStamp == stamp) return;
                draftNote.Text = "Loading scrims…";
                reload.Enabled = false;
                var data = await Task.Run(() => GameAnalysis.Load(folder, backgroundServices.Token));
                if (IsDisposed || version != draftLoadVersion || folder != folderTextBox.Text.Trim()) return;
                data.Games.RemoveAll(g => !DraftWinEstimate.IsScrim(g));
                draftDataset = data;
                tabControl1.BufferNextPaint();
                UpdateDraftTeams();
                draftStamp = stamp;
            }
            catch (OperationCanceledException) when (shuttingDownServices) { }
            catch (Exception ex)
            {
                if (!IsDisposed && version == draftLoadVersion)
                {
                    draftStamp = null;
                    draftDataset = new();
                    UpdateDraftTeams();
                    draftNote.Text = "Could not load scrims. " + ex.Message;
                }
            }
            finally { if (!IsDisposed && version == draftLoadVersion) reload.Enabled = true; }
        }

        reload.Click += async (_, _) => await LoadDraftAsync();
        tabControl1.Selected += async (_, _) =>
        {
            StyleMainNavigation(button, tabControl1.SelectedTab == draftTab);
            if (tabControl1.SelectedTab == draftTab) await LoadDraftAsync(onlyIfChanged: true);
        };
        regionBox.SelectedIndexChanged += (_, _) =>
        {
            CheckScoutingRegion();
            EvaluateDraft();
        };
        EvaluateDraft();
    }

    private void BuildDraftBoard(TabPage page)
    {
        draftEditTimer = new System.Windows.Forms.Timer(components!) { Interval = 200 };
        draftEditTimer.Tick += (_, _) => EvaluateDraft();
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolbar = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 3, Margin = Padding.Empty };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 166));
        draftSummary = AnalysisLabel("", true);
        draftSummary.Font = new Font(Font, FontStyle.Bold);
        draftSummary.AutoEllipsis = true;
        draftSummary.ForeColor = AppTheme.Accent;
        toolbar.Controls.Add(draftSummary, 0, 0);

        var reset = WorkspaceButton("Clear picks", 96);
        reset.Click += (_, _) =>
        {
            changingDraft = true;
            try
            {
                foreach (var slot in slots) slot.AllyPick.Text = slot.EnemyPick.Text = "";
            }
            finally { changingDraft = false; }
            EvaluateDraft();
        };
        toolbar.Controls.Add(reset, 1, 0);
        draftEstimateButton = WorkspaceButton("Estimate Win Odds", 158, primary: true);
        draftEstimateButton.Click += async (_, _) => await EstimateDraftAsync();
        historyToolTip.SetToolTip(draftEstimateButton, "Fetch OP.GG stats and combine them with recorded scrims.");
        toolbar.Controls.Add(draftEstimateButton, 2, 0);
        layout.Controls.Add(toolbar, 0, 0);

        draftScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
        var board = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4, RowCount = 7, Margin = Padding.Empty, Padding = new Padding(0, 0, 8, 0)
        };
        board.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        board.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        board.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));
        board.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        board.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        for (int i = 0; i < LaneMatchups.Roles.Length; i++)
            board.RowStyles.Add(new RowStyle(SizeType.Absolute, 114));
        board.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var synergies = AnalysisLabel("Scrim synergies", true);
        synergies.AutoEllipsis = true;
        historyToolTip.SetToolTip(synergies, "Each line connects two allied picks played together in a recorded scrim. Hover a line for its win rate and sample.");
        var allies = AnalysisLabel("Allied draft", true);
        allies.ForeColor = AppTheme.Accent;
        var enemies = AnalysisLabel("Enemy draft", true);
        enemies.ForeColor = AppTheme.Error;
        enemies.TextAlign = ContentAlignment.MiddleRight;
        board.Controls.Add(synergies, 0, 0);
        board.Controls.Add(allies, 1, 0);
        board.Controls.Add(enemies, 3, 0);
        draftSynergies = new DraftSynergyLinks(historyToolTip) { Dock = DockStyle.Fill, Margin = Padding.Empty };
        board.Controls.Add(draftSynergies, 0, 1);
        board.SetRowSpan(draftSynergies, LaneMatchups.Roles.Length);

        foreach (string role in LaneMatchups.Roles)
        {
            var ally = BuildDraftCard(role, false, out var allyCard);
            var enemy = BuildDraftCard(role, true, out var enemyCard);
            var matchupCard = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = new Padding(6, 6, 6, 4)
            };
            matchupCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 24, 22, 3, 22, 26 })
                matchupCard.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            var roleLabel = AnalysisLabel(role, true);
            roleLabel.Font = new Font(Font, FontStyle.Bold);
            roleLabel.TextAlign = ContentAlignment.MiddleCenter;
            var matchup = AnalysisLabel("");
            matchup.TextAlign = ContentAlignment.MiddleCenter;
            matchup.AutoEllipsis = true;
            var line = new Panel { Dock = DockStyle.Fill, Margin = new Padding(4, 0, 4, 0), BackColor = AppTheme.Border };
            var scrim = AnalysisLabel("");
            scrim.TextAlign = ContentAlignment.MiddleCenter;
            scrim.AutoEllipsis = true;
            var link = new LinkLabel
            {
                Text = "OP.GG ↗", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
                LinkColor = AppTheme.Accent, ActiveLinkColor = AppTheme.Text, DisabledLinkColor = AppTheme.Muted,
                AccessibleName = $"{role} matchup on OP.GG"
            };
            var slot = new DraftSlot(role, ally, enemy, matchup, line, scrim, link);
            slots.Add(slot);
            link.LinkClicked += (_, _) => OpenStats(OpGg.Champion(slot.AllyPick.Text.Trim(), role,
                string.IsNullOrWhiteSpace(slot.EnemyPick.Text) ? null : slot.EnemyPick.Text.Trim(), "global"));
            ally.Player.SelectedIndexChanged += (_, _) => EvaluateDraft();
            enemy.Player.SelectedIndexChanged += (_, _) =>
            {
                if (changingDraft) return;
                UpdateEnemyPickLists();
                EvaluateDraft();
            };

            matchupCard.Controls.Add(roleLabel, 0, 0);
            matchupCard.Controls.Add(matchup, 0, 1);
            matchupCard.Controls.Add(line, 0, 2);
            matchupCard.Controls.Add(scrim, 0, 3);
            matchupCard.Controls.Add(link, 0, 4);
            board.Controls.Add(allyCard, 1, slots.Count);
            board.Controls.Add(matchupCard, 2, slots.Count);
            board.Controls.Add(enemyCard, 3, slots.Count);
        }

        BuildDraftBreakdown();
        board.Controls.Add(draftBreakdown, 0, 6);
        board.SetColumnSpan(draftBreakdown, 4);
        draftScroll.Controls.Add(board);
        layout.Controls.Add(draftScroll, 0, 1);
        page.Controls.Add(layout);
    }

    private DraftCard BuildDraftCard(string role, bool enemy, out Control control)
    {
        string side = enemy ? "enemy" : "allied";
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5, Padding = new Padding(8, 4, 8, 4),
            Margin = new Padding(0, 0, 0, 4), BackColor = AppTheme.Surface
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 26, 26, 17, 17, 17 })
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        var player = AnalysisCombo($"{role} {side} player");
        var pick = AnalysisCombo($"{role} {side} champion");
        pick.DropDownStyle = ComboBoxStyle.DropDown;
        pick.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        pick.AutoCompleteSource = AutoCompleteSource.ListItems;
        pick.TextChanged += (_, _) =>
        {
            if (changingDraft) return;
            draftEditTimer.Stop();
            draftEditTimer.Start();
        };
        var portrait = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 3, 8, 3) };
        var record = AnalysisLabel("");
        record.AutoEllipsis = true;
        var solo = AnalysisLabel("");
        solo.AutoEllipsis = true;
        var global = AnalysisLabel("");
        global.AutoEllipsis = true;
        card.Controls.Add(portrait, 0, 0);
        card.SetRowSpan(portrait, 2);
        card.Controls.Add(player, 1, 0);
        card.Controls.Add(pick, 1, 1);
        card.Controls.Add(record, 0, 2);
        card.SetColumnSpan(record, 2);
        card.Controls.Add(solo, 0, 3);
        card.SetColumnSpan(solo, 2);
        card.Controls.Add(global, 0, 4);
        card.SetColumnSpan(global, 2);
        control = card;
        return new(player, pick, portrait, record, solo, global);
    }

    private void BuildDraftBreakdown()
    {
        draftBreakdown = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1,
            RowCount = 3, Margin = new Padding(0, 8, 0, 8), Padding = new Padding(10), BackColor = AppTheme.Surface,
            Visible = false
        };
        draftBreakdown.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 32, 8, 68 }) draftBreakdown.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        draftResultTitle = AnalysisLabel("", true);
        draftResultTitle.Font = new Font(Font, FontStyle.Bold);
        draftResultTitle.AutoEllipsis = true;
        historyToolTip.SetToolTip(draftResultTitle, "The estimate starts at 50%. Smaller or missing samples carry less weight.");
        draftBreakdown.Controls.Add(draftResultTitle, 0, 0);

        draftOddsBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 3) };
        draftOddsBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        draftOddsBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        draftOddsBar.Controls.Add(new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = AppTheme.Accent }, 0, 0);
        draftOddsBar.Controls.Add(new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = AppTheme.Error }, 1, 0);
        draftBreakdown.Controls.Add(draftOddsBar, 0, 1);

        var factors = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = new Padding(0, 6, 0, 0)
        };
        foreach (var (kind, label) in new[]
        {
            (DraftFactor.Scrims, "Recorded scrims"), (DraftFactor.Synergies, "Scrim synergies"),
            (DraftFactor.Champions, "Global picks"), (DraftFactor.Matchups, "Global matchups"), (DraftFactor.SoloQueue, "Solo queue")
        })
        {
            factors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            var tile = new TeamStatTile { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 5, 0), AccessibleName = label };
            draftFactors.Add(kind, (label, tile));
            factors.Controls.Add(tile, draftFactors.Count - 1, 0);
        }
        draftBreakdown.Controls.Add(factors, 0, 2);
    }

    private void ShowDraftBreakdown(DraftEstimate estimate)
    {
        int ally = (int)Math.Round(100 * estimate.Chance!.Value);
        draftResultTitle.Text = $"Estimated win odds    {ally}% allied  /  {100 - ally}% enemy    ·    Global data for {estimate.MeasuredLanes}/5 lanes";
        draftOddsBar.ColumnStyles[0].Width = ally;
        draftOddsBar.ColumnStyles[1].Width = 100 - ally;
        foreach (var (factor, (label, tile)) in draftFactors)
        {
            var entries = estimate.Evidence.Where(e => e.Group == factor).ToArray();
            double points = entries.Sum(e => e.Effect) * 100;
            string value = entries.Length == 0 ? "—" : points.ToString("+0.0;-0.0;0.0") + " pp";
            string description = entries.Length == 0 ? "No available sample." : "Estimated contribution to allied win odds. pp means percentage points.";
            Color color = points > 0 ? AppTheme.Success : points < 0 ? AppTheme.Error : AppTheme.Accent;
            tile.SetMetric(label, value, entries.Length == 0 ? "" : $"{entries.Length} inputs", color, description);
            historyToolTip.SetToolTip(tile, description + (entries.Length == 0 ? "" : "\n" +
                string.Join("\n", entries.OrderByDescending(e => Math.Abs(e.Effect)).Take(4).Select(e => $"{e.Factor} · {e.Sample}"))));
        }
        draftBreakdown.Visible = true;
    }

    private void UpdateDraftTeams()
    {
        changingDraft = true;
        try
        {
            var choices = draftDataset.Games.GroupBy(g => g.TeamKey).OrderByDescending(g => g.Count())
                .Select(g => new AnalysisChoice(g.Key, g.First().TeamName)).ToArray();
            string previous = AnalysisSelectedKey(draftTeam);
            draftTeam.Items.Clear();
            draftTeam.Items.AddRange(choices);
            draftTeam.SelectedItem = choices.FirstOrDefault(t => t.Key == previous) ??
                choices.FirstOrDefault(t => t.Name.Equals(allyTeamTextBox.Text, StringComparison.OrdinalIgnoreCase)) ??
                choices.FirstOrDefault();
        }
        finally { changingDraft = false; }
        PopulateDraft();
    }

    private void PopulateDraft()
    {
        if (changingDraft) return;
        changingDraft = true;
        try
        {
            var allies = draftAllies = DraftResearch.Allies(draftDataset.Games, AnalysisSelectedKey(draftTeam));
            draftAllyAccounts.Clear();
            foreach (var player in allies.OrderByDescending(p => p.Game.PlayedAt))
                if (OpGg.Roster(player.Account).FirstOrDefault() is { } account)
                    draftAllyAccounts.TryAdd(player.Identity, account);
            draftChampions = analysisChampionDisplayNames.Values.Concat(allies.SelectMany(p => new[] { p.Champion, p.OpponentChampion })
                .Select(AnalysisChampionDisplayName)).Where(n => OpGg.Slug(n).Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();
            foreach (var slot in slots)
            {
                var player = (slot.AllyPlayer.SelectedItem as DraftPlayerChoice)?.Player;
                bool sameTeam = player?.Game.TeamKey == AnalysisSelectedKey(draftTeam);
                var byRole = allies.Where(p => p.Role == slot.Role).OrderByDescending(p => p.Game.PlayedAt).ToArray();
                var choices = byRole.DistinctBy(p => p.Identity).Select(p => new DraftPlayerChoice(p)).ToArray();
                slot.AllyPlayer.Items.Clear();
                slot.AllyPlayer.Items.Add(new DraftPlayerChoice(null));
                slot.AllyPlayer.Items.AddRange(choices);
                slot.AllyPlayer.SelectedItem = sameTeam ? choices.FirstOrDefault(c => c.Player!.Identity == player!.Identity) :
                    player == null && slot.AllyPlayer.Tag as string == AnalysisSelectedKey(draftTeam) ? null : choices.FirstOrDefault();
                if (slot.AllyPlayer.SelectedIndex < 0) slot.AllyPlayer.SelectedIndex = 0;
                slot.AllyPlayer.Tag = AnalysisSelectedKey(draftTeam);

                var played = byRole.GroupBy(p => AnalysisChampionDisplayName(p.Champion))
                    .OrderByDescending(g => g.Count()).Select(g => g.Key);
                FillPicks(slot.AllyPick, played.Concat(draftChampions));
            }
            int games = allies.Select(p => p.Game.GameId).Distinct().Count();
            draftNote.Text = games == 0 ? "No recordings tagged Scrim for this team." : $"{games} recorded scrims";
        }
        finally { changingDraft = false; }
        UpdateEnemyPickLists();
        EvaluateDraft();
    }

    private void UpdateEnemyPickLists()
    {
        changingDraft = true;
        try
        {
            foreach (var slot in slots)
            {
                var player = scoutedPlayers.FirstOrDefault(p => p.Account == slot.EnemyPlayer.SelectedItem as string);
                var preferred = player?.Champions.Select(c => c.Name) ?? Enumerable.Empty<string>();
                FillPicks(slot.EnemyPick, preferred.Concat(draftChampions));
            }
        }
        finally { changingDraft = false; }
    }

    private static void FillPicks(ComboBox box, IEnumerable<string> picks)
    {
        string current = box.Text;
        box.BeginUpdate();
        try
        {
            box.Items.Clear();
            box.Items.AddRange(picks.Distinct(StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
            box.Text = current;
        }
        finally { box.EndUpdate(); }
    }

    private DraftLane[] ReadDraft() => slots.Select(slot =>
    {
        string ally = slot.AllyPick.Text.Trim(), enemy = slot.EnemyPick.Text.Trim();
        string a = OpGg.Slug(ally), b = OpGg.Slug(enemy);
        var allyPublic = publicLanes.GetValueOrDefault((slot.Role, a, b)) ??
            publicLanes.GetValueOrDefault((slot.Role, a, ""));
        var enemyPublic = publicLanes.GetValueOrDefault((slot.Role, b, ""));
        var enemyPlayer = scoutedRegion == OpGg.RosterRegion(scoutRoster.Text, GlobalRegion)
            ? scoutedPlayers.FirstOrDefault(p => p.Account == slot.EnemyPlayer.SelectedItem as string) : null;
        var allyPlayer = (slot.AllyPlayer.SelectedItem as DraftPlayerChoice)?.Player;
        var allyAccount = AllyAccount(allyPlayer);
        var allyProfile = allyAccount is null ? null : draftProfiles.GetValueOrDefault((GlobalRegion, allyAccount.ToUpperInvariant()));
        return new DraftLane(slot.Role, ally, enemy, allyPlayer, enemyPlayer, allyPublic, enemyPublic, allyProfile);
    }).ToArray();

    private string? AllyAccount(AnalysisPlayerGame? player) =>
        player is null ? null : draftAllyAccounts.GetValueOrDefault(player.Identity);

    private string DraftKey(IEnumerable<DraftLane> lanes) => System.Text.Json.JsonSerializer.Serialize(
        new[] { AnalysisSelectedKey(draftTeam), GlobalRegion, scoutedRegion }.Concat(lanes.SelectMany(lane => new[]
        {
            OpGg.Slug(lane.Ally), OpGg.Slug(lane.Enemy), lane.AllyPlayer?.Identity, AllyAccount(lane.AllyPlayer), lane.EnemyPlayer?.Account
        })));

    private static string[] DraftPicks(IEnumerable<DraftLane> lanes) =>
        lanes.SelectMany(lane => new[] { OpGg.Slug(lane.Ally), OpGg.Slug(lane.Enemy) }).Where(p => p.Length > 0).ToArray();

    private static bool DraftDuplicates(DraftLane[] lanes, string[] picks)
    {
        var roster = lanes.Select(lane => lane.EnemyPlayer?.Account).OfType<string>().ToArray();
        return picks.Distinct().Count() < picks.Length || roster.Distinct(StringComparer.OrdinalIgnoreCase).Count() < roster.Length;
    }

    private void EvaluateDraft()
    {
        draftEditTimer?.Stop();
        if (changingDraft || draftEstimateButton == null || scoutRoster == null || slots.Count != LaneMatchups.Roles.Length) return;
        var draft = ReadDraft();
        string key = DraftKey(draft);
        var picks = DraftPicks(draft);
        bool duplicates = DraftDuplicates(draft, picks);
        if (draftLoadingFor != key) draftEstimateRequest?.Cancel();
        bool loading = draftLoadingFor == key && draftEstimateRequest is { IsCancellationRequested: false };
        bool hasEstimate = !duplicates && draftEstimatedFor == key;
        if (!hasEstimate) draftEstimatedFor = null;
        var estimate = DraftWinEstimate.Calculate(draft, draftAllies, AnalysisChampionDisplayName);
        draftEstimateButton.Enabled = !duplicates && picks.Length > 0 && draftEstimateRequest == null;
        draftSummary.Text = duplicates ? "Use each champion and enemy player once." : loading ? "Getting ranked data from OP.GG…" :
            hasEstimate && estimate.Chance is { } chance ? $"Allied win estimate {chance:P0}  ·  Global data for {estimate.MeasuredLanes}/5 lanes" :
            hasEstimate ? "No usable scrim or ranked data for this draft." :
            picks.Length > 0 ? $"{picks.Length}/10 picks selected" : "Pick champions to estimate win odds.";

        for (int i = 0; i < slots.Count; i++)
            RenderDraftLane(slots[i], draft[i], estimate.LaneStats[i]);
        var links = duplicates ? [] : estimate.Synergies.Select(pair =>
        {
            int first = Array.FindIndex(draft, lane => lane.Ally == pair.First);
            int second = Array.FindIndex(draft, lane => lane.Ally == pair.Second);
            return new DraftSynergyLink(first, second, pair);
        }).ToArray();
        draftSynergies.SetLinks(links);
        if (hasEstimate && estimate.Chance.HasValue) ShowDraftBreakdown(estimate);
        else draftBreakdown.Visible = false;
    }

    private void RenderDraftLane(DraftSlot slot, DraftLane lane, DraftLaneStats scrims)
    {
        string Rate(DraftWinRate? record) => record is { } r ? $"{r.Rate:P1} ({r.Games:N0})" : "—";
        string Games(DraftWinRate record) => $"{record.Rate:P1} · {record.Games:N0} games";
        void Portrait(DraftCard card, string name)
        {
            card.Portrait.Image = GetAnalysisChampionIcon(name);
            card.Portrait.AccessibleDescription = name;
        }

        Portrait(slot.Ally, lane.Ally);
        Portrait(slot.Enemy, lane.Enemy);
        slot.Ally.Record.Text = lane.AllyPlayer == null
            ? $"Scrim pick {Rate(scrims.Pick)}"
            : $"Scrim {Rate(scrims.Player)}  ·  Pick {Rate(scrims.Pick)}";
        historyToolTip.SetToolTip(slot.Ally.Record, $"Player in all scrims  {scrims.Player?.ToString() ?? "—"}\n" +
            $"Selected pick in this role  {scrims.Pick?.ToString() ?? "—"}");

        void ShowProfile(DraftCard card, PublicPlayer? player, string champion, string missing)
        {
            var onPick = player?.Champions.FirstOrDefault(p => OpGg.Slug(p.Name) == OpGg.Slug(champion));
            card.SoloRecord.Text = player is null ? missing :
                $"Solo queue {Rate(player.Solo)}  ·  Ranked pick {Rate(onPick?.Record)}";
            historyToolTip.SetToolTip(card.SoloRecord, player is null ? missing :
                $"{player.Account} · {player.Rank}\nSolo queue {player.Solo?.ToString() ?? "—"}\n" +
                $"Ranked record on pick {onPick?.Record.ToString() ?? "—"}");
        }
        string allyMissing = lane.AllyPlayer is null ? "" : AllyAccount(lane.AllyPlayer) is null
            ? "Solo queue unavailable · Riot ID missing" : "Solo queue —";
        ShowProfile(slot.Ally, lane.AllyPublic, lane.Ally, allyMissing);
        ShowProfile(slot.Enemy, lane.EnemyPlayer, lane.Enemy, "");
        slot.Ally.PublicRecord.Text = lane.AllyGlobal?.Champion is { } a ? $"OP.GG pick {Games(a)}" : "";
        slot.Enemy.PublicRecord.Text = lane.EnemyGlobal?.Champion is { } b ? $"OP.GG pick {Games(b)}" : "";
        var global = lane.AllyGlobal?.Matchup;
        slot.Matchup.Text = global is { } matchup ? $"OP.GG {Games(matchup)}" : "OP.GG matchup —";
        slot.ScrimMatchup.Text = scrims.Matchup is { } recorded ? $"Scrim {Games(recorded)}" : "Scrim matchup —";
        double? edge = global?.Rate ?? scrims.Matchup?.Rate;
        slot.MatchupLine.BackColor = edge > .5 ? AppTheme.Success : edge < .5 ? AppTheme.Error : AppTheme.Border;
        var colorLabel = global.HasValue ? slot.Matchup : slot.ScrimMatchup;
        slot.Matchup.ForeColor = slot.ScrimMatchup.ForeColor = AppTheme.Muted;
        if (edge.HasValue && edge != .5) colorLabel.ForeColor = slot.MatchupLine.BackColor;
        historyToolTip.SetToolTip(slot.Matchup, "Allied champion win rate against this enemy champion in the selected role. Source: OP.GG.");
        historyToolTip.SetToolTip(slot.ScrimMatchup, "Allied team win rate in recordings of this exact role matchup.");
        slot.StatsLink.Enabled = OpGg.Slug(lane.Ally).Length > 0;
    }

    private async Task EstimateDraftAsync()
    {
        var draft = ReadDraft();
        var picks = DraftPicks(draft);
        if (draftEstimateRequest != null || picks.Length == 0 || DraftDuplicates(draft, picks)) return;
        string key = DraftKey(draft), region = GlobalRegion;
        var jobs = draft.SelectMany(l => new[] { (l.Role, Pick: l.Ally, Opponent: l.Enemy), (l.Role, Pick: l.Enemy, Opponent: "") })
            .Where(j => OpGg.Slug(j.Pick).Length > 0).Distinct().ToArray();
        var allies = draft.Select(l => AllyAccount(l.AllyPlayer)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        using var request = CancellationTokenSource.CreateLinkedTokenSource(backgroundServices.Token);
        var token = request.Token;
        draftEstimateRequest = request;
        draftLoadingFor = key;
        draftEstimatedFor = null;
        EvaluateDraft();
        async Task<T?> Lookup<T>(Func<Task<T>> load) where T : class
        {
            try { return await load(); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                Debug.WriteLine("OP.GG draft lookup failed. " + ex.Message);
                return null;
            }
        }

        bool showResults = false;
        try
        {
            var laneTasks = Task.WhenAll(jobs.Select(async job =>
                (Job: job, Stats: await Lookup(() => OpGgDraftStats.LaneAsync(job.Pick, job.Role, job.Opponent, token)))));
            var profileTasks = Task.WhenAll(allies.Select(async account =>
                (Account: account, Profile: await Lookup(() => OpGgDraftStats.ProfileAsync(account, region, token)))));
            await Task.WhenAll(laneTasks, profileTasks);
            if (IsDisposed || token.IsCancellationRequested || DraftKey(ReadDraft()) != key) return;
            foreach (var (job, result) in await laneTasks)
            {
                if (result is null || result.Champion == null && result.Matchup == null) continue;
                var laneKey = (job.Role, Pick: OpGg.Slug(job.Pick), Opponent: OpGg.Slug(job.Opponent));
                publicLanes[laneKey] = result;
                if (laneKey.Opponent.Length > 0 && result.Champion.HasValue)
                    publicLanes[(laneKey.Role, laneKey.Pick, "")] = result with { Matchup = null };
            }
            foreach (var (account, profile) in await profileTasks)
                if (profile is not null) draftProfiles[(region, account.ToUpperInvariant())] = profile;
            draftEstimatedFor = key;
            showResults = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            draftEstimateRequest = null;
            draftLoadingFor = null;
            if (!IsDisposed && !shuttingDownServices)
            {
                EvaluateDraft();
                if (showResults && draftBreakdown.Visible)
                    draftScroll.ScrollControlIntoView(draftBreakdown);
            }
        }
    }
}
