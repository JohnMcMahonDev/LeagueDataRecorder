namespace League_Data_Recorder;

internal sealed class SchemeChoice : Button
{
    private readonly int index;
    internal SchemeChoice(int index)
    {
        this.index = index;
        Dock = DockStyle.Fill;
        Margin = new Padding(0, 4, 10, 6);
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI Semibold", 10f);
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleDescription = WorkspaceStyle.All[index].Description;
        RefreshState();
    }
    internal void RefreshState()
    {
        AccessibleName = WorkspaceStyle.All[index].Name + (AppTheme.Scheme == index ? ", selected" : "");
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        int Px(int n) => ThemeDrawing.Px(this, n);
        if (Width < Px(50) || Height < Px(60)) return;
        var scheme = WorkspaceStyle.All[index];
        Color[] c = scheme.Colors;
        var g = e.Graphics;
        bool active = index == AppTheme.Scheme;
        g.Clear(c[0]);
        int pad = Px(12), inner = Width - 2*pad;
        void Block(int color, int x, int y, int w, int h)
        {
            using var paint = new SolidBrush(c[color]);
            g.FillRectangle(paint, x, y, w, h);
        }
        int chart = Math.Max(Px(30), Height - 3 * pad - Font.Height * 2);
        Block(1, pad, pad, inner, chart);
        Block(8, pad+Px(7), pad+Px(8), inner/3, Px(6));
        Block(11, pad+Px(12)+inner/3, pad+Px(8), inner/5, Px(6));
        int[] heights = [2,4,3,7,5,8,11,8,10];
        for (int i=0; i<heights.Length; i++)
        {
            int h = Math.Max(1, (chart-Px(25))*heights[i]/11);
            Block(i==6 ? 15 : 12, pad + Px(7) + i*(inner-Px(14))/9, pad+chart-h-Px(6), Math.Max(1,(inner-Px(14))/9-Px(4)), h);
        }
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        var text = new Rectangle(pad, chart+2*pad, inner, Font.Height+Px(2));
        TextRenderer.DrawText(g, scheme.Name, Font, text, c[10], flags);
        text.Offset(0, text.Height);
        TextRenderer.DrawText(g, active ? "Selected" : "Apply", Parent?.Font ?? Font, text, active ? c[15] : c[11], flags);
        using var edge = new Pen(active ? AppTheme.Highlight : Focused ? AppTheme.Accent : AppTheme.ControlBorder, Px(active ? 3 : 1))
            { Alignment = System.Drawing.Drawing2D.PenAlignment.Inset };
        g.DrawRectangle(edge, 0, 0, Width-1, Height-1);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-5,-5),c[10],c[0]);
    }
}
