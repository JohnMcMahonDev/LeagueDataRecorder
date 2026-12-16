namespace League_Data_Recorder;

public partial class Form1
{
    private void BuildDraftBoard(TabPage page)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var toolbar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
        toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int width in new[] { 100, 100, 104, 176 }) toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        draftSummary = AnalysisLabel("", true);
        draftSummary.ForeColor = AppTheme.Accent;
        draftSummary.Margin = new Padding(0, 0, 6, 10);
        draftSummary.AutoEllipsis = true;
        toolbar.Controls.Add(draftSummary, 0, 0);
        pinDraft = WorkspaceButton("Pin draft", 92);
        restoreDraft = WorkspaceButton("Restore", 92);
        var clear = WorkspaceButton("Clear picks", 96);
        draftEstimateButton = WorkspaceButton("Estimate Win Odds", 168, true);
        foreach (var button in new[] { pinDraft, restoreDraft, clear, draftEstimateButton })
        {
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(0, 0, 8, 10);
        }
        toolbar.Controls.Add(pinDraft, 1, 0);
        toolbar.Controls.Add(restoreDraft, 2, 0);
        toolbar.Controls.Add(clear, 3, 0);
        toolbar.Controls.Add(draftEstimateButton, 4, 0);
        historyToolTip.SetToolTip(pinDraft, "Save this full estimate for comparison until you unpin or change players.");
        historyToolTip.SetToolTip(restoreDraft, "Restore the pinned champions for this roster.");
        historyToolTip.SetToolTip(draftEstimateButton, "Use OP.GG role matchups, ranked profiles and bot duos alongside local scrims and composition.");
        pinDraft.Click += (_, _) =>
        {
            pinnedDraft = pinnedDraft == null && displayedEstimate != null
                ? new(DraftContext(), BoardPicks(), restoredDraft?.Lanes ?? ReadDraft(), displayedEstimate) : null;
            EvaluateDraft();
        };
        restoreDraft.Click += (_, _) =>
        {
            if (pinnedDraft == null) return;
            var saved = pinnedDraft;
            SetBoard(saved.Picks);
            restoredDraft = saved;
            draftEstimatedFor = DraftKey();
            EvaluateDraft();
        };
        clear.Click += (_, _) => SetBoard(null);
        draftEstimateButton.Click += async (_, _) => await EstimateDraftAsync();
        layout.Controls.Add(toolbar, 0, 0);

        draftScroll = new DarkSurface { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
        var board = new TableLayoutPanel
        {
            Dock = DockStyle.Top, ColumnCount = 4, RowCount = 7, Margin = Padding.Empty,
            Padding = new Padding(0, 0, 8, 0), BackColor = AppTheme.Background
        };
        board.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
        board.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        board.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        board.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        board.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        for (int i = 0; i < 6; i++) board.RowStyles.Add(new RowStyle(SizeType.Absolute, 116));
        void Heading(string name, int column, Color color, ContentAlignment align)
        {
            var label = AnalysisLabel(name, true);
            label.ForeColor = color;
            label.Margin = Padding.Empty;
            label.AutoEllipsis = true;
            label.TextAlign = align;
            board.Controls.Add(label, column, 0);
        }
        Heading("Pairs", 0, AppTheme.Muted, ContentAlignment.MiddleLeft);
        Heading("Allied draft", 1, AppTheme.Accent, ContentAlignment.MiddleLeft);
        Heading("Ally win rate", 2, AppTheme.Muted, ContentAlignment.MiddleCenter);
        Heading("Enemy draft", 3, AppTheme.Error, ContentAlignment.MiddleRight);
        draftSynergies = new DraftSynergyLinks(historyToolTip) { Dock = DockStyle.Fill, Margin = Padding.Empty };
        historyToolTip.SetToolTip(draftSynergies, "Allied champion pairs in scrims. Hover a line for the record.");
        board.Controls.Add(draftSynergies, 0, 1);
        board.SetRowSpan(draftSynergies, 5);

        foreach (string role in LaneMatchups.Roles)
        {
            var ally = BuildDraftCard(role, false, out var allyCard);
            var enemy = BuildDraftCard(role, true, out var enemyCard);
            var center = new TableLayoutPanel
            { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Margin = new Padding(6, 2, 6, 6) };
            center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int weight in new[] { 26, 24, 3, 23, 24 }) center.RowStyles.Add(new RowStyle(SizeType.Percent, weight));
            Label Centered(string text, bool title = false)
            {
                var label = AnalysisLabel(text, title);
                label.TextAlign = ContentAlignment.MiddleCenter;
                label.AutoEllipsis = true;
                label.Margin = Padding.Empty;
                return label;
            }
            var matchup = Centered("");
            var scrim = Centered("");
            var line = new Panel { Dock = DockStyle.Fill, Margin = new Padding(5, 0, 5, 0), BackColor = AppTheme.Border };
            var link = new LinkLabel
            {
                Text = "OP.GG ↗", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
                Margin = Padding.Empty, LinkColor = AppTheme.Accent, ActiveLinkColor = AppTheme.Text,
                DisabledLinkColor = AppTheme.Muted, AccessibleName = $"{role} matchup on OP.GG"
            };
            var slot = new DraftSlot(role, ally, enemy, matchup, line, scrim, link);
            slots.Add(slot);
            link.LinkClicked += (_, _) => OpenStats(OpGg.Champion(ally.Pick.Text, role,
                enemy.Pick.Text.Length == 0 ? null : enemy.Pick.Text, "global"));
            ally.Player.SelectedIndexChanged += (_, _) => EvaluateDraft();
            enemy.Player.SelectedIndexChanged += (_, _) => EvaluateDraft();
            center.Controls.Add(Centered(role, true), 0, 0);
            center.Controls.Add(matchup, 0, 1);
            center.Controls.Add(line, 0, 2);
            center.Controls.Add(scrim, 0, 3);
            center.Controls.Add(link, 0, 4);
            board.Controls.Add(allyCard, 1, slots.Count);
            board.Controls.Add(center, 2, slots.Count);
            board.Controls.Add(enemyCard, 3, slots.Count);
        }
        BuildDraftBreakdown();
        board.Controls.Add(draftBreakdown, 0, 6);
        board.SetColumnSpan(draftBreakdown, 4);

        // A top-docked auto-sized table can grow wider than the viewport when
        // its text changes. Give each row a budget based on the actual combo
        // and label heights. Only the board scrolls, leaving the toolbar visible.
        void SizeRows()
        {
            int Px(int n) => ThemeDrawing.Px(board, n);
            var card = slots[0].Ally;
            if (board.IsDisposed || card.Player.Parent is not { } container) return;
            var size = DraftLayout.Measure(board.DeviceDpi, Math.Max(card.Player.Height, card.Player.PreferredHeight),
                card.Record.Font.Height, container.Padding.Vertical + container.Margin.Vertical, draftBreakdown.Visible);
            layout.RowStyles[0].Height = Px(46);
            toolbar.ColumnStyles[1].Width = toolbar.ColumnStyles[2].Width = Px(100);
            toolbar.ColumnStyles[3].Width = Px(104);
            toolbar.ColumnStyles[4].Width = Px(176);
            board.SuspendLayout();
            board.MinimumSize = new Size(size.MinWidth, 0);
            board.ColumnStyles[0].Width = Px(74);
            board.ColumnStyles[2].Width = Px(180);
            board.RowStyles[0].Height = size.Header;
            for (int i = 1; i <= 5; i++) board.RowStyles[i].Height = size.Lane;
            foreach (var c in slots.SelectMany(s => new[] { s.Ally, s.Enemy }))
                if (c.Player.Parent is TableLayoutPanel pane)
                {
                    pane.RowStyles[0].Height = size.Player;
                    pane.ColumnStyles[0].Width = Px(106);
                }
            board.RowStyles[6].Height = size.Report;
            board.Height = size.Height;
            board.ResumeLayout(true);
            draftScroll.AutoScrollMinSize = new Size(size.MinWidth, size.Height);
        }
        draftBreakdown.VisibleChanged += (_, _) => SizeRows();
        board.DpiChangedAfterParent += (_, _) => SizeRows();
        board.VisibleChanged += (_, _) => SizeRows();
        draftScroll.Controls.Add(board);
        layout.Controls.Add(draftScroll, 0, 1);
        page.Controls.Add(layout);
        SizeRows();
    }

    private DraftCard BuildDraftCard(string role, bool enemy, out Control control)
    {
        string side = enemy ? "enemy" : "allied";
        var pane = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(6),
            BackColor = AppTheme.Surface, Margin = new Padding(0, 0, 0, 6)
        };
        pane.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106));
        pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        for (int i = 0; i < 3; i++) pane.RowStyles.Add(new RowStyle(SizeType.Percent, 1));
        pane.Paint += (_, e) =>
        {
            int edge = ThemeDrawing.Px(pane, 3);
            using var ink = new SolidBrush(enemy ? AppTheme.Error : AppTheme.Accent);
            e.Graphics.FillRectangle(ink, enemy ? pane.Width-edge : 0,0,edge,pane.Height);
        };
        var pick = new DraftPickButton($"{role} {side} champion") { Margin = new Padding(0, 0, 8, 0) };
        pick.Click += (_, _) => ChooseDraftChampion(role, enemy);
        var player = AnalysisCombo($"{role} {side} player");
        player.Margin = Padding.Empty;
        var labels = Enumerable.Range(0, 3).Select(_ => AnalysisLabel("")).ToArray();
        pane.Controls.Add(pick, 0, 0);
        pane.SetRowSpan(pick, 4);
        pane.Controls.Add(player, 1, 0);
        for (int i = 0; i < labels.Length; i++)
        {
            labels[i].AutoEllipsis = true;
            labels[i].Margin = Padding.Empty;
            pane.Controls.Add(labels[i], 1, i + 1);
        }
        labels[0].ForeColor = AppTheme.Text;
        control = pane;
        return new(player, pick, labels[0], labels[1], labels[2]);
    }

    private void BuildDraftBreakdown()
    {
        draftBreakdown = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(12, 6, 12, 10),
            BackColor = AppTheme.Surface, Margin = new Padding(0, 4, 0, 0), Visible = false
        };
        draftBreakdown.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 42, 8, 28, 78, 78, 28, 28, 28 })
            draftBreakdown.RowStyles.Add(new RowStyle(SizeType.Percent, height));
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 2, Margin = Padding.Empty };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        draftResultTitle = AnalysisLabel("", true);
        draftResultTitle.AutoEllipsis = true;
        var details = WorkspaceButton("View evidence", 150);
        details.Click += (_, _) => { if (displayedEstimate != null) ShowDraftEvidence(displayedEstimate); };
        header.Controls.Add(draftResultTitle, 0, 0);
        header.Controls.Add(details, 1, 0);
        draftBreakdown.Controls.Add(header, 0, 0);
        draftOddsBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        foreach (var color in new[] { AppTheme.Accent, AppTheme.Error })
        {
            draftOddsBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            draftOddsBar.Controls.Add(new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = color }, draftOddsBar.Controls.Count, 0);
        }
        draftBreakdown.Controls.Add(draftOddsBar, 0, 1);
        draftCoverage = AnalysisLabel("");
        draftBreakdown.Controls.Add(draftCoverage, 0, 2);
        var tiles = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = Padding.Empty };
        for (int i = 0; i < 3; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 1));
        for (int i = 0; i < 2; i++) tiles.RowStyles.Add(new RowStyle(SizeType.Percent, 1));
        foreach (var (kind, label) in new[]
        {
            (DraftFactor.Matchups, "OP.GG matchups"), (DraftFactor.Composition, "Team composition"),
            (DraftFactor.Champions, "Champion strength"), (DraftFactor.SoloQueue, "Solo queue & comfort"),
            (DraftFactor.Scrims, "Allied scrims"), (DraftFactor.Synergies, "Scrim pairs & bot duos")
        })
        {
            int i = draftFactors.Count;
            var tile = new TeamStatTile { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 6, 3) };
            draftFactors.Add(kind, (label, tile));
            tiles.Controls.Add(tile, i % 3, i / 3);
        }
        draftBreakdown.Controls.Add(tiles, 0, 3);
        draftBreakdown.SetRowSpan(tiles, 2);
        draftRisk = AnalysisLabel("");
        draftStrength = AnalysisLabel("");
        foreach (var label in new[] { draftRisk, draftStrength, draftCoverage }) label.AutoEllipsis = true;
        draftBreakdown.Controls.Add(draftRisk, 0, 5);
        draftBreakdown.Controls.Add(draftStrength, 0, 6);
        draftOnly = AnalysisLabel("");
        draftOnly.AutoEllipsis = true;
        draftBreakdown.Controls.Add(draftOnly, 0, 7);
    }

    private static string Points(double effect) => (effect * 100).ToString("+0.0;-0.0;0.0") + " pp";

    private void ShowDraftBreakdown(DraftEstimate result)
    {
        double chance = result.Chance!.Value;
        string type = BoardPicks().Any(string.IsNullOrEmpty) ? "Partial draft" :
            result.Evidence.All(e => e.Group == DraftFactor.Composition) ? "Composition only" : "Estimated win odds";
        draftResultTitle.Text = $"{type}    ·    Ally {chance:P1}    /    Enemy {1 - chance:P1}" +
            (pinnedDraft == null ? "" : $"    ·    Pinned {pinnedDraft.Estimate.Chance:P1}");
        draftCoverage.Text = result.Coverage;
        draftOnly.Text = result.DraftOnly is double isolated
            ? $"Draft only    ·    Ally {isolated:P1}   /   Enemy {1 - isolated:P1}" +
                (pinnedDraft?.Estimate.DraftOnly is double before ? $"    ·    {Points(isolated - before)} vs pin" : "") +
                "    ·    Excludes players and scrims"
            : "Draft only needs ten picks and available champion or composition data.";
        historyToolTip.SetToolTip(draftOnly, draftOnly.Text + "\nUses role win rates, matchups, bot duos and team composition where available.");
        draftOddsBar.ColumnStyles[0].Width = (float)(100 * chance);
        draftOddsBar.ColumnStyles[1].Width = (float)(100 * (1 - chance));
        foreach (var (factor, (label, tile)) in draftFactors)
        {
            var entries = result.Evidence.Where(e => e.Group == factor).OrderByDescending(e => Math.Abs(e.Effect)).ToArray();
            double effect = entries.Sum(e => e.Effect);
            Color color = effect > 0 ? AppTheme.Success : effect < 0 ? AppTheme.Error : AppTheme.Accent;
            string help = entries.Length == 0 ? factor == DraftFactor.Composition ?
                "Both lineups need five recognized champions." : "No matching sample." :
                string.Join("\n", entries.Take(4).Select(e => $"{e.Factor}   {Points(e.Effect)}"));
            tile.SetMetric(label, entries.Length == 0 ? "—" : Points(effect),
                entries.Length == 0 ? "" : $"{entries.Length} inputs", color, help);
            historyToolTip.SetToolTip(tile, help);
        }
        void Driver(Label line, bool gain)
        {
            var top = result.Evidence.Where(e => gain ? e.Effect >= .0005 : e.Effect <= -.0005).MaxBy(e => Math.Abs(e.Effect));
            line.ForeColor = top == null ? AppTheme.Muted : gain ? AppTheme.Success : AppTheme.Error;
            line.Text = (gain ? "Biggest edge" : "Biggest risk") + "   ·   " +
                (top == null ? "None measured" : $"{top.Factor}   {Points(top.Effect)}   ·   {top.Sample}");
            historyToolTip.SetToolTip(line, line.Text);
        }
        Driver(draftRisk, false);
        Driver(draftStrength, true);
        draftBreakdown.Visible = true;
    }

    private void ShowDraftEvidence(DraftEstimate estimate)
    {
        using var dialog = new Form
        {
            Text = "Win odds · Evidence", StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96), ClientSize = new Size(970, 560),
            MinimumSize = new Size(600, 370), BackColor = AppTheme.Background, ForeColor = AppTheme.Text, Font = Font
        };
        var view = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Padding = new Padding(12) };
        view.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 34, 28, 28 }) view.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        view.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        view.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        dialog.Controls.Add(view);
        var lines = new[] { estimate.Coverage, "Ally   ·   " + (estimate.AllyShape?.Overview ?? "Incomplete lineup or unclassified pick"),
            "Enemy   ·   " + (estimate.EnemyShape?.Overview ?? "Incomplete lineup or unclassified pick") };
        for (int i = 0; i < lines.Length; i++)
        {
            var line = AnalysisLabel(lines[i], i == 0);
            line.AutoEllipsis = true;
            view.Controls.Add(line, 0, i);
        }
        var grid = ScoutGrid("Win rate evidence", ("Source", 20), ("Input", 28), ("Record or reason", 40), ("Ally effect", 12));
        grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        foreach (var entry in estimate.Evidence.OrderByDescending(e => Math.Abs(e.Effect)))
        {
            int row = grid.Rows.Add(draftFactors[entry.Group].Label, entry.Factor, entry.Sample, Points(entry.Effect));
            grid.Rows[row].Cells[3].Style.ForeColor = entry.Effect < 0 ? AppTheme.Error : entry.Effect > 0 ? AppTheme.Success : AppTheme.Muted;
        }
        grid.ClearSelection();
        view.Controls.Add(grid, 0, 3);
        view.Controls.Add(AnalysisLabel("Start at 50% and add the effects in percentage points. Rounding can affect the sum. " +
            "Composition assumes typical builds. The estimates have not been calibrated against scrim outcomes."), 0, 4);
        AppTheme.Apply(dialog);
        dialog.ShowDialog(this);
    }
}
