using System.ComponentModel;
using System.Globalization;

namespace League_Data_Recorder;

internal sealed class TeamReading : Button
{
    internal TeamMetric Metric { get; }
    private readonly Font number = new("Segoe UI Semibold", 13f);
    private readonly Font sample = new("Segoe UI", 9f);
    private bool selected, hover;
    private readonly string name;
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Selected { set { selected = value; Invalidate(); } }
    internal TeamReading(TeamMetric metric)
    {
        Metric = metric;
        name = StatBrowser.Label(metric.Name);
        Dock = DockStyle.Fill;
        Font = new Font("Segoe UI", 10);
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        Margin = Padding.Empty;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = $"{metric.Name}, {metric.Value}, sample {metric.Sample}";
        AccessibleDescription = metric.Definition;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { number.Dispose(); sample.Dispose(); }
        base.Dispose(disposing);
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        int Px(int n) => ThemeDrawing.Px(this,n);
        if (Width < Px(60) || Height < Px(20)) return;
        var g = e.Graphics;
        g.Clear(selected ? AppTheme.Selection : hover ? AppTheme.Hover : AppTheme.Surface);
        int pad = Px(12);
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
        using var rule = new Pen(AppTheme.Border);
        g.DrawLine(rule,pad,Height-1,Width-pad,Height-1);
        Color ink = Metric.Value == "—" ? AppTheme.Muted :
            Metric.Value.StartsWith('+') ? AppTheme.Success : Metric.Value.StartsWith('-') ? AppTheme.Error : AppTheme.Text;
        if (Metric.Name.StartsWith("Unspent")) ink = AppTheme.Text;
        if (selected)
        {
            using var mark = new SolidBrush(AppTheme.Accent);
            g.FillRectangle(mark,0,0,Px(3),Height);
        }
        int reserve = Math.Min(Width/2,Math.Max(Px(70),TextRenderer.MeasureText(Metric.Value, number).Width));
        var label = new Rectangle(pad, 0, Width - 2*pad, Height/2+Px(3));
        TextRenderer.DrawText(g,name,Font,label,AppTheme.Text,flags);
        var lower = new Rectangle(pad,Height/2-Px(6),Width-2*pad,Height/2+Px(2));
        TextRenderer.DrawText(g,Metric.Value,number,lower,ink,flags | TextFormatFlags.Right);
        lower.Width -= reserve;
        TextRenderer.DrawText(g,int.TryParse(Metric.Sample,out _) ? "n = " + Metric.Sample : Metric.Sample,
            sample,lower,AppTheme.Muted,flags);
        string unit = CultureInfo.CurrentCulture.NumberFormat.PercentSymbol;
        if (AppTheme.DataBars && Metric.Value.EndsWith(unit) && double.TryParse(Metric.Value[..^unit.Length],out double n))
        {
            var area = new Rectangle(pad,Height-Px(6),Width-2*pad,Px(2));
            using var rail = new SolidBrush(AppTheme.Border);
            using var fill = new SolidBrush(AppTheme.Accent);
            g.FillRectangle(rail,area);
            area.Width = StatBrowser.PercentPixels(n/100,area.Width);
            g.FillRectangle(fill,area);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-3,-3),AppTheme.Text,AppTheme.Surface);
    }
}
