using System.Drawing.Drawing2D;

namespace League_Data_Recorder;

internal sealed record DraftSynergyLink(int FirstLane, int SecondLane, DraftSynergy Pair)
{
    internal string Description => $"{Pair.First} + {Pair.Second} · {Pair.Record.Rate:P1} win · {Pair.Record.Games:N0} scrims";
}

internal sealed class DraftSynergyLinks : Control
{
    private readonly ToolTip tooltip;
    private DraftSynergyLink[] links = [];
    private int active = -1;

    internal DraftSynergyLinks(ToolTip tooltip)
    {
        this.tooltip = tooltip;
        SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = AppTheme.Background;
        AccessibleName = "Allied scrim synergy links";
        AccessibleDescription = "Use the arrow keys to review a connected champion pair.";
    }

    internal void SetLinks(DraftSynergyLink[] pairs)
    {
        if (links.SequenceEqual(pairs)) return;
        links = pairs;
        TabStop = links.Length > 0;
        SetActive(-1);
        Invalidate();
    }

    private Point[] PathFor(int index)
    {
        var link = links[index];
        int right = Width - 1;
        int fork = right - ThemeDrawing.Px(this, 10);
        int track = fork - (int)((fork - 5) * (index + 1d) / (links.Length + 1));
        int rowCenter(int lane) => (int)(Height * (lane + .27) / LaneMatchups.Roles.Length);
        int first = rowCenter(link.FirstLane), second = rowCenter(link.SecondLane);
        int offset = ThemeDrawing.Px(this, 2) * (index - links.Length / 2);
        return [new(right, first), new(fork, first + offset), new(track, first + offset),
            new(track, second + offset), new(fork, second + offset), new(right, second)];
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < links.Length; i++)
            if (i != active) DrawLink(e.Graphics, i, false);
        if (active >= 0) DrawLink(e.Graphics, active, true);
    }

    private void DrawLink(Graphics graphics, int index, bool selected)
    {
        double rate = links[index].Pair.Record.Rate;
        Color color = rate > .5 ? AppTheme.Success : rate < .5 ? AppTheme.Error : AppTheme.Accent;
        int width = ThemeDrawing.Px(this, selected ? 3 : 2);
        using var pen = new Pen(Color.FromArgb(selected ? 255 : active >= 0 ? 65 : 155, color), width)
        { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        Point[] points = PathFor(index);
        graphics.DrawLines(pen, points);
        if (!selected) return;

        string label = $"{rate:P0}";
        Size size = TextRenderer.MeasureText(label, Font);
        int labelX = Math.Clamp(points[2].X, 0, Math.Max(0, Width - size.Width));
        var bounds = new Rectangle(labelX, (points[2].Y + points[3].Y - size.Height) / 2, size.Width, size.Height);
        using var background = new SolidBrush(AppTheme.Raised);
        graphics.FillRectangle(background, bounds);
        TextRenderer.DrawText(graphics, label, Font, bounds, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int nearest = -1;
        float distance = ThemeDrawing.Px(this, 7);
        for (int i = 0; i < links.Length; i++)
        {
            var path = PathFor(i);
            for (int j = 1; j < path.Length; j++)
            {
                float next = Distance(e.Location, path[j - 1], path[j]);
                if (next >= distance) continue;
                nearest = i;
                distance = next;
            }
        }
        SetActive(nearest);
    }

    private static float Distance(Point point, Point start, Point end)
    {
        float dx = end.X - start.X, dy = end.Y - start.Y;
        float lengthSquared = dx * dx + dy * dy;
        float t = lengthSquared == 0 ? 0 : Math.Clamp(((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared, 0, 1);
        float x = point.X - start.X - dx * t, y = point.Y - start.Y - dy * t;
        return MathF.Sqrt(x * x + y * y);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!Focused) SetActive(-1);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (links.Length > 0 && active < 0) SetActive(0);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        SetActive(-1);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (links.Length > 0 && e.KeyCode is Keys.Up or Keys.Down)
        {
            SetActive((active + links.Length + (e.KeyCode == Keys.Down ? 1 : -1)) % links.Length);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    private void SetActive(int index)
    {
        if (active == index) return;
        active = index;
        string text = index >= 0 ? links[index].Description : "Use the arrow keys to review a connected champion pair.";
        if (Parent is not null) tooltip.SetToolTip(this, index >= 0 ? text : "");
        AccessibleDescription = text;
        if (Focused) AccessibilityNotifyClients(AccessibleEvents.DescriptionChange, -1);
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }
}
