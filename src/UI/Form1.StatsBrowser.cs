namespace League_Data_Recorder;

public partial class Form1
{
    private bool playerChart, championChart;
    private Action arrangeStats = null!;
    private Action<bool> showPlayerChart = null!, showChampionChart = null!;
    private readonly Dictionary<ComboBox, Action> revealTopic = new();

    private Control BuildTopics(ComboBox selector, (string Heading, string[] Topics)[] topics)
    {
        var list = new DarkSurface { Dock = DockStyle.Fill, BackColor = AppTheme.Surface, AutoScroll = true };
        var body = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 0, Margin = Padding.Empty,
            Padding = new Padding(0,0,0,8), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = AppTheme.Surface };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var buttons = new List<DarkButton>();
        void Row(Control c, int height)
        {
            int row = body.RowCount++;
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            body.Controls.Add(c,0,row);
        }
        foreach (var (heading, items) in topics)
        {
            var caption = AnalysisLabel(heading.ToUpperInvariant());
            caption.Margin = new Padding(12,8,0,0);
            caption.Font = new Font("Segoe UI Semibold", 8f);
            caption.ForeColor = AppTheme.Highlight;
            Row(caption, 32);
            foreach (var name in items)
            {
                var b = WorkspaceButton(name,160);
                b.SideTab = true;
                b.Dock = DockStyle.Fill;
                b.Margin = Padding.Empty;
                b.Font = new Font("Segoe UI",9.5f);
                b.Click += (_, _) => selector.SelectedItem = name;
                buttons.Add(b);
                Row(b, 32);
            }
        }
        list.Controls.Add(body);
        void SelectTopic()
        {
            foreach (var b in buttons)
            {
                b.NavigationSelected = b.Text == selector.Text;
                if (b.NavigationSelected && list.Visible && list.IsHandleCreated) list.ScrollControlIntoView(b);
            }
        }
        revealTopic[selector] = SelectTopic;
        selector.SelectedIndexChanged += (_, _) => SelectTopic();
        list.VisibleChanged += (_, _) => { if (list.Visible) SelectTopic(); };
        SelectTopic();
        return list;
    }

    private TableLayoutPanel HistoryPane(TabPage parent, Label label, DataGridView grid, PlayerStatTrendControl plot, bool champion)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 4, Margin = Padding.Empty };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,113));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,119));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,92));
        heading.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var back = WorkspaceButton(champion ? "Player" : "Players",105);
        back.Glyph = PageIcon.Back;
        back.Click += (_, _) =>
        {
            analysisWorkspace.SelectedTab = champion ? analysisChampionsPage : analysisPlayersPage;
            (champion ? analysisChampionsGrid : analysisPlayersGrid).Focus();
        };
        label.Margin = new Padding(0,0,6,9);
        var table = WorkspaceButton(champion ? "Matchups" : "Champions",111);
        var chart = WorkspaceButton("Trend",84);
        heading.Controls.Add(back,0,0);
        heading.Controls.Add(label,1,0);
        heading.Controls.Add(table,2,0);
        heading.Controls.Add(chart,3,0);
        layout.Controls.Add(heading,0,0);
        var surface = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        surface.Controls.AddRange([plot,grid]);
        layout.Controls.Add(surface,0,1);
        parent.Controls.Add(layout);
        void ShowChart(bool show)
        {
            if (champion) championChart = show;
            else playerChart = show;
            StyleSectionButton(table,!show);
            StyleSectionButton(chart,show);
            plot.Visible = show;
            grid.Visible = !show;
            arrangeStats();
        }
        if (champion) showChampionChart = ShowChart;
        else showPlayerChart = ShowChart;
        chart.Click += (_, _) => ShowChart(true);
        table.Click += (_, _) => ShowChart(false);
        ShowChart(false);
        return heading;
    }

    private static void PaintStatCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Handled || sender is not DataGridView grid || e.RowIndex < 0 || e.ColumnIndex < 0 || e.Graphics == null) return;
        var column = grid.Columns[e.ColumnIndex];
        bool bar = AppTheme.DataBars && column.DefaultCellStyle.Format == "P1" && e.Value is double;
        bool divide = column.Name is "Games" or "Taken WR" or "XpDiff10";
        bool active = grid.Focused && grid.CurrentCellAddress == new Point(e.ColumnIndex,e.RowIndex);
        if (!bar && !divide && !active) return;
        int Px(int n) => ThemeDrawing.Px(grid,n);
        e.Paint(e.ClipBounds, e.PaintParts);
        var g = e.Graphics;
        var bounds = e.CellBounds;
        var clip = g.Save();
        g.SetClip(Rectangle.Intersect(bounds,e.ClipBounds));
        if (bar && e.Value is double value && bounds.Width > Px(20))
        {
            var track = new Rectangle(bounds.X+Px(10),bounds.Bottom-Px(5),bounds.Width-Px(20),Px(2));
            using var rail = new SolidBrush(AppTheme.Border);
            g.FillRectangle(rail,track);
            bool wins = column.Name.EndsWith("WinRate") || column.Name.EndsWith(" WR");
            using var fill = new SolidBrush(wins && value != .5 ? value > .5 ? AppTheme.Success : AppTheme.Error : AppTheme.Accent);
            track.Width = StatBrowser.PercentPixels(value,track.Width);
            g.FillRectangle(fill,track);
        }
        if (divide)
        {
            using var rule = new Pen(AppTheme.Border);
            g.DrawLine(rule,bounds.Right-1,bounds.Top,bounds.Right-1,bounds.Bottom);
        }
        if (active)
        {
            using var outline = new Pen(AppTheme.Accent, Px(2)) { Alignment = System.Drawing.Drawing2D.PenAlignment.Inset };
            g.DrawRectangle(outline,bounds.X+1,bounds.Y+1,Math.Max(0,bounds.Width-3),Math.Max(0,bounds.Height-3));
        }
        g.Restore(clip);
        e.Handled = true;
    }

    private sealed record StatEntry(bool Team, string Group, string Name, string Key, string Definition)
    {
        public override string ToString() => $"{(Team ? "Team" : "Players")}   /   {Group}     ·     {Name}";
    }

    private IEnumerable<StatEntry> StatIndex()
    {
        foreach (var (group, columns) in AnalysisStatGroups)
        foreach (var key in columns)
        {
            var column = analysisPlayersGrid.Columns[key];
            string text = column?.HeaderText ?? key;
            string definition = column?.ToolTipText ?? "";
            if (definition.Length == 0) definition = key switch
            {
                "VisionPerMinute" => "Vision score per minute, averaged over games with a recorded value.",
                "GoldPerMinute" => "Gold earned per minute, averaged across eligible games.",
                "TakenPerMinute" => "Damage taken per minute, averaged across eligible games.",
                _ => $"Average {text.ToLowerInvariant()} per game with usable data."
            };
            yield return new(false,group,text,key,definition);
        }
        foreach (var m in TeamMetrics.Summarize(analysisFilteredGames))
            yield return new(true,m.Section,m.Name,m.Name,m.Group + Environment.NewLine + m.Definition);
        yield return new(true,"Gold by role","Gold share at 15 and game end","Share15","Each role’s share of the team’s total gold. Parentheses show sample sizes.");
        yield return new(true,"Gold by role","Team lead after an early role lead","Team15",PlayerMoments.Columns.Single(c => c.Key == "Team15").Help);
        foreach (string objective in ObjectiveCaptures.Names)
            yield return new(true,"Objectives",objective,"Objective","Captures, game record and win rate when your team or the opponent secured at least one. A ≥ indicates incomplete capture data.");
    }

    private void OpenStatIndex()
    {
        var all = StatIndex().ToArray();
        using var dialog = new Form
        {
            Text = "Find a stat", StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            AutoScaleDimensions = new SizeF(96,96), AutoScaleMode = AutoScaleMode.Dpi,
            MinimumSize = new Size(540,390), ClientSize = new Size(744,510),
            BackColor = AppTheme.Background, ForeColor = AppTheme.Text, Font = Font
        };
        var view = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16) };
        view.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach (int h in new[] { 40,28,0,109,40 })
            view.RowStyles.Add(h == 0 ? new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.Absolute,h));
        var query = new TextBox { Font = new Font("Segoe UI",12), Dock = DockStyle.Top, PlaceholderText = "Search by name or definition", AccessibleName = "Search stats" };
        var count = AnalysisLabel("");
        var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Segoe UI",11),
            ForeColor = AppTheme.Text, BackColor = AppTheme.Surface, AccessibleName = "Matching stats",
            BorderStyle = BorderStyle.None, HorizontalScrollbar = true };
        var definition = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, ReadOnly = true, Multiline = true,
            ScrollBars = ScrollBars.Vertical, AccessibleName = "Definition", Font = new Font("Segoe UI",10) };
        var go = WorkspaceButton("Go to stat",128,true);
        go.Anchor = AnchorStyles.Right;
        go.DialogResult = DialogResult.OK;
        dialog.AcceptButton = go;
        view.Controls.Add(query,0,0);
        view.Controls.Add(count,0,1);
        view.Controls.Add(list,0,2);
        view.Controls.Add(definition,0,3);
        view.Controls.Add(go,0,4);
        dialog.Controls.Add(view);
        void Read()
        {
            go.Enabled = list.SelectedItem is StatEntry;
            definition.Text = (list.SelectedItem as StatEntry)?.Definition ?? "Try another name, such as gold, kill participation or comms.";
        }
        void Filter()
        {
            var hits = all.Where(entry => StatBrowser.Matches($"{entry} {entry.Key} {entry.Definition} {StatBrowser.Alias(entry.Key)}",query.Text))
                .OrderByDescending(entry => entry.Name.StartsWith(query.Text,StringComparison.OrdinalIgnoreCase)).ToArray();
            list.BeginUpdate();
            list.Items.Clear();
            if (hits.Length != 0) list.Items.AddRange(hits);
            if (hits.Length > 0) list.SelectedIndex = 0;
            list.EndUpdate();
            count.Text = $"{hits.Length} matches    ·    Use arrow keys to explore, Enter to open";
            Read();
        }
        query.TextChanged += (_,_) => Filter();
        list.SelectedIndexChanged += (_,_) => Read();
        list.DoubleClick += (_,_) => go.PerformClick();
        dialog.KeyPreview = true;
        dialog.KeyDown += (_,e) =>
        {
            if (e.KeyCode == Keys.Escape) dialog.DialogResult = DialogResult.Cancel;
            else if (query.Focused && list.Items.Count > 0 && e.KeyCode is Keys.Up or Keys.Down)
                list.SelectedIndex = Math.Clamp(list.SelectedIndex+(e.KeyCode == Keys.Up ? -1 : 1),0,list.Items.Count-1);
            else return;
            e.SuppressKeyPress = true;
        };
        dialog.Shown += (_, _) =>
        {
            var area = Screen.FromControl(dialog).WorkingArea;
            dialog.Size = new Size(Math.Min(dialog.Width,area.Width),Math.Min(dialog.Height,area.Height));
            dialog.Location = new Point(Math.Clamp(dialog.Left,area.Left,Math.Max(area.Left,area.Right-dialog.Width)),
                Math.Clamp(dialog.Top,area.Top,Math.Max(area.Top,area.Bottom-dialog.Height)));
            query.Focus();
        };
        AppTheme.Apply(dialog);
        Filter();
        if (dialog.ShowDialog(this) != DialogResult.OK || list.SelectedItem is not StatEntry entry) return;
        var selector = entry.Team ? teamStatGroup : analysisStatGroup;
        analysisWorkspace.SelectedTab = entry.Team ? teamDashboardPage : analysisPlayersPage;
        selector.SelectedItem = entry.Group;
        if (entry.Group == "Ganks & roams") analysisVisitView.SelectedIndex = StatBrowser.Perspective(entry.Key);
        revealTopic[selector]();
        if (entry.Team && entry.Group is not ("Gold by role" or "Objectives"))
        {
            ShowTeamMetric(entry.Key);
            return;
        }
        var grid = !entry.Team ? analysisPlayersGrid : entry.Group == "Objectives" ? analysisObjectivesGrid : teamBreakdown;
        if (grid.Columns[entry.Key] is not { Visible: true } column || grid.Rows.Count == 0) return;
        var target = entry.Group == "Objectives" ? grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r =>
            r.Cells[0].Value as string == (entry.Name == "Dragon" ? "Dragons" : entry.Name)) : grid.CurrentRow;
        grid.CurrentCell = (target ?? grid.Rows[0]).Cells[column.Index];
        grid.Focus();
    }
}
