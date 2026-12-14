namespace League_Data_Recorder;

public partial class Form1
{
    private readonly List<TeamStatTile> teamTiles = [];

    private void BuildTeamDashboard(TabPage page)
    {
        var scroll = new DarkSurface { AutoScroll = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        var board = new TableLayoutPanel
        {
            Dock = DockStyle.Top, ColumnCount = 4, RowCount = 7, Height = 586,
            MinimumSize = new Size(760, 0), Margin = Padding.Empty, Padding = new Padding(0, 0, 0, 6)
        };
        for (int i = 0; i < 4; i++) board.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        foreach (int h in new[] { 30, 78, 30, 78, 78, 40, 246 })
            board.RowStyles.Add(new RowStyle(SizeType.Absolute, h));

        void Heading(string text, int row)
        {
            var label = AnalysisLabel(text, true);
            label.Margin = new Padding(5, 0, 0, 0);
            board.Controls.Add(label, 0, row);
            board.SetColumnSpan(label, 4);
        }
        Heading("Win rate by gold difference at 15:00", 0);
        Heading("Fights, objectives and towers", 2);
        foreach (int row in new[] { 1, 3, 4 })
        for (int col = 0; col < 4; col++)
        {
            var tile = new TeamStatTile { Dock = DockStyle.Fill, Margin = new Padding(4, 3, 4, 3) };
            teamTiles.Add(tile);
            board.Controls.Add(tile, col, row);
        }
        Heading("Objective results and preparation", 5);
        analysisObjectivesGrid = AnalysisGrid("Objective results and preparation");
        analysisObjectivesGrid.SizeChanged += (_, _) => SizeObjectiveColumns();
        analysisObjectivesGrid.Margin = new Padding(4, 0, 4, 0);
        analysisObjectivesGrid.RowTemplate.Height = 31;
        board.Controls.Add(analysisObjectivesGrid, 0, 6);
        board.SetColumnSpan(analysisObjectivesGrid, 4);
        scroll.Controls.Add(board);
        page.Controls.Add(scroll);
    }

    // Give the compact result grid stable widths even before its tab is visible.
    private void SizeObjectiveColumns()
    {
        var grid = analysisObjectivesGrid;
        if (grid.IsDisposed || grid.Columns.Count != 7) return;
        int[] widths = [112, 128, 78, 104, 104, 104, 104];
        int extra = Math.Max(0, grid.ClientSize.Width - ThemeDrawing.Px(grid, widths.Sum()) - 4);
        for (int i = 0; i < widths.Length; i++)
            grid.Columns[i].Width = ThemeDrawing.Px(grid, widths[i]) + extra / widths.Length;
    }

    private void UpdateTeamDashboard(List<TeamMetric> metrics)
    {
        for (int i = 0; i < teamTiles.Count; i++)
        {
            var tile = teamTiles[i];
            var metric = metrics[i];
            string title = metric.Name.Replace("Win rate · ", "").Replace(" at 15", "");
            title = char.ToUpperInvariant(title[0]) + title[1..];
            string sample = metric.Sample.Contains('/') ? metric.Sample : "n = " + metric.Sample;
            Color color = i < 2 ? AppTheme.Success : i < 4 ? AppTheme.Error : AppTheme.Accent;
            tile.SetMetric(title, metric.Value, sample, color, metric.Definition);
            historyToolTip.SetToolTip(tile, metric.Name + "\n" + metric.Definition);
        }
    }

    private sealed class TeamStatTile : Control
    {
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
            using var big = new Font("Segoe UI", 16, FontStyle.Bold);
            const TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            int w = Math.Max(1, Width - Px(20)), y = Height * 42 / 100;
            TextRenderer.DrawText(e.Graphics, title, Font, new Rectangle(Px(10), Px(3), w, y), AppTheme.Text, flags);
            int right = Math.Min(w / 2, TextRenderer.MeasureText(sample, Font).Width);
            TextRenderer.DrawText(e.Graphics, value, big, new Rectangle(Px(9), y, w-right, Height-y-Px(4)), accent, flags);
            TextRenderer.DrawText(e.Graphics, sample, Font, new Rectangle(Px(10)+w-right, y, right, Height-y-Px(4)), AppTheme.Muted, flags | TextFormatFlags.Right);
        }
    }
}
