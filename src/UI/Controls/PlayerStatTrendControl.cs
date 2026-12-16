using System.Drawing.Drawing2D;

namespace League_Data_Recorder;

internal sealed class PlayerStatTrendControl : UserControl
{
    private readonly ComboBox metric = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 175,
        AccessibleName = "Trend statistic" };
    private readonly ComboBox smoothing = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 155,
        AccessibleName = "Trend rolling average" };
    private readonly ComboBox range = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150,
        AccessibleName = "Number of recent games" };
    private readonly Label coverage = new() { Dock = DockStyle.Fill, AutoEllipsis = true, ForeColor = AppTheme.Muted,
        TextAlign = ContentAlignment.MiddleLeft };
    private readonly TrendPlot plot = new() { Dock = DockStyle.Fill };
    private AnalysisPlayerGame[] players = [];

    internal PlayerStatTrendControl()
    {
        Dock = DockStyle.Fill;
        BackColor = AppTheme.Surface;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(6) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty, AutoScroll = true };
        metric.Items.AddRange(PlayerStatTrends.Metrics.Select(m => m.Label).Cast<object>().ToArray());
        smoothing.Items.AddRange(["Per game", "5-game average", "10-game average", "25-game average", "100-game average"]);
        range.Items.AddRange(["Last 5 games", "Last 10 games", "Last 25 games", "Last 100 games", "All games"]);
        void Field(string title, ComboBox input)
        {
            filters.Controls.Add(new Label { AutoSize = true, Text = title, ForeColor = AppTheme.Muted, Margin = new Padding(6,8,2,0) });
            input.Margin = new Padding(4,2,8,0);
            filters.Controls.Add(input);
        }
        Field("Metric",metric);
        Field("Games",range);
        Field("Trend",smoothing);
        layout.Controls.Add(filters, 0, 0);
        layout.Controls.Add(plot, 0, 1);
        layout.Controls.Add(coverage, 0, 2);
        Controls.Add(layout);
        metric.SelectedIndex = 0;
        smoothing.SelectedIndex = 1;
        range.SelectedIndex = 2;
        range.SelectedIndexChanged += (_, _) => RefreshTrend();
        metric.SelectedIndexChanged += (_, _) => RefreshTrend();
        smoothing.SelectedIndexChanged += (_, _) => RefreshTrend();
    }

    internal void SetPlayers(IEnumerable<AnalysisPlayerGame> source)
    {
        players = source.ToArray();
        RefreshTrend();
    }

    private void RefreshTrend()
    {
        var selected = PlayerStatTrends.Metrics[Math.Max(0, metric.SelectedIndex)];
        int window = new[] { 1, 5, 10, 25, 100 }[Math.Max(0, smoothing.SelectedIndex)];
        int? lastGames = new int?[] { 5, 10, 25, 100, null }[Math.Max(0, range.SelectedIndex)];
        var points = PlayerStatTrends.Build(players, selected, window, lastGames);
        plot.SetSeries(points, selected);
        int available = points.Count(p => p.Value.HasValue);
        coverage.Text = $"{available}/{points.Count} games measured    ·    " +
            (window == 1 ? "Per-game results" : $"Dots show each game. The line shows the {window}-game rolling average.") +
            (selected.Key == "kda" ? " · Deathless games use kills + assists." : "");
    }

    private sealed class TrendPlot : Control
    {
        private IReadOnlyList<StatTrendPoint> points = [];
        private StatTrendMetric metric = PlayerStatTrends.Metrics[0];
        private int hovered = -1;
        private readonly ToolTip tip = new();
        private RectangleF area;

        internal TrendPlot()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = AppTheme.Surface;
            ForeColor = AppTheme.Text;
            TabStop = true;
            AccessibleName = "Player statistic history. Use left and right arrows to inspect games.";
        }

        internal void SetSeries(IReadOnlyList<StatTrendPoint> source, StatTrendMetric selected)
        {
            points = source;
            metric = selected;
            hovered = -1;
            tip.SetToolTip(this, "");
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = DeviceDpi / 96f;
            area = PlayerStatTrends.PlotArea(Width, Height, DeviceDpi);
            var values = points.SelectMany(p => new[] { p.Value, p.Average }).Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            if (points.Count == 0 || values.Length == 0)
            {
                TextRenderer.DrawText(g, points.Count == 0 ? "No games match this player and these filters." : "No measured values for this statistic.",
                    Font, ClientRectangle, AppTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            double min = Math.Min(0, values.Min()), max = Math.Max(1, values.Max() * 1.1);
            if (metric.Percent) { min = 0; max = 1; }
            float Y(double value) => area.Bottom - (float)((value - min) / (max - min)) * area.Height;
            using var grid = new Pen(AppTheme.Border);
            using var raw = new SolidBrush(Color.FromArgb(205, AppTheme.Highlight));
            using var line = new Pen(AppTheme.Accent, 2 * scale);
            using var highlight = new SolidBrush(AppTheme.Accent);
            for (int i = 0; i <= 4; i++)
            {
                double v = min + (max - min) * i / 4;
                float y = Y(v);
                g.DrawLine(grid, area.Left, y, area.Right, y);
                TextRenderer.DrawText(g, Format(v), Font, new Rectangle(0, (int)y - Font.Height / 2, (int)area.Left - 8, Font.Height),
                    AppTheme.Muted, TextFormatFlags.Right | TextFormatFlags.NoPadding);
            }
            PointF? previous = null;
            for (int i = 0; i < points.Count; i++)
            {
                float x = X(i);
                if (points[i].Average is double average)
                {
                    var next = new PointF(x, Y(average));
                    if (previous.HasValue) g.DrawLine(line, previous.Value, next);
                    else g.FillEllipse(highlight, x - 2 * scale, next.Y - 2 * scale, 4 * scale, 4 * scale);
                    previous = next;
                }
                else previous = null;
                if (points[i].Value is double value)
                    g.FillEllipse(raw, x - 3 * scale, Y(value) - 3 * scale, 6 * scale, 6 * scale);
            }
            int ticks = Math.Min(points.Count, Math.Max(1, (int)(area.Width / (110 * scale))));
            for (int tick = 0; tick < ticks; tick++)
            {
                int i = ticks == 1 ? 0 : (int)Math.Round((points.Count - 1d) * tick / (ticks - 1));
                string label = points[i].Player.Game.PlayedAt?.ToString("MMM d") ?? $"Game {i + 1}";
                TextRenderer.DrawText(g, label, Font, new Rectangle(Math.Clamp((int)X(i) - 42, 0, Math.Max(0, Width - 84)), (int)area.Bottom + 8, 84, Font.Height),
                    AppTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
            if (hovered >= 0 && hovered < points.Count)
            {
                using var focus = new Pen(AppTheme.Muted) { DashStyle = DashStyle.Dash };
                g.DrawLine(focus, X(hovered), area.Top, X(hovered), area.Bottom);
            }
        }

        private float X(int i) => points.Count <= 1 ? area.Left + area.Width / 2 : area.Left + area.Width * i / (points.Count - 1);
        private string Format(double? value) => value.HasValue ? value.Value.ToString(metric.Percent ? "P1" : "0.##") : "—";

        private void SelectPoint(int index)
        {
            if (hovered == index) return;
            hovered = index;
            if (index < 0 || index >= points.Count) { tip.Hide(this); tip.SetToolTip(this, ""); Invalidate(); return; }
            var p = points[index];
            string description = $"Game {index + 1} · {p.Player.Game.PlayedAt:g}\n{p.Player.Champion} · Game {p.Player.Game.GameId}" +
                $" · Patch {p.Player.Game.Patch?.Label ?? "unknown"}\n{metric.Label}: {Format(p.Value)}\nRolling average: {Format(p.Average)} ({p.Samples} measured games)";
            tip.SetToolTip(this, description);
            AccessibleDescription = description;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SelectPoint(points.Count == 0 || !area.Contains(e.Location) ? -1 : points.Count == 1 ? 0 :
                Math.Clamp((int)Math.Round((e.X - area.Left) / area.Width * (points.Count - 1)), 0, points.Count - 1));
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SelectPoint(-1); }
        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (points.Count == 0 || e.KeyCode is not (Keys.Left or Keys.Right)) return;
            SelectPoint(Math.Clamp(hovered + (e.KeyCode == Keys.Right ? 1 : -1), 0, points.Count - 1));
            if (hovered >= 0) tip.Show(AccessibleDescription, this, (int)X(hovered), 8, 6000);
            e.Handled = true;
        }
        protected override void Dispose(bool disposing) { if (disposing) tip.Dispose(); base.Dispose(disposing); }
    }
}
