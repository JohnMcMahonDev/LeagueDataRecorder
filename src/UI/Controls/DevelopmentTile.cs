using System.Drawing.Drawing2D;

namespace League_Data_Recorder;

internal sealed class DevelopmentTile : Control
{
    private readonly DevelopmentTrend trend;
    private readonly DevelopmentTarget? goal;
    private readonly bool showChart, catalog;
    private readonly CoachingCard? card;
    private readonly DevelopmentPattern? pattern;
    private readonly DarkButton edit;
    private readonly DarkButton? example;
    private readonly Font body = new("Segoe UI", 9.5F);
    private readonly Font heading = new("Segoe UI Semibold", 11F);
    private readonly Font valueFont = new("Segoe UI", 15F, FontStyle.Bold);
    private readonly ToolTip tip = new() { AutoPopDelay = 15000 };
    private readonly string detail;
    private readonly double[] rolling;
    private Rectangle graph;
    private int hover = -1;
    private Rectangle priorityArea;

    internal DevelopmentTile(DevelopmentTrend trend, DevelopmentTarget? target, bool showChart, bool catalog,
        Action editTarget, bool canSave, DevelopmentPattern? pattern = null, Action? play = null, string? exampleHint = null, bool exact = true)
    {
        this.trend = trend;
        this.pattern = pattern;
        this.showChart = showChart;
        this.catalog = catalog;
        goal = target;
        card = pattern == null ? trend.Card : null;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Dock = DockStyle.None;
        BackColor = AppTheme.Surface;
        Font = body;
        string action = pattern != null ? "Track stat…" : target == null ? "Set target" : "Edit target";
        edit = new DarkButton { Text = action, AccessibleName = action + " for " + (pattern?.Title ?? trend.Metric.Name), Enabled = canSave };
        edit.Click += (_, _) => editTarget();
        Controls.Add(edit);
        if (play != null)
        {
            example = new DarkButton { Text = exact ? "Play example" : "View game", AccessibleName = exampleHint };
            tip.SetToolTip(example, exampleHint);
            example.Click += (_, _) => play();
            Controls.Add(example);
        }
        rolling = showChart ? Enumerable.Range(1, trend.Points.Length).Select(i => trend.Rolling(i).Value!.Value).ToArray() : [];
        detail = pattern?.Detail ?? $"{trend.Metric.Name}   ·   {trend.Metric.Print(trend.Current.Value)}\n{trend.Sample}   ·   {trend.Period}\n" +
            trend.Metric.Criteria() + (card == null ? "" : "\n" + card.Cue.Description) +
            (target == null ? "" : "\nTarget " + target.Label(trend.Metric)) +
            (showChart ? "\nHover over the chart for each game and its rolling average." : "");
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = Title + ", " + Status;
        AccessibleDescription = detail;
        AppTheme.StyleToolTip(tip);
        tip.SetToolTip(this, detail);
    }

    private string Title => pattern?.Title ?? (showChart || catalog ? trend.Metric.Name : card!.Cue.Title);
    private string Status => showChart ? trend.Current.Value is not double current ? "No data" :
        goal!.Met(current) ? "On target" : "Off target" :
        (pattern?.Kind ?? card?.Kind) switch
        {
            CardKind.High => "High priority", CardKind.Medium => "Medium priority", CardKind.Strength => "Strength",
            _ when pattern != null => pattern.Count == 0 ? "No data" : "No match",
            _ => trend.Current.Value == null ? "No data" : "Tracking"
        };
    // Use a deeper yellow for text against the ivory surface.
    private static Color Yellow => AppTheme.Light ? Color.FromArgb(126, 94, 0) : Color.FromArgb(255, 222, 82);
    private Color Accent => Status switch
    {
        "High priority" or "Off target" => AppTheme.Error,
        "Strength" or "On target" => AppTheme.Success,
        "Medium priority" => Yellow,
        _ => AppTheme.Muted
    };

    private int Px(int n) => ThemeDrawing.Px(this, n);

    // Measure and paint with the same fonts, wrap flags and available width.
    // Keep a separate rectangle for the action even when the chart stacks.
    private readonly List<(string Text, Font Font, Color Color, Rectangle Bounds)> lines = [];
    private const TextFormatFlags Wrap = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
    internal int Arrange(int width)
    {
        lines.Clear();
        graph = Rectangle.Empty;
        int pad = Px(14), gap = Px(5);
        int buttonWidth = Math.Max(Px(108), TextRenderer.MeasureText(edit.Text, edit.Font).Width + Px(22));
        if (example != null) buttonWidth = Math.Max(buttonWidth, Px(132));
        int buttonHeight = Math.Max(Px(34), edit.Font.Height + Px(12));
        string value = pattern == null ? trend.Metric.Print(trend.Current.Value) : DevelopmentTrend.Games(pattern.Count);
        int side = Math.Max(Px(133), Math.Max(TextRenderer.MeasureText(Status, Font).Width,
            TextRenderer.MeasureText(value, valueFont).Width) + gap);
        bool stacked = width < side + buttonWidth + Px(460);
        int start = stacked ? pad : pad + side + pad;
        int bodyWidth = Math.Max(Px(100), width - start - pad - (stacked ? 0 : pad + buttonWidth));
        int y = pad;
        void Line(string text, Font font, Color color, int x, int space)
        {
            var size = TextRenderer.MeasureText(text, font, new Size(space, int.MaxValue), Wrap);
            int height = Math.Max(font.Height, size.Height) + Px(1);
            lines.Add((text, font, color, new Rectangle(x, y, space, height)));
            y += height + gap;
        }
        Line(Status, Font, Accent, pad, side);
        Line(value, valueFont, Accent, pad, side);
        if (pattern != null) Line("Multi-stat trend", Font, AppTheme.Muted, pad, side);
        int leftEnd = Math.Max(y - gap, pad + buttonHeight);
        int actionHeight = example == null ? buttonHeight : 2 * buttonHeight + gap;
        if (stacked) leftEnd = Math.Max(leftEnd, pad + actionHeight);
        y = stacked ? leftEnd + pad : pad;
        Line(Title, heading, AppTheme.Text, start, bodyWidth);
        if (pattern != null)
        {
            if (pattern.Kind.HasValue) Line(pattern.Description, Font, AppTheme.Text, start, bodyWidth);
            if (catalog) Line(pattern.Criteria, Font, AppTheme.Muted, start, bodyWidth);
            // Each reading keeps its own unit and denominator. Stack the
            // readings at narrow widths instead of clipping their labels.
            int count = pattern.Evidence.Length;
            bool columns = bodyWidth >= count * Px(186) + (count - 1) * pad;
            int cell = columns ? (bodyWidth - (count - 1) * pad) / count : bodyWidth;
            int first = y + gap, bottom = first;
            for (int i = 0; i < count; i++)
            {
                var item = pattern.Evidence[i];
                int x = columns ? start + i * (cell + pad) : start;
                y = columns ? first : bottom;
                Color ink = item.Matches ? Accent : AppTheme.Muted;
                Line((item.Matches ? "✓  " : "") + item.Test.Label, Font, AppTheme.Text, x, cell);
                Line(item.Value + "   ·   " + item.Cutoff, heading, ink, x, cell);
                Line(item.Sample, Font, AppTheme.Muted, x, cell);
                bottom = Math.Max(bottom, y + gap);
            }
            y = bottom;
        }
        else if (showChart)
        {
            bool inline = bodyWidth >= Px(580);
            int chartWidth = inline ? Math.Min(bodyWidth / 2, Px(520)) : bodyWidth;
            int textWidth = inline ? bodyWidth - chartWidth - pad : bodyWidth;
            int chartY = y;
            var metric = trend.Metric;
            Line("Target " + goal!.Label(metric), heading, AppTheme.Accent, start, textWidth);
            Line(trend.Sample, Font, AppTheme.Text, start, textWidth);
            if (trend.Previous.Value is double previous && trend.Current.Value is double now)
            {
                Line($"Previous {DevelopmentTrend.Games(trend.PreviousCount)}   {metric.Print(previous)}", Font, AppTheme.Muted, start, textWidth);
                Line("Change   " + metric.Change(now - previous), Font, AppTheme.Muted, start, textWidth);
            }
            else Line("No earlier games", Font, AppTheme.Muted, start, textWidth);
            if (rolling.Length > 0)
            {
                graph = new Rectangle(start + bodyWidth - chartWidth, (inline ? chartY : y + gap) + gap, chartWidth, Px(72));
                y = Math.Max(y, graph.Bottom + Font.Height + 3 * gap);
            }
        }
        else if (catalog)
        {
            Line(trend.Sample + "   ·   " + trend.Period, Font, AppTheme.Muted, start, bodyWidth);
            Line(trend.Metric.Criteria(), Font, card?.Kind == CardKind.Medium ? Yellow : AppTheme.Accent, start, bodyWidth);
        }
        else
        {
            var metric = trend.Metric;
            Line(card!.Cue.Description, Font, AppTheme.Text, start, bodyWidth);
            Line(metric.Name + "   ·   " + trend.Sample, Font, AppTheme.Muted, start, bodyWidth);
            bool above = card!.Kind == CardKind.Strength ? metric.Higher : !metric.Higher;
            double cutoff = card.Kind == CardKind.High ? card.Cue.HighPriority!.Value : card.Cue.Threshold;
            Line("Cutoff " + (above ? "≥ " : "≤ ") + metric.Print(cutoff) + "   ·   " + trend.Comparison +
                (goal == null ? "" : "   ·   Target " + goal.Label(metric)), Font, Accent, start, bodyWidth);
        }
        int height = Math.Max(pad + actionHeight, Math.Max(leftEnd, y - gap)) + pad;
        priorityArea = new Rectangle(0,0, stacked ? width : start - pad/2, stacked ? leftEnd+gap : height);
        int actionY = stacked ? pad : (height - actionHeight) / 2;
        example?.SetBounds(width - pad - buttonWidth, actionY, buttonWidth, buttonHeight);
        edit.SetBounds(width - pad - buttonWidth, actionY + actionHeight - buttonHeight, buttonWidth, buttonHeight);
        Invalidate();
        return height;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(AppTheme.Surface);
        using var tint = new SolidBrush(AppTheme.Blend(AppTheme.Surface,Accent,8));
        g.FillRectangle(tint,priorityArea);
        using var stripe = new SolidBrush(Status == "Medium priority" ? Color.FromArgb(255, 214, 46) : Accent);
        g.FillRectangle(stripe, 0, 0, Px(4), Height);
        foreach (var line in lines)
            TextRenderer.DrawText(g, line.Text, line.Font, line.Bounds, line.Color, Wrap);
        if (!graph.IsEmpty) DrawChart(g, graph);
    }

    private void DrawChart(Graphics g, Rectangle plot)
    {
        if (rolling.Length == 0 || plot.Width < 8) return;
        double min = Math.Min(rolling.Min(), goal!.Value), max = Math.Max(rolling.Max(), goal.Value);
        double range = Math.Max(.001, max - min);
        min -= range * .12;
        max += range * .12;
        float Y(double v) => plot.Bottom - (float)((v - min) / (max - min)) * plot.Height;
        float X(int i) => rolling.Length == 1 ? plot.Left + plot.Width * .5f : plot.Left + i * (float)plot.Width / (rolling.Length - 1);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var dash = new Pen(AppTheme.Muted, Px(1)) { DashStyle = DashStyle.Dash };
        using var pen = new Pen(AppTheme.Accent, Px(2)) { LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(AppTheme.Accent);
        g.DrawLine(dash, plot.Left, Y(goal.Value), plot.Right, Y(goal.Value));
        var points = rolling.Select((v, i) => new PointF(X(i), Y(v))).ToArray();
        if (points.Length > 1) g.DrawLines(pen, points);
        int active = hover >= 0 ? hover : points.Length - 1;
        var point = points[active];
        int r = Px(4);
        g.FillEllipse(brush, point.X - r, point.Y - r, r * 2, r * 2);
        var dates = new Rectangle(plot.Left, plot.Bottom + Px(4), plot.Width, Font.Height + Px(4));
        string Date(int i) => trend.Points[i].Game.PlayedAt?.ToString("MMM d") ?? "Undated";
        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(g, Date(0), Font, dates, AppTheme.Muted, flags);
        if (points.Length > 1) TextRenderer.DrawText(g, Date(points.Length - 1), Font, dates, AppTheme.Muted, flags | TextFormatFlags.Right);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!showChart) return;
        int index = graph.Contains(e.Location) && rolling.Length > 0
            ? (int)Math.Round((double)(e.X - graph.Left) / graph.Width * (rolling.Length - 1)) : -1;
        HoverPoint(index);
    }
    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        HoverPoint(-1);
    }

    private void HoverPoint(int index)
    {
        if (hover == index) return;
        hover = index;
        string message = detail;
        if (hover >= 0)
        {
            var entry = trend.Points[index];
            message = $"{entry.Game.PlayedAt:g}   ·   vs {entry.Game.OpponentName}   ·   {entry.Game.GameId}\n" +
                $"This game   {trend.Metric.Print(entry.Amount.Value)}\n" +
                $"Last {Math.Min(index + 1, DevelopmentTrend.Window)} games   {trend.Metric.Print(rolling[index])}";
        }
        tip.SetToolTip(this, message);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { body.Dispose(); heading.Dispose(); valueFont.Dispose(); tip.Dispose(); }
        base.Dispose(disposing);
    }
}

// A single top-docked child gives the outer scroll panel the actual content
// height. The selector bars stay above it even when there are dozens of cards.
internal sealed class DevelopmentList : Panel
{
    private bool arranging;

    internal DevelopmentList() => DoubleBuffered = true;
    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (arranging || ClientSize.Width < 1 || Parent == null || IsDisposed || Disposing) return;
        arranging = true;
        try
        {
            int gap = ThemeDrawing.Px(this, AppTheme.Compact ? 8 : 14), top = gap / 2;
            int width = Math.Max(1, ClientSize.Width - gap);
            bool folded = false;
            foreach (Control child in Controls)
            {
                if (child is PriorityHeading section) folded = section.Folded;
                if (child is DevelopmentTile)
                {
                    child.Visible = !folded;
                    if (folded) continue;
                }
                int height = child is PriorityHeading ? ThemeDrawing.Px(this, 38) :
                    child is DevelopmentTile tile ? tile.Arrange(width) : ThemeDrawing.Px(this, 108);
                child.SetBounds(0, top, width, height);
                top += height + gap;
            }
            if (Height != top) Height = top;
        }
        finally { arranging = false; }
    }
    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        PerformLayout();
    }
}

internal sealed class PriorityHeading : Button
{
    private readonly string title;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Folded { get; private set; }
    internal PriorityHeading(CardKind kind, int count, bool folded)
    {
        title = (kind switch { CardKind.High => "High priority", CardKind.Medium => "Medium priority", _ => "Strengths" }) +
            $"    {count}";
        TextAlign = ContentAlignment.MiddleLeft;
        Font = new Font("Segoe UI Semibold", 11);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        BackColor = AppTheme.Background;
        ForeColor = kind switch
        {
            CardKind.Medium => AppTheme.Light ? Color.FromArgb(126,94,0) : Color.FromArgb(255,222,82),
            CardKind.High => AppTheme.Error, _ => AppTheme.Success
        };
        SetFolded(folded);
    }
    internal void SetFolded(bool folded)
    {
        Folded = folded;
        Text = (folded ? "▸    " : "▾    ") + title;
        AccessibleName = (folded ? "Expand " : "Collapse ") + title;
    }
}
