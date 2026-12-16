using System.Drawing.Drawing2D;

namespace League_Data_Recorder;

internal enum PageIcon { None, Home, Games, Stats, Development, Draft, Settings, Players, Team, Compare, Search, Filters, Focus, Back }

internal static class RecorderArt
{
    internal static void Draw(Graphics g, PageIcon icon, Rectangle rect, Color ink)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(rect.X, rect.Y);
        g.ScaleTransform(rect.Width / 24f, rect.Height / 24f);
        using var pen = new Pen(ink, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(ink);
        void Path(params Point[] points) => g.DrawLines(pen, points);
        void Person(int x, int y)
        {
            g.DrawEllipse(pen, x-3, y, 6, 6);
            g.DrawArc(pen, x-6, y+10, 12, 12, 180, 180);
        }
        switch (icon)
        {
            case PageIcon.Home:
                Path(new(2,11),new(12,3),new(22,11));
                Path(new(5,10),new(5,21),new(19,21),new(19,10));
                g.FillEllipse(brush, 10, 12, 4, 4);
                break;
            case PageIcon.Games:
                g.DrawRectangle(pen, 3, 7, 18, 14);
                g.DrawLine(pen, 6, 3, 18, 3);
                g.FillPolygon(brush, new Point[] { new(10,10), new(16,14), new(10,18) });
                break;
            case PageIcon.Stats:
                for (int i = 0; i < 3; i++) g.FillRectangle(brush, 3 + 7*i, 20 - (6+5*i), 4, 6+5*i);
                break;
            case PageIcon.Development:
                g.DrawEllipse(pen, 3, 3, 18, 18);
                g.DrawEllipse(pen, 8, 8, 8, 8);
                Path(new(12,12),new(21,3));
                break;
            case PageIcon.Draft:
                g.DrawRectangle(pen, 3, 3, 7, 7);
                g.DrawRectangle(pen, 3, 14, 7, 7);
                g.DrawRectangle(pen, 14, 14, 7, 7);
                Path(new(13,6),new(16,9),new(22,2));
                break;
            case PageIcon.Settings:
                g.DrawLine(pen, 3, 7, 21, 7); g.DrawLine(pen, 3, 17, 21, 17);
                g.FillEllipse(brush, 5, 4, 6, 6); g.FillEllipse(brush, 13, 14, 6, 6);
                break;
            case PageIcon.Players: Person(9,4); g.DrawArc(pen, 12,4,6,6,270,170); g.DrawArc(pen,10,14,11,11,270,90); break;
            case PageIcon.Team: Path(new(3,5),new(12,2),new(21,5),new(19,16),new(12,22),new(5,16),new(3,5)); break;
            case PageIcon.Compare: Path(new(3,7),new(20,7),new(16,3)); Path(new(21,17),new(4,17),new(8,21)); break;
            case PageIcon.Search: g.DrawEllipse(pen, 3,3,13,13); g.DrawLine(pen,14,14,21,21); break;
            case PageIcon.Filters: g.DrawLine(pen, 2,5,22,5); g.DrawLine(pen, 6,12,18,12); g.DrawLine(pen,10,19,14,19); break;
            case PageIcon.Focus: for (int i = 0; i < 4; i++) { Path(new(3,9),new(3,3),new(9,3)); g.TranslateTransform(24,0); g.RotateTransform(90); } break;
            case PageIcon.Back: Path(new(11,4),new(3,12),new(11,20)); g.DrawLine(pen,4,12,21,12); break;
        }
        g.Restore(state);
    }
}

internal sealed class RecorderMark : Control
{
    internal RecorderMark() { DoubleBuffered = ResizeRedraw = true; TabStop = false; }
    protected override void OnPaint(PaintEventArgs e)
    {
        int s = Math.Min(Math.Min(Height, Width), ThemeDrawing.Px(this, 36));
        if (s < 4) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(0, (Height - s) / 2);
        g.ScaleTransform(s/36f, s/36f);
        using var primary = new SolidBrush(AppTheme.Highlight);
        using var secondary = new SolidBrush(AppTheme.Accent);
        g.FillPolygon(primary, new Point[] { new(1,18), new(17,1), new(24,1), new(8,18), new(15,25), new(11,29) });
        g.FillPolygon(secondary, new Point[] { new(35,18), new(19,35), new(12,35), new(28,18), new(21,11), new(25,7) });
        g.FillEllipse(primary, 14, 14, 8, 8);
    }
}
