namespace League_Data_Recorder;

// The board and grid borrow images from the application's versioned portrait
// cache. They never dispose shared images or make network calls while painting.
internal sealed class DraftPickButton : Button
{
    private readonly string slot;
    private Image? portrait;
    private bool hover;
    internal DraftPickButton(string slot)
    {
        this.slot = slot;
        AccessibleName = slot + " · Choose champion";
        FlatStyle = FlatStyle.Flat;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    internal void SetPortrait(Image? image)
    {
        portrait = image;
        AccessibleName = slot + " · " + (Text.Length == 0 ? "Choose champion" : Text);
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        int Px(int n) => ThemeDrawing.Px(this, n);
        if (Width < 4 || Height < 4) return;
        var g = e.Graphics;
        bool active = Focused || hover;
        g.Clear(active ? AppTheme.Hover : AppTheme.Raised);
        using var pen = new Pen(active ? AppTheme.Accent : AppTheme.ControlBorder, Px(1));
        g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        int caption = Font.Height + Px(9);
        int size = Math.Max(1, Math.Min(Height - caption - Px(8), Width - Px(10)));
        var area = new Rectangle((Width - size) / 2, (Height - caption - size + Px(4)) / 2, size, size);
        if (portrait != null) g.DrawImage(portrait, area);
        else if (Text.Length > 0)
            TextRenderer.DrawText(g, Text[..Math.Min(2, Text.Length)], Font, area, AppTheme.Muted,
                TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        else
        {
            using var cross = new Pen(AppTheme.Accent, Px(2));
            int x = Width / 2, y = area.Y + size / 2, r = Math.Min(Px(10), size / 3);
            g.DrawLine(cross, x - r, y, x + r, y);
            g.DrawLine(cross, x, y - r, x, y + r);
        }
        TextRenderer.DrawText(g, Text.Length == 0 ? "Pick" : Text, Font,
            new Rectangle(2, Height - caption, Width - 4, caption), Text.Length == 0 ? AppTheme.Accent : AppTheme.Text,
            TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

internal sealed record DraftOption(string Name, bool OnRole, bool InPool, bool Current, bool Locked, string Hint);

internal sealed class DraftPicker : Form
{
    private readonly TextBox search;
    private readonly ComboBox filter;
    private readonly PortraitGrid grid;
    private readonly Label status;
    private readonly DraftOption[] choices;
    internal string? Choice;

    internal DraftPicker(string title, string role, DraftOption[] choices, Func<string, Image?> portrait)
    {
        this.choices = choices;
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = AppTheme.Background;
        ForeColor = AppTheme.Text;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(480, 360);
        ClientSize = new Size(890, 630);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 3, Padding = new Padding(14) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        Controls.Add(layout);
        search = new TextBox { PlaceholderText = "Search champions", AccessibleName = "Search champions", Dock = DockStyle.Top,
            BackColor = AppTheme.Inset, ForeColor = AppTheme.Text, Font = new Font("Segoe UI", 12f), Margin = new Padding(1, 1, 10, 0) };
        filter = new DarkComboBox { Dock = DockStyle.Top, AccessibleName = "Champion pool", Margin = Padding.Empty };
        filter.Items.AddRange(["All champions", role + " picks", "Player pool"]);
        filter.SelectedIndex = 0;
        layout.Controls.Add(search, 0, 0);
        layout.Controls.Add(filter, 1, 0);
        layout.SetColumnSpan(filter, 2);
        grid = new PortraitGrid(portrait, Choose);
        layout.Controls.Add(grid, 0, 1);
        layout.SetColumnSpan(grid, 3);
        status = new Label { TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill, ForeColor = AppTheme.Muted,
            AutoEllipsis = true, UseMnemonic = false, Margin = new Padding(0, 8, 10, 0) };
        layout.Controls.Add(status, 0, 2);
        var clear = new DarkButton { Dock = DockStyle.Fill, Margin = new Padding(0, 10, 8, 0), Text = "Clear pick" };
        clear.Click += (_, _) => Choose("");
        var cancel = new DarkButton { Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0), Text = "Cancel", DialogResult = DialogResult.Cancel };
        layout.Controls.Add(clear, 1, 2);
        layout.Controls.Add(cancel, 2, 2);
        CancelButton = cancel;
        filter.SelectedIndexChanged += (_, _) => Filter();
        search.TextChanged += (_, _) => Filter();
        search.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Down or Keys.Up)
            {
                grid.Focus();
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                grid.Confirm();
            }
        };
        Shown += (_, _) =>
        {
            var area = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            CenterToParent();
            search.Focus();
        };
        AppTheme.Apply(this);
        Filter();
    }

    private void Choose(string name) { Choice = name; DialogResult = DialogResult.OK; }

    private void Filter()
    {
        string query = OpGg.Slug(search.Text);
        var results = choices.Where(o => (filter.SelectedIndex switch { 1 => o.OnRole, 2 => o.InPool, _ => true }) &&
            (OpGg.Slug(o.Name).Contains(query) || o.Name.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(o => query.Length > 0 && OpGg.Slug(o.Name) == query)
            .ThenByDescending(o => query.Length > 0 && OpGg.Slug(o.Name).StartsWith(query, StringComparison.Ordinal))
            .ThenByDescending(o => o.InPool).ThenByDescending(o => o.OnRole).ThenBy(o => o.Name).ToArray();
        grid.ShowChoices(results, query);
        status.Text = results.Length == 0 ? "No matches. Try All champions or clear the search." :
            $"{results.Length} champions   ·   Player pool first   ·   Select a teammate’s pick to swap";
    }

    private sealed class PortraitGrid : ScrollableControl
    {
        private readonly Func<string, Image?> portrait;
        private readonly Action<string> choose;
        private DraftOption[] items = [];
        private int columns = 1, width, height, index = -1, hovered = -1;
        private readonly System.Windows.Forms.Timer refresh = new() { Interval = 800 };
        private bool missing;

        internal PortraitGrid(Func<string, Image?> portrait, Action<string> choose)
        {
            this.portrait = portrait;
            this.choose = choose;
            AutoScroll = DoubleBuffered = ResizeRedraw = TabStop = true;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            BackColor = AppTheme.Background;
            AccessibleRole = AccessibleRole.List;
            AccessibleName = "Champions";
            SetStyle(ControlStyles.Selectable, true);
            // A first-run download can fill missing portraits while this dialog is open.
            refresh.Tick += (_, _) => { if (missing) Invalidate(); };
            refresh.Start();
        }

        protected override void Dispose(bool disposing) { if (disposing) refresh.Dispose(); base.Dispose(disposing); }
        private int Px(int n) => ThemeDrawing.Px(this, n);
        internal void ShowChoices(DraftOption[] next, string query)
        {
            items = next;
            // Never auto-pick a different champion if the exact result is taken.
            index = next.Length > 0 && OpGg.Slug(next[0].Name) == query ? 0 : Array.FindIndex(next, o => !o.Locked);
            hovered = -1;
            AutoScrollPosition = Point.Empty;
            Reflow();
            Announce();
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Reflow(); }
        private void Reflow()
        {
            int space = Math.Max(1, ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
            columns = Math.Max(1, space / Px(106));
            width = Math.Max(1, space / columns);
            height = Px(81) + 2 * Font.Height;
            AutoScrollMinSize = new Size(0, (items.Length + columns - 1) / columns * height);
            Invalidate();
        }

        private int Hit(Point point)
        {
            int x = point.X, y = point.Y - AutoScrollPosition.Y;
            if (x < 0 || x >= columns * width || y < 0 || height <= 0) return -1;
            int i = y / height * columns + x / width;
            return i < items.Length ? i : -1;
        }

        private void Announce()
        {
            AccessibleDescription = index < 0 ? "No selection" : $"{items[index].Name} · {items[index].Hint} · {index+1} of {items.Length}";
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.DescriptionChange, -1);
        }

        internal void Confirm()
        {
            if (index >= 0 && !items[index].Locked) choose(items[index].Name);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int next = Hit(e.Location);
            if (next == hovered) return;
            hovered = next;
            Cursor = next >= 0 && !items[next].Locked ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) { hovered = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int i = Hit(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0 && !items[i].Locked) choose(items[i].Name);
        }
        protected override bool IsInputKey(Keys keyData) =>
            (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.Enter ||
            base.IsInputKey(keyData);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (items.Length == 0) return;
            if (e.KeyCode is Keys.Enter or Keys.Space) { e.Handled = true; Confirm(); return; }
            int next = e.KeyCode switch
            {
                Keys.Right => index + 1, Keys.Left => index - 1, Keys.Down => index + columns,
                Keys.Up => index - columns, Keys.Home => 0, Keys.End => items.Length - 1, _ => index
            };
            if (next == index) return;
            index = Math.Clamp(next, 0, items.Length - 1);
            int y = index / columns * height, view = -AutoScrollPosition.Y;
            if (y < view || y + height > view + ClientSize.Height)
                AutoScrollPosition = new Point(0, y < view ? y : y + height - ClientSize.Height);
            Announce();
            Invalidate();
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (height == 0 || width < 8) return;
            int scroll = -AutoScrollPosition.Y;
            var g = e.Graphics;
            missing = false;
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            for (int i = scroll / height * columns; i < items.Length; i++)
            {
                int x = i % columns * width, y = i / columns * height - scroll;
                if (y >= ClientSize.Height) break;
                var o = items[i];
                bool highlight = !o.Locked && (i == hovered || i == index);
                var bounds = new Rectangle(x + Px(3), y + Px(3), width - Px(6), height - Px(6));
                using var fill = new SolidBrush(highlight ? AppTheme.Hover : o.Locked ? AppTheme.Inset : AppTheme.Surface);
                using var edge = new Pen(highlight || o.Current ? AppTheme.Accent : AppTheme.Border, Px(highlight ? 2 : 1));
                g.FillRectangle(fill, bounds);
                g.DrawRectangle(edge, bounds);
                int size = Px(62);
                var box = new Rectangle(x + (width - size) / 2, y + Px(9), size, size);
                if (portrait(o.Name) is Image image) g.DrawImage(image, box);
                else
                {
                    missing = true;
                    TextRenderer.DrawText(g, o.Name[..Math.Min(2, o.Name.Length)], Font, box, AppTheme.Muted, flags);
                }
                if (o.Locked)
                {
                    using var mask = new SolidBrush(Color.FromArgb(165, AppTheme.Inset));
                    g.FillRectangle(mask, box);
                }
                var line = new Rectangle(x + Px(4), y + Px(73), width - Px(8), Font.Height + 1);
                TextRenderer.DrawText(g, o.Name, Font, line, o.Locked ? AppTheme.Muted : AppTheme.Text, flags);
                line.Offset(0, Font.Height + 1);
                TextRenderer.DrawText(g, o.Hint, Font, line, o.Locked ? AppTheme.Error : o.InPool || o.Current ? AppTheme.Accent : AppTheme.Muted, flags);
            }
        }
    }
}
