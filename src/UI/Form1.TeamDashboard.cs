using System.Data;

namespace League_Data_Recorder;

public partial class Form1
{
    private readonly ComboBox teamStatGroup = AnalysisCombo("Team breakdown", emphasized: true);
    private DarkTranscriptGrid teamBreakdown = null!;
    private TabPage teamDashboardPage = null!;
    private DarkSurface teamOverview = null!;
    private readonly List<TeamReading> readings = [];
    private readonly TableLayoutPanel teamReport = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
    private readonly Label readingHelp = AnalysisLabel("");
    private string activeReading = "";
    private bool teamPageDirty = true;

    private void BuildTeamDashboard(TabPage page)
    {
        teamDashboardPage = page;
        teamStatGroup.Items.AddRange(StatBrowser.TeamTopics.SelectMany(g => g.Topics).ToArray());
        teamStatGroup.SelectedIndex = 0;
        teamStatGroup.Margin = Padding.Empty;
        teamStatGroup.SelectedIndexChanged += (_, _) => { teamPageDirty = true; RenderTeamPage(); };
        teamBreakdown = AnalysisGrid("Gold by role");
        teamBreakdown.Visible = false;
        teamBreakdown.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        teamBreakdown.RowTemplate.Height = 54;
        page.Controls.Add(teamBreakdown);
        analysisObjectivesGrid = AnalysisGrid("Objective results");
        analysisObjectivesGrid.Visible = false;
        analysisObjectivesGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        analysisObjectivesGrid.SizeChanged += (_, _) => SizeObjectiveColumns();
        page.Controls.Add(analysisObjectivesGrid);

        teamOverview = new DarkSurface { AutoScroll = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        teamReport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        teamReport.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        teamReport.RowStyles.Add(new RowStyle(SizeType.Absolute,72));
        readingHelp.AutoEllipsis = true;
        readingHelp.Margin = new Padding(0,6,0,0);
        readingHelp.Padding = new Padding(12,0,12,0);
        readingHelp.BackColor = AppTheme.Surface;
        teamReport.Controls.Add(teamOverview,0,0);
        teamReport.Controls.Add(readingHelp,0,1);
        page.Controls.Add(teamReport);
    }

    private void ShowTeamMetric(string name)
    {
        var selected = readings.FirstOrDefault(r => r.Metric.Name == name) ?? readings.FirstOrDefault();
        if (selected == null) return;
        activeReading = selected.Metric.Name;
        foreach (var r in readings) r.Selected = r == selected;
        readingHelp.Text = activeReading + "    ·    " + selected.Metric.Definition;
        historyToolTip.SetToolTip(readingHelp,readingHelp.Text);
        if (teamOverview.Visible) teamOverview.ScrollControlIntoView(selected);
    }

    private void RenderTeamPage()
    {
        if (!teamPageDirty || analysisWorkspace.SelectedTab != teamDashboardPage || teamBreakdown == null) return;
        string section = teamStatGroup.Text;
        teamReport.Visible = section is not ("Gold by role" or "Objectives");
        teamBreakdown.Visible = section == "Gold by role";
        analysisObjectivesGrid.Visible = section == "Objectives";
        if (section == "Gold by role") RenderRoleGold();
        else if (section == "Objectives") RenderAnalysisObjectives();
        else
        {
            var groups = TeamMetrics.Summarize(analysisFilteredGames).Where(m => m.Section == section)
                .GroupBy(m => m.Group).ToArray();
            teamOverview.SuspendLayout();
            try
            {
                teamOverview.AutoScrollPosition = Point.Empty;
                foreach (var r in readings) historyToolTip.SetToolTip(r, null);
                readings.Clear();
                foreach (var old in teamOverview.Controls.Cast<Control>().ToArray()) old.Dispose();
                int Px(int n) => ThemeDrawing.Px(teamOverview,n);
                int head = Px(61), row = Px(AppTheme.Compact ? 56 : 68);
                var board = new TableLayoutPanel
                {
                    Dock = DockStyle.Top, ColumnCount = groups.Length, RowCount = 1, Margin = Padding.Empty,
                    Height = head + groups.Max(g => g.Count()) * row,
                    MinimumSize = new Size(Px(875),0)
                };
                board.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                for (int i=0; i<groups.Length; i++)
                {
                    board.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,1));
                    var group = groups[i];
                    var column = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = group.Count()+2,
                        BackColor = AppTheme.Surface, Margin = new Padding(0,0,i == groups.Length-1 ? 0 : Px(10),0) };
                    column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                    column.RowStyles.Add(new RowStyle(SizeType.Absolute,head));
                    var title = AnalysisLabel(group.Key,true);
                    title.AutoEllipsis = true;
                    title.Margin = Padding.Empty;
                    title.BackColor = AppTheme.Raised;
                    title.Padding = new Padding(Px(12),0,Px(10),0);
                    title.ForeColor = i == 1 ? AppTheme.Highlight : AppTheme.Accent;
                    column.Controls.Add(title,0,0);
                    int j=1;
                    foreach (var metric in group)
                    {
                        var reading = new TeamReading(metric);
                        reading.Click += (_, _) => ShowTeamMetric(metric.Name);
                        reading.GotFocus += (_, _) => ShowTeamMetric(metric.Name);
                        historyToolTip.SetToolTip(reading,metric.Name + "\n" + metric.Definition);
                        column.RowStyles.Add(new RowStyle(SizeType.Absolute,row));
                        column.Controls.Add(reading,0,j++);
                        readings.Add(reading);
                    }
                    column.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                    board.Controls.Add(column,i,0);
                }
                teamOverview.Controls.Add(board);
            }
            finally { teamOverview.ResumeLayout(true); }
            ShowTeamMetric(activeReading);
        }
        teamPageDirty = false;
    }

    private void RenderRoleGold()
    {
        var grid = teamBreakdown;
        var table = new DataTable();
        foreach (string name in new[] { "Role", "Share15", "ShareEnd", "Team15", "Qualified" }) table.Columns.Add(name);
        foreach (string role in LaneMatchups.Roles)
        {
            var values = GameAnalysis.RoleRow(analysisFilteredGames, role)?.Context;
            string Share(string key) => values?[key].Value is double fraction
                ? $"{fraction:P1}  ({values[key].Weight:N0})" : "—";
            table.Rows.Add(role, Share("Share15"), Share("ShareEnd"),
                values?["Team15"].Value?.ToString(PlayerMoments.Delta) ?? "—", (values?["Team15"].Weight ?? 0).ToString("N0"));
        }
        grid.SuspendLayout();
        try
        {
            grid.DataSource = table;
            string[] titles = ["Role", "Gold share at 15", "Final gold share",
                "Team gold lead at 15 when role led by 500+ at 10", "Qualifying games"];
            int[] widths = [130, 140, 140, 242, 130];
            foreach (DataGridViewColumn column in grid.Columns)
            {
                int i = column.Index;
                column.HeaderText = titles[i];
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
                ConfigureFillColumn(column, ThemeDrawing.Px(grid, widths[i]));
                var style = column.DefaultCellStyle;
                style.Alignment = i == 0 ? DataGridViewContentAlignment.MiddleLeft : DataGridViewContentAlignment.MiddleRight;
                column.HeaderCell.Style.Alignment = style.Alignment;
                if (i == 0) style.Padding = new Padding(ThemeDrawing.Px(grid, 37), 0, 0, 0);
                style.ForeColor = i == 3 ? AppTheme.Accent : i == 4 ? AppTheme.Muted : AppTheme.Text;
                if (i >= 3) column.ToolTipText = PlayerMoments.Columns.Single(c => c.Key == "Team15").Help;
            }
            grid.ClearSelection();
        }
        finally { grid.ResumeLayout(); }
    }

    private void SizeObjectiveColumns()
    {
        var grid = analysisObjectivesGrid;
        if (grid.IsDisposed || grid.Columns.Count != 7) return;
        int[] widths = [158, 80, 108, 112, 80, 108, 112];
        int extra = Math.Max(0, grid.ClientSize.Width - ThemeDrawing.Px(grid, widths.Sum()) - SystemInformation.VerticalScrollBarWidth - 4);
        for (int i = 0; i < widths.Length; i++)
            grid.Columns[i].Width = ThemeDrawing.Px(grid, widths[i]) + extra / widths.Length;
    }

    private sealed class TeamStatTile : Control
    {
        private readonly Font valueFont = new("Segoe UI", 16, FontStyle.Bold);
        protected override void Dispose(bool disposing)
        {
            if (disposing) valueFont.Dispose();
            base.Dispose(disposing);
        }
        private string title = "", value = "", sample = "";
        private Color accent;
        internal TeamStatTile()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            AccessibleRole = AccessibleRole.StaticText;
        }
        internal void SetMetric(string name, string text, string context, Color color, string definition)
        {
            title = name;
            value = text;
            sample = context;
            accent = value == "—" ? AppTheme.Muted : color;
            AccessibleName = string.Join(", ", new[] { title, value, sample }.Where(s => s.Length > 0));
            AccessibleDescription = definition;
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            int Px(int n) => ThemeDrawing.Px(this, n);
            e.Graphics.Clear(AppTheme.Raised);
            using var stripe = new SolidBrush(accent);
            e.Graphics.FillRectangle(stripe, 0, 0, Px(3), Height);

            const TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            int w = Math.Max(1, Width - Px(20)), y = Height * 42 / 100;
            TextRenderer.DrawText(e.Graphics, title, Font, new Rectangle(Px(10), Px(3), w, y), AppTheme.Text, flags);
            int right = Math.Min(w / 2, TextRenderer.MeasureText(sample, Font).Width);
            TextRenderer.DrawText(e.Graphics, value, valueFont, new Rectangle(Px(9), y, w-right, Height-y-Px(4)), accent, flags);
            TextRenderer.DrawText(e.Graphics, sample, Font, new Rectangle(Px(10)+w-right, y, right, Height-y-Px(4)), AppTheme.Muted, flags | TextFormatFlags.Right);
        }
    }
}
