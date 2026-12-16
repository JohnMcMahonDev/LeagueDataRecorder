using System.Drawing.Drawing2D;

namespace League_Data_Recorder;

internal sealed class StatsRibbon : Control
{
    private StatsSnapshot snapshot = StatsSnapshot.For([]);
    private readonly Font number = new("Segoe UI Semibold", 15f);
    private readonly Font caption = new("Segoe UI", 9.5f);
    private readonly Font form = new("Segoe UI Semibold", 8.5f);

    internal StatsRibbon()
    {
        DoubleBuffered = ResizeRedraw = true;
        Dock = DockStyle.Fill;
        Margin = new Padding(0,0,0,8);
        AccessibleRole = AccessibleRole.StaticText;
    }
    internal void SetGames(IReadOnlyList<AnalysisTeamGame> games)
    {
        snapshot = StatsSnapshot.For(games);
        AccessibleName = $"{snapshot.Count} games, {snapshot.Players} players, {snapshot.Rate:P1} win rate, " +
            $"average duration {snapshot.Duration}, outlook {snapshot.Outlook}, recent games {snapshot.Recent}";
        AccessibleDescription = snapshot.Detail;
        Invalidate();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { number.Dispose(); caption.Dispose(); form.Dispose(); }
        base.Dispose(disposing);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        int Px(int n) => ThemeDrawing.Px(this,n);
        var g = e.Graphics;
        g.Clear(AppTheme.Surface);
        if (Height < 8 || Width < 10) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        int pad = Px(15), mid = Height/2;
        using var divider = new Pen(AppTheme.Border);
        void Write(string text, Font font, int x, int y, int w, int h, Color ink)
        {
            if (w > 0) TextRenderer.DrawText(g, text, font, new Rectangle(x,y,w,h), ink, flags);
        }
        var s = snapshot;
        if (s.Count == 0)
        {
            RecorderArt.Draw(g, PageIcon.Stats, new Rectangle(pad,mid-Px(13),Px(26),Px(26)),AppTheme.Accent);
            Write("No games in this selection",number,4*pad,0,Width-5*pad,mid+4,AppTheme.Text);
            Write("Check the team, game type and date filters, or choose a recordings folder on Home.",caption,4*pad,mid,Width-5*pad,mid,AppTheme.Muted);
            return;
        }
        int[] cut = [0, Width*23/100, Width*39/100, Width*56/100, Width*73/100, Width];
        for (int i=1;i<5;i++) g.DrawLine(divider,cut[i],pad,cut[i],Height-pad);
        void Stat(int col, string label, string value, Color color, int indent=0)
        {
            int left = cut[col]+pad+indent, w = cut[col+1]-left-pad;
            Write(label,caption,left,mid-Px(27),w,Px(23),AppTheme.Muted);
            Write(value,number,left,mid-Px(6),w,Px(34),color);
        }
        int d = Math.Min(Height-Px(20), Px(46));
        if (d > 0)
        {
            using var track = new Pen(s.Rate == null ? AppTheme.Border : AppTheme.Error, Px(5));
            using var positive = new Pen(AppTheme.Success,Px(5));
            var ring = new Rectangle(pad+3,(Height-d)/2,d,d);
            g.DrawEllipse(track,ring);
            if (s.Rate > 0) g.DrawArc(positive,ring,-90,(float)(360*s.Rate.Value));
        }
        Stat(0,$"Win rate   {s.Wins}W  {s.Losses}L",s.Rate?.ToString("P1") ?? "—", AppTheme.Text,d+pad);
        Stat(1,$"{s.Players} players",$"{s.Count} games",AppTheme.Text);
        Stat(2,"Avg. game time",s.Duration,AppTheme.Text);
        Stat(3,"Team outlook",s.Outlook,AppTheme.Accent);
        int start = cut[4]+pad;
        Write(s.Recent.Length == 0 ? "Dates unavailable" : $"Last {s.Recent.Length}   ·   Newest on right",caption,start,mid-Px(27),Width-start-pad,Px(23),AppTheme.Muted);
        int step = Math.Min(Px(28),(Width-start-pad)/10);
        for (int i=0; i<s.Recent.Length && step>Px(5);i++)
        {
            Color color = s.Recent[i] switch { 'W'=>AppTheme.Success, 'L'=>AppTheme.Error, _=>AppTheme.Muted };
            var cell = new Rectangle(start + i*step,mid,step-Px(3),Px(23));
            using var brush = new SolidBrush(AppTheme.Blend(AppTheme.Surface,color,14));
            g.FillRectangle(brush,cell);
            TextRenderer.DrawText(g,s.Recent[i].ToString(),form,cell,color, flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }
    }
}
