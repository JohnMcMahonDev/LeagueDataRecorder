using System.Runtime.InteropServices;

namespace League_Data_Recorder;

public sealed class DarkRecordingList : ListView
{
    internal event Action? ScrollChanged;

    public DarkRecordingList()
    {
        DoubleBuffered = OwnerDraw = true;
    }

    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        if (View != View.Tile) { e.DrawDefault = true; return; }
        int Px(int n) => ThemeDrawing.Px(this, n);
        var b = e.Bounds;
        using var background = new SolidBrush(AppTheme.Surface);
        using var line = new Pen(AppTheme.Border);
        e.Graphics.FillRectangle(background, b);
        e.Graphics.DrawLine(line, b.Left + Px(8), b.Bottom - 1, b.Right - Px(4), b.Bottom - 1);
        if (e.Item.Selected)
        {
            using var accent = new SolidBrush(AppTheme.Accent);
            e.Graphics.FillRectangle(accent, b.Left, b.Top + Px(10), Px(3), Math.Max(1, b.Height - Px(20)));
        }
        int left = b.Left + Px(10);
        int index = e.Item.ImageIndex;
        if (LargeImageList is { } images && index >= 0 &&
            index < images.Images.Count && b.Width - images.ImageSize.Width >= Px(172))
        {
            images.Draw(e.Graphics, left, b.Top + (b.Height - images.ImageSize.Height) / 2, index);
            left += images.ImageSize.Width + Px(10);
        }
        int count = Math.Min(3, e.Item.SubItems.Count);
        int height = Math.Min(b.Height / 3, Font.Height + Px(5));
        int y = b.Top + (b.Height - height * count) / 2;
        for (int i = 0; i < count; i++)
        {
            var sub = e.Item.SubItems[i];
            var bounds = new Rectangle(left, y, Math.Max(1, b.Right - left - Px(4)), height);
            TextRenderer.DrawText(e.Graphics, sub.Text, Font, bounds, sub.ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            y += height;
        }
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg is 0x000f or 0x0115 or 0x020a or 0x0005) ScrollChanged?.Invoke();
    }
}

// Keep native list navigation and accessibility. Clip the Windows scrollbar at
// the viewport edge and draw a palette-aware rail using the same scroll range.
internal sealed class RecordingListHost : Panel
{
    internal RecordingListHost(DarkRecordingList list)
    {
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        var viewport = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var rail = new RecordingRail(list) { Dock = DockStyle.Right, Width = SystemInformation.VerticalScrollBarWidth };
        list.Dock = DockStyle.None;
        viewport.Controls.Add(list);
        viewport.Resize += (_, _) => list.SetBounds(0, 0, viewport.ClientSize.Width + SystemInformation.VerticalScrollBarWidth,
            viewport.ClientSize.Height);
        Controls.Add(viewport);
        Controls.Add(rail);
    }

    private sealed class RecordingRail : Control
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct ScrollInfo
        {
            public int Size, Mask, Min, Max, Page, Position, Track;
        }

        [DllImport("user32.dll")]
        private static extern bool GetScrollInfo(IntPtr hwnd, int bar, ref ScrollInfo info);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

        private readonly DarkRecordingList list;
        private int grab;
        private bool over;
        internal RecordingRail(DarkRecordingList list)
        {
            this.list = list;
            DoubleBuffered = ResizeRedraw = true;
            TabStop = false;
            AccessibleName = "Scroll saved games";
            AccessibleRole = AccessibleRole.ScrollBar;
            list.ScrollChanged += RefreshRail;
            Disposed += (_, _) => list.ScrollChanged -= RefreshRail;
        }
        private void RefreshRail() => Invalidate();

        private (Rectangle Thumb, int Position, int Range) Read()
        {
            var s = new ScrollInfo { Size = Marshal.SizeOf<ScrollInfo>(), Mask = 7 };
            if (!list.IsHandleCreated || Height < 2 || !GetScrollInfo(list.Handle, 1, ref s) ||
                s.Page <= 0 || s.Max - s.Min + 1 <= s.Page) return default;
            int total = s.Max - s.Min + 1, range = total - s.Page;
            int length = Math.Min(Height, Math.Max(ThemeDrawing.Px(this, 32), (int)(Height * (double)s.Page / total)));
            int y = (int)Math.Round((Height - length) * (double)(s.Position - s.Min) / range);
            int margin = Width / 4;
            return (new Rectangle(margin, y, Width - margin * 2, length), s.Position - s.Min, range);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(AppTheme.Surface);
            var thumb = Read().Thumb;
            if (thumb.IsEmpty) return;
            using var track = new SolidBrush(AppTheme.Raised);
            using var brush = new SolidBrush(Capture || over ? AppTheme.Accent : AppTheme.ControlBorder);
            e.Graphics.FillRectangle(track, thumb.X, 0, thumb.Width, Height);
            e.Graphics.FillRectangle(brush, thumb);
        }

        private void MoveTo(int y)
        {
            var (thumb, position, range) = Read();
            if (range <= 0 || Height <= thumb.Height) return;
            int next = (int)Math.Round(range * Math.Clamp((y - grab) / (double)(Height - thumb.Height), 0, 1));
            // Tile view scrolls in pixels. LVM_SCROLL also handles offsets above 65535.
            SendMessage(list.Handle, 0x1014, IntPtr.Zero, next - position);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !list.Enabled) return;
            var thumb = Read().Thumb;
            if (thumb.IsEmpty) return;
            grab = e.Y >= thumb.Top && e.Y < thumb.Bottom ? e.Y - thumb.Top : thumb.Height / 2;
            Capture = true;
            MoveTo(e.Y);
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (Capture) MoveTo(e.Y); }
        protected override void OnMouseUp(MouseEventArgs e) { Capture = false; Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (list.IsHandleCreated && list.Enabled) SendMessage(list.Handle, 0x020a, e.Delta << 16, IntPtr.Zero);
        }
    }
}
