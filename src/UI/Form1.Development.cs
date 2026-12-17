using System.Text.Json;

namespace League_Data_Recorder;

public partial class Form1
{
    private TabPage developmentPageTab = null!;
    private readonly DarkButton developmentTeam = WorkspaceButton("Team", 90);
    private readonly DarkButton developmentIndividual = WorkspaceButton("Individual player", 148);
    private readonly DarkButton developmentTargets = WorkspaceButton("Targets (0)", 120);
    private readonly DarkButton developmentAdd = WorkspaceButton("+ Set target", 122, true);
    private readonly ComboBox developmentPlayer = AnalysisCombo("Player and role", true);
    private readonly ComboBox developmentView = AnalysisCombo("Development view", true);
    private readonly CheckBox developmentOthers = new()
    {
        Text = "Include other players", AutoSize = false, Dock = DockStyle.Fill,
        AccessibleName = "Include players beyond the most played player in each role",
        ForeColor = AppTheme.Text, Cursor = Cursors.Hand, Margin = new Padding(8, 0, 14, 0)
    };
    private readonly Label developmentSummary = AnalysisLabel("");
    private readonly Label developmentLineup = AnalysisLabel("");
    private readonly DarkSurface developmentScroll = new() { Dock = DockStyle.Fill, Margin = Padding.Empty, AutoScroll = true };
    private bool developmentBusy, developmentIsPlayer;
    private DevelopmentTrend[] developmentTrends = [];
    private DevelopmentPattern[] developmentPatterns = [];
    private List<DevelopmentTarget> developmentGoals = [];
    private string developmentTeamKey = "", developmentSlotKey = "";

    private readonly ComboBox developmentTeamPicker = AnalysisCombo("Team", true);
    private readonly ComboBox developmentType = AnalysisCombo("Game type");
    private readonly ComboBox developmentOpponent = AnalysisCombo("Opponent");
    private readonly DateTimePicker developmentFrom = AnalysisDate("From (check to enable)");
    private readonly DateTimePicker developmentTo = AnalysisDate("To (check to enable)");
    private readonly Button developmentRefresh = AnalysisButton("Refresh");
    private LoadingOverlay developmentLoading = null!;
    private AnalysisDataset? developmentChoices;
    private List<AnalysisTeamGame> developmentGames = [];
    private RoleSlot[] developmentLeaders = [];

    private void InitializeDevelopmentWorkspace()
    {
        developmentPageTab = WorkspacePage("Team development");
        developmentPageTab.Name = "developmentPageTab";
        tabControl1.TabPages.Add(developmentPageTab);
        var nav = WorkspaceButton("Team development", 165);
        nav.Name = "developmentNavButton";
        nav.Dock = DockStyle.Fill;
        nav.Margin = analysisNavButton.Margin;
        navigationLayout.Controls.Add(nav, 3, 0);
        nav.Click += (_, _) => tabControl1.SelectedTab = developmentPageTab;
        tabControl1.SelectedIndexChanged += (_, _) => StyleMainNavigation(nav, tabControl1.SelectedTab == developmentPageTab);
        StyleMainNavigation(nav, false);

        var shell = new TableLayoutPanel
        { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty, Padding = new Padding(0, 0, 0, 8) };
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var filters = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 2, Margin = Padding.Empty };
        filters.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        filters.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (int weight in new[] { 38, 26, 36 }) filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, weight));
        foreach (int width in new[] { 154, 154, 105 }) filters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        ConfigureTeamChoiceColors(developmentTeamPicker);
        var selectors = new (string Label, Control Field)[]
        {
            ("Team", developmentTeamPicker), ("Game type", developmentType), ("Opponent", developmentOpponent),
            ("From (optional)", developmentFrom), ("To (optional)", developmentTo)
        };
        for (int i = 0; i < selectors.Length; i++)
        {
            filters.Controls.Add(AnalysisLabel(selectors[i].Label), i, 0);
            filters.Controls.Add(selectors[i].Field, i, 1);
        }
        developmentRefresh.Margin = new Padding(0, 0, 0, 10);
        filters.Controls.Add(developmentRefresh, 5, 1);
        shell.Controls.Add(filters, 0, 0);
        developmentRefresh.Click += async (_, _) => await RefreshAnalysisAsync(refreshMatchData: true);
        developmentTeamPicker.SelectedIndexChanged += (_, _) => RenderDevelopment();
        developmentType.SelectedIndexChanged += (_, _) => RenderDevelopment();
        developmentOpponent.SelectedIndexChanged += (_, _) => RenderDevelopment();
        developmentFrom.ValueChanged += (_, _) => RenderDevelopment();
        developmentTo.ValueChanged += (_, _) => RenderDevelopment();

        var bar = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 5, RowCount = 1,
            BackColor = AppTheme.Surface, Padding = new Padding(8, 0, 0, 0) };
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 98));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 156));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 198));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        foreach (var b in new[] { developmentTeam, developmentIndividual, developmentAdd })
            b.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        bar.Controls.Add(developmentTeam, 0, 0);
        bar.Controls.Add(developmentIndividual, 1, 0);
        var scope = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        developmentPlayer.Margin = Padding.Empty;
        scope.Padding = new Padding(0, 9, 0, 0);
        developmentLineup.Margin = Padding.Empty;
        developmentLineup.TextAlign = ContentAlignment.TopLeft;
        developmentLineup.Padding = new Padding(0, 6, 0, 0);
        developmentLineup.AutoEllipsis = true;
        scope.Controls.AddRange([developmentPlayer, developmentLineup]);
        bar.Controls.Add(scope, 2, 0);
        bar.Controls.Add(developmentOthers, 3, 0);
        bar.Controls.Add(developmentAdd, 4, 0);
        historyToolTip.SetToolTip(developmentOthers,
            "Team uses games with all five role leaders. Individual uses each leader’s games on that role. Check to include all lineups and player choices.");
        var line = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 3, RowCount = 1 };
        line.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 205));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        developmentTargets.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        developmentTargets.Click += (_, _) => developmentView.SelectedIndex = developmentView.SelectedIndex == 4 ? 0 : 4;
        line.Controls.Add(developmentTargets, 2, 0);
        developmentView.Items.AddRange(["Coaching cards", "High priority", "Medium priority", "Strengths", "Targets", "All stats & cutoffs", "Multi-stat trends"]);
        developmentView.SelectedIndex = 0;
        developmentView.Dock = DockStyle.None;
        developmentView.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        developmentSummary.AutoEllipsis = true;
        line.Controls.Add(developmentView, 0, 0);
        line.Controls.Add(developmentSummary, 1, 0);
        shell.Controls.Add(bar, 0, 1);
        shell.Controls.Add(line, 0, 2);
        shell.Controls.Add(developmentScroll, 0, 3);
        developmentPageTab.Controls.Add(shell);
        developmentLoading = LoadingOverlay.Attach(developmentPageTab);
        developmentTeam.Click += (_, _) => { developmentIsPlayer = false; RenderDevelopment(); };
        developmentIndividual.Click += (_, _) => { developmentIsPlayer = true; RenderDevelopment(); };
        developmentOthers.CheckedChanged += (_, _) => RenderDevelopment();
        developmentPlayer.SelectedIndexChanged += (_, _) => { if (!developmentBusy) ShowDevelopmentStats(); };
        developmentView.SelectedIndexChanged += (_, _) => { if (!developmentBusy) DrawDevelopmentList(); };
        developmentAdd.Click += (_, _) => EditDevelopmentTarget(null);
    }

    private void RenderDevelopment()
    {
        if (developmentBusy || developmentPageTab == null || tabControl1.SelectedTab != developmentPageTab) return;
        developmentBusy = true;
        developmentPlayer.BeginUpdate();
        try
        {
            // Share the loaded recordings while keeping separate filter selections.
            static void Choices(ComboBox box, IEnumerable<AnalysisChoice> items, string preferred)
            {
                box.BeginUpdate();
                try
                {
                    box.Items.Clear();
                    box.Items.AddRange(items.ToArray());
                    box.SelectedItem = box.Items.Cast<AnalysisChoice>().FirstOrDefault(c => c.Key == preferred) ??
                        box.Items.Cast<AnalysisChoice>().FirstOrDefault();
                }
                finally { box.EndUpdate(); }
            }
            bool reload = developmentChoices != analysisDataset;
            if (reload)
            {
                bool firstLoad = developmentTeamPicker.Items.Count == 0;
                var previous = firstLoad ? AnalysisSelectedKey(analysisTeamCombo) : AnalysisSelectedKey(developmentTeamPicker);
                var teams = analysisTeamCombo.Items.Cast<AnalysisChoice>().ToArray();
                Choices(developmentTeamPicker, teams, teams.Any(c => c.Key == previous) ? previous : AnalysisSelectedKey(analysisTeamCombo));
                Choices(developmentType, analysisTypeCombo.Items.Cast<AnalysisChoice>(),
                    AnalysisSelectedKey(firstLoad ? analysisTypeCombo : developmentType));
                developmentChoices = analysisDataset;
            }
            string team = AnalysisSelectedKey(developmentTeamPicker);
            if (reload || developmentTeamKey != team)
            {
                var opponents = analysisDataset.Games.Where(g => g.TeamKey == team)
                    .GroupBy(g => g.OpponentKey).Select(g => new AnalysisChoice(g.Key, g.First().OpponentName)).OrderBy(o => o.Name);
                Choices(developmentOpponent, opponents.Prepend(new AnalysisChoice("", "All opponents")),
                    team == developmentTeamKey ? AnalysisSelectedKey(developmentOpponent) : "");
            }
            developmentTeamKey = team;
            developmentGames = GameAnalysis.Filter(analysisDataset, team,
                AnalysisSelectedKey(developmentType), AnalysisSelectedKey(developmentOpponent),
                developmentFrom.Checked ? developmentFrom.Value.Date : null,
                developmentTo.Checked ? developmentTo.Value.Date : null);
            developmentLeaders = StatsRoster.Slots(developmentGames, false);
            StyleSectionButton(developmentTeam, !developmentIsPlayer);
            StyleSectionButton(developmentIndividual, developmentIsPlayer);
            developmentLineup.Visible = !developmentIsPlayer;
            developmentPlayer.Visible = developmentIsPlayer;
            string? last = (developmentPlayer.SelectedItem as RoleSlot)?.Key;
            var slots = developmentOthers.Checked ? StatsRoster.Slots(developmentGames, true) : developmentLeaders;
            developmentPlayer.Items.Clear();
            developmentPlayer.Items.AddRange(slots);
            if (slots.Length > 0)
                developmentPlayer.SelectedItem = slots.FirstOrDefault(s => s.Key == last) ?? slots[0];
            developmentLineup.Text = developmentOthers.Checked ? "All lineups" :
                "Most played  ·  " + string.Join("  /  ", developmentLeaders.Select(s => s.Name.Split('#')[0]));
            historyToolTip.SetToolTip(developmentLineup, string.Join("\n", slots.Select(s => s.ToString())));
        }
        finally { developmentPlayer.EndUpdate(); developmentBusy = false; }
        ShowDevelopmentStats();
    }

    private void ShowDevelopmentStats()
    {
        var slot = developmentIsPlayer ? developmentPlayer.SelectedItem as RoleSlot : null;
        developmentSlotKey = slot?.Key ?? "";
        var games = developmentIsPlayer ? slot?.Appearances.Select(p => new DevelopmentGame(p.Game, p)).ToArray() ?? [] :
            (developmentOthers.Checked ? developmentGames.ToArray() :
                StatsRoster.LineupGames(developmentGames, developmentLeaders)).Select(g => new DevelopmentGame(g)).ToArray();
        var metrics = developmentIsPlayer ? slot == null ? [] : DevelopmentMetrics.PlayerStats(slot.Role) : DevelopmentMetrics.TeamStats;
        developmentTrends = metrics.Select(m => new DevelopmentTrend(m, games)).ToArray();
        developmentPatterns = DevelopmentPatterns.Build(developmentTrends, slot?.Role);
        developmentAdd.Enabled = developmentTeamKey.Length > 0 && metrics.Length > 0;
        developmentGoals = [];
        try
        {
            developmentGoals = DevelopmentTargets.Load().Where(t => t.Team == developmentTeamKey && t.Slot == developmentSlotKey).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            developmentAdd.Enabled = false;
            developmentSummary.Text = "Could not open targets. " + ex.Message;
            historyToolTip.SetToolTip(developmentSummary, developmentSummary.Text);
        }

        developmentGameCount = games.Count(g => !g.Team.PartialStats);
        DrawDevelopmentList();
    }

    private int developmentGameCount;
    private readonly HashSet<CardKind> hiddenPriorities = [];
    private void DrawDevelopmentList()
    {
        int mode = developmentView.SelectedIndex;
        bool targets = mode == 4, catalog = mode == 5;
        developmentTargets.Text = targets ? "Back to cards" : $"Targets ({developmentGoals.Count})";
        developmentTargets.AccessibleName = developmentTargets.Text;
        StyleSectionButton(developmentTargets, targets);
        string context = DevelopmentTrend.Games(developmentGameCount);
        if (!developmentIsPlayer && !developmentOthers.Checked)
            context = $"Main lineup · {developmentGameCount} of {DevelopmentTrend.Games(developmentGames.Count)}";
        string scope = targets ? "Up to 10 games per point · dashed line = target" :
            "Up to 10 eligible games per card";
        if (developmentAdd.Enabled || developmentTeamKey.Length == 0 || developmentTrends.Length == 0)
        {
            developmentSummary.Text = $"{context}   ·   {scope}";
            historyToolTip.SetToolTip(developmentSummary, developmentSummary.Text +
                "\nTrends combine stats from the same set of complete games. Each reading shows its own sample. Cutoffs are coaching estimates.");
        }

        var singles = developmentTrends.Select(t => (Trend: t, Kind: t.Card?.Kind,
            Goal: developmentGoals.FirstOrDefault(g => g.Metric == t.Metric.Key), Pattern: (DevelopmentPattern?)null));
        var patterns = developmentPatterns.Select(p => (Trend: developmentTrends.First(t => t.Metric.Key == p.Evidence[0].Metric.Key),
            p.Kind, Goal: (DevelopmentTarget?)null, Pattern: (DevelopmentPattern?)p));
        // Put trends first within each priority, keeping every original stat available.
        var selected = patterns.Concat(singles)
            .Where(item => mode switch
            {
                1 => item.Kind == CardKind.High,
                2 => item.Kind == CardKind.Medium,
                3 => item.Kind == CardKind.Strength,
                4 => item.Goal != null,
                5 => true,
                6 => item.Pattern != null && item.Kind.HasValue,
                _ => item.Kind.HasValue
            }).OrderBy(item => targets || catalog ? 0 : (int)item.Kind!.Value).ToArray();
        var list = new DevelopmentList { Dock = DockStyle.Top, BackColor = AppTheme.Background };
        list.SuspendLayout();
        bool grouped = mode is 0 or 6;
        CardKind? previous = null;
        var trends = developmentTrends.ToDictionary(t => t.Metric.Key);
        var videos = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool HasVideo(string path)
        {
            if (!videos.TryGetValue(path, out bool found))
                videos[path] = found = File.Exists(path + "_Video.mp4");
            return found;
        }
        foreach (var item in selected)
        {
            if (grouped && item.Kind is CardKind kind && kind != previous)
            {
                previous = kind;
                var header = new PriorityHeading(kind, selected.Count(x => x.Kind == kind), hiddenPriorities.Contains(kind));
                header.Click += (_, _) =>
                {
                    if (!hiddenPriorities.Add(kind)) hiddenPriorities.Remove(kind);
                    header.SetFolded(hiddenPriorities.Contains(kind));
                    list.PerformLayout();
                    developmentScroll.ScrollControlIntoView(header);
                };
                list.Controls.Add(header);
            }
            var sample = GameExample.ForCard(item.Trend, item.Kind, item.Pattern, trends, HasVideo);
            var tile = new DevelopmentTile(item.Trend, item.Goal, targets, catalog,
                () => EditDevelopmentTarget(item.Trend.Metric.Key, item.Pattern), developmentAdd.Enabled, item.Pattern,
                sample == null ? null : async () => await ShowExampleAsync(sample), sample?.Hint, sample?.Time != null);
            list.Controls.Add(tile);
        }
        if (selected.Length == 0)
        {
            var help = AnalysisLabel(developmentTeamKey.Length == 0 ? analysisDataset.Warnings.FirstOrDefault() ?? "Select a team with saved games above." :
                developmentFrom.Checked && developmentTo.Checked && developmentFrom.Value.Date > developmentTo.Value.Date ?
                    "Start date must be on or before end date." :
                developmentGames.Count == 0 ? "No games match the current filters. Widen the dates or choose another opponent." :
                developmentTrends.Length == 0 ? "No ranked roles here. Check Include other players to see all recorded players." :
                targets ? "No targets saved for this selection. Choose Set target to track a stat." :
                !developmentIsPlayer && !developmentOthers.Checked && developmentGameCount == 0
                    ? "No complete games with these five players together. Check Include other players to review all lineups." :
                developmentGameCount == 0 ? "No complete games in this selection. Try a different date range." :
                mode == 6 ? "No multi-stat trends match. All stats & cutoffs shows which readings are available and how they combine." :
                "No cards match this view. Choose All stats & cutoffs to see the measured values.");
            help.Padding = new Padding(20, 8, 20, 8);
            help.BackColor = AppTheme.Surface;
            list.Controls.Add(help);
        }
        developmentScroll.SuspendLayout();
        try
        {
            developmentScroll.AutoScrollPosition = Point.Empty;
            foreach (var old in developmentScroll.Controls.Cast<Control>().ToArray()) old.Dispose();
            developmentScroll.Controls.Add(list);
            list.ResumeLayout(true);
        }
        finally { developmentScroll.ResumeLayout(true); }
    }

    private void EditDevelopmentTarget(string? initial, DevelopmentPattern? pattern = null)
    {
        // Capture the exact team and role even if a background comms refresh
        // finishes while the modal editor is open.
        var trends = pattern == null ? developmentTrends :
            pattern.Evidence.Select(e => developmentTrends.First(t => t.Metric.Key == e.Metric.Key)).ToArray();
        var targets = developmentGoals;
        string team = developmentTeamKey, slot = developmentSlotKey;
        if (trends.Length == 0 || team.Length == 0) return;
        using var dialog = new Form
        {
            Text = "Development target", Font = Font, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96),
            ClientSize = new Size(560, 272), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            Padding = new Padding(16), BackColor = AppTheme.Surface, ForeColor = AppTheme.Text
        };
        var form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 6, Margin = Padding.Empty };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 154));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 154));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int h in new[] { 30, 40, 32, 42, 36, 42 }) form.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        void Wide(Control c, int row) { form.Controls.Add(c, 0, row); form.SetColumnSpan(c, 3); }
        var who = AnalysisLabel(developmentTeamPicker.Text + (slot.Length > 0 ? "  ·  " + developmentPlayer.Text : "  ·  Team"), true);
        who.AutoEllipsis = true;
        Wide(who, 0);
        var stat = AnalysisCombo("Target statistic", true);
        stat.DropDownWidth = ThemeDrawing.Px(this, 535);
        stat.Items.AddRange(trends.Select(t => t.Metric).ToArray());
        Wide(stat, 1);
        var snapshot = AnalysisLabel("");
        Wide(snapshot, 2);
        var direction = AnalysisCombo("Target direction");
        direction.Items.AddRange(["At least", "At most"]);
        form.Controls.Add(direction, 0, 3);
        var number = new NumericUpDown { AccessibleName = "Target value", Dock = DockStyle.Top,
            Minimum = -1000000, Maximum = 1000000, DecimalPlaces = 2, ThousandsSeparator = true,
            BackColor = AppTheme.Inset, ForeColor = AppTheme.Text, Font = new Font("Segoe UI", 11F), Margin = Padding.Empty };
        form.Controls.Add(number, 1, 3);
        var units = AnalysisLabel("");
        units.Padding = new Padding(8, 0, 0, 10);
        form.Controls.Add(units, 2, 3);
        Wide(AnalysisLabel(pattern == null ? "Compare up to 10 recent games with the previous 10." :
            "Each target uses the stat’s own eligible games."), 4);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        var save = WorkspaceButton("Save target", 122, true);
        var cancel = WorkspaceButton("Cancel", 90);
        var remove = WorkspaceButton("Remove target", 124);
        save.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;
        remove.DialogResult = DialogResult.No;
        actions.Controls.AddRange([save, cancel, remove]);
        Wide(actions, 5);
        dialog.Controls.Add(form);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        stat.SelectedIndexChanged += (_, _) =>
        {
            if (stat.SelectedIndex < 0) return;
            var trend = trends[stat.SelectedIndex];
            var metric = trend.Metric;
            var existing = targets.FirstOrDefault(t => t.Metric == metric.Key);
            remove.Visible = existing != null;
            direction.SelectedIndex = (existing?.AtLeast ?? metric.Higher) ? 0 : 1;
            snapshot.Text = $"Current   {metric.Print(trend.Current.Value)}   ·   {trend.Sample}";
            units.Text = metric.Percent ? "%   (enter 60 for 60%)" : "Same units as the stat";
            bool signed = metric.Format == PlayerMoments.Delta || metric.Key == "voiceShift";
            number.Minimum = signed ? metric.Key == "voiceShift" ? -100 : -1000000 : 0;
            number.Maximum = metric.Percent || metric.Key == "voiceShift" ? 100 : 1000000;
            number.DecimalPlaces = metric.Percent ? 1 : metric.Format == "0.00" ? 2 : 0;
            number.Increment = metric.Percent ? 1 : number.DecimalPlaces > 0 ? .1M : 1;
            double value = existing?.Value ?? metric.Good?.Threshold ?? trend.Current.Value ?? 0;
            number.Value = decimal.Round((decimal)Math.Clamp(value * (metric.Percent ? 100 : 1),
                (double)number.Minimum, (double)number.Maximum), number.DecimalPlaces);
        };
        stat.Enabled = pattern != null || initial == null || !targets.Any(t => t.Metric == initial);
        stat.SelectedIndex = Math.Max(0, Array.FindIndex(trends, t => t.Metric.Key == initial));
        var result = dialog.ShowDialog(this);
        if (result is not (DialogResult.No or DialogResult.OK) || stat.SelectedItem is not DevelopmentMetric chosen) return;
        try
        {
            double value = (double)number.Value / (chosen.Percent ? 100 : 1);
            DevelopmentTargets.Save(team, slot, chosen.Key, result == DialogResult.No ? null :
                new(team, slot, chosen.Key, value, direction.SelectedIndex == 0));
            developmentView.SelectedIndex = 4;
            ShowDevelopmentStats();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { MessageBox.Show(this, "Could not save the target. " + ex.Message, "Team development", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}
