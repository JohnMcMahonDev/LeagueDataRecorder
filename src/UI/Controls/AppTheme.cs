using System.Runtime.InteropServices;

namespace League_Data_Recorder;

internal static class AppTheme
{
    internal static readonly string[] Schemes = WorkspaceStyle.All.Select(style => style.Name).ToArray();
    internal static bool Compact { get; set; }
    internal static bool DataBars { get; set; } = true;
    private static Color[] Colors(string values) => values.Split(' ').Select(v =>
        Color.FromArgb(unchecked((int)0xff000000) | Convert.ToInt32(v, 16))).ToArray();
    internal static int Scheme { get; private set; }
    private static Color[] Current => WorkspaceStyle.All[Scheme].Colors;
    internal static Color Background => Current[0];
    internal static Color Surface => Current[1];
    internal static Color Inset => Current[2];
    internal static Color Raised => Current[3];
    internal static Color Border => Current[4];
    internal static Color ControlBorder => Current[5];
    internal static Color Hover => Current[6];
    internal static Color Selection => Current[7];
    internal static Color Primary => Current[8];
    internal static Color PrimaryHover => Current[9];
    internal static Color Text => Current[10];
    internal static Color Muted => Current[11];
    internal static Color Accent => Current[12];
    internal static Color Success => Current[13];
    internal static Color Error => Current[14];

    internal static Color OnPrimary => WorkspaceStyle.All[Scheme].DarkInk ? Background : Color.White;
    internal static Color Highlight => Current[15];
    internal static bool Light => WorkspaceStyle.All[Scheme].Light;
    internal static Color Blend(Color bg, Color ink, int percent) =>
        Color.FromArgb((bg.R * (100 - percent) + ink.R * percent) / 100,
            (bg.G * (100 - percent) + ink.G * percent) / 100, (bg.B * (100 - percent) + ink.B * percent) / 100);

    internal static bool StartLight()
    {
        try { return WorkspaceStyle.All[WorkspaceStyle.Resolve(PreferenceFiles.Load<AppPreferences>("app-settings.json").ColorScheme)].Light; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { return false; }
    }

    internal static void SetScheme(Form window, int scheme, bool initial = false)
    {
        var old = Current;
        Scheme = scheme >= 0 && scheme < Schemes.Length ? scheme : 0;
        var lookup = old.Select((c, i) => (Key: c.ToArgb(), Value: Current[i])).ToDictionary(x => x.Key, x => x.Value);
        if (initial)
        {
            foreach (var pair in Colors("e3e8f1 9da9bc 92b8ef eb939b 222833 243852 2b3341 313947 3665aa 4276c2")
                .Zip(new[] { Text, Muted, Accent, Error, Raised, Selection, Hover, Border, Primary, PrimaryHover }))
                lookup[pair.First.ToArgb()] = pair.Second;
        }
        Color Map(Color c) => c.IsEmpty || c.A == 0 ? c : lookup.GetValueOrDefault(c.ToArgb(), c);
        void Style(DataGridViewCellStyle s)
        {
            s.BackColor = Map(s.BackColor);
            s.ForeColor = Map(s.ForeColor);
            s.SelectionBackColor = Map(s.SelectionBackColor);
            s.SelectionForeColor = s.SelectionForeColor == Color.White ? Text : Map(s.SelectionForeColor);
        }
        void Visit(Control c)
        {
            if (c.IsDisposed) return;
            Color back = Map(c.BackColor), fore = Map(c.ForeColor);
            if (back != c.BackColor) c.BackColor = back;
            if (fore != c.ForeColor) c.ForeColor = fore;
            if (c is Button button)
            {
                button.FlatAppearance.BorderColor = Map(button.FlatAppearance.BorderColor);
                button.FlatAppearance.MouseOverBackColor = Map(button.FlatAppearance.MouseOverBackColor);
                button.FlatAppearance.MouseDownBackColor = Map(button.FlatAppearance.MouseDownBackColor);
            }
            if (c is LinkLabel linkLabel)
            {
                linkLabel.LinkColor = Accent;
                linkLabel.ActiveLinkColor = Text;
                linkLabel.DisabledLinkColor = Muted;
            }
            if (c is DataGridView grid)
            {
                grid.BackgroundColor = Map(grid.BackgroundColor);
                grid.GridColor = Map(grid.GridColor);
                Style(grid.DefaultCellStyle);
                Style(grid.RowsDefaultCellStyle);
                Style(grid.AlternatingRowsDefaultCellStyle);
                Style(grid.ColumnHeadersDefaultCellStyle);
                Style(grid.RowHeadersDefaultCellStyle);
                foreach (DataGridViewColumn column in grid.Columns)
                {
                    if (column.HasDefaultCellStyle) Style(column.DefaultCellStyle);
                    if (column.HeaderCell.HasStyle) Style(column.HeaderCell.Style);
                    if (column is DataGridViewLinkColumn link) link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = Accent;
                }
                // The scouting and comparison grids also store colors on rows and cells.
                if (!initial && !grid.VirtualMode)
                    for (int i = 0; i < grid.Rows.Count; i++)
                    {
                        var row = grid.Rows.SharedRow(i);
                        if (row.HasDefaultCellStyle) Style(row.DefaultCellStyle);
                        if (row.Index >= 0)
                            foreach (DataGridViewCell cell in row.Cells)
                                if (cell.HasStyle) Style(cell.Style);
                    }
            }
            if (c.IsHandleCreated && (c is TextBoxBase or ListView or ComboBox or ScrollBar ||
                c is ScrollableControl { AutoScroll: true })) ThemeScrollbars(c);
            if (c is DateTimePicker picker)
            {
                picker.CalendarMonthBackground = Surface;
                picker.CalendarTitleBackColor = Raised;
                picker.CalendarForeColor = picker.CalendarTitleForeColor = Text;
                picker.CalendarTrailingForeColor = Muted;
            }
            foreach (Control child in c.Controls) Visit(child);
        }
        window.SuspendLayout();
        try
        {
            Visit(window);
            if (window.IsHandleCreated) ApplyNative(window);
        }
        finally { window.ResumeLayout(false); }
        window.Invalidate(true);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styled = new();

    // This also covers runtime-created dialogs and DataGridView editing controls.
    // Hooks are installed once; no repaint timer or replacement scroll model is used.
    internal static void Apply(Control root)
    {
        if (root.IsDisposed || root.Disposing ||
            System.ComponentModel.LicenseManager.UsageMode == System.ComponentModel.LicenseUsageMode.Designtime)
            return;
        if (!styled.TryGetValue(root, out _))
        {
            styled.Add(root, new object());
            if (root is Form form)
            {
                form.HandleCreated += (_, _) => ApplyNative(form);
                if (form.IsHandleCreated) ApplyNative(form);
            }
            else if (root is TextBoxBase or ListView or ComboBox or ScrollBar ||
                     root is ScrollableControl { AutoScroll: true })
            {
                root.HandleCreated += (_, _) => ThemeScrollbars(root);
                if (root.IsHandleCreated) ThemeScrollbars(root);
            }
            if (root is TextBoxBase text)
            {
                text.ForeColor = Text;
                if (text is not RichTextBox) text.BackColor = Inset;
            }
            if (root is ComboBox combo)
            {
                combo.BackColor = combo.DropDownStyle == ComboBoxStyle.DropDownList ? Raised : Inset;
                combo.ForeColor = Text;
                combo.FlatStyle = FlatStyle.Flat;
            }
            if (root is DataGridView grid)
            {
                grid.BackgroundColor = grid.DefaultCellStyle.BackColor.IsEmpty ? Surface : grid.DefaultCellStyle.BackColor;
                grid.GridColor = Border;
                grid.BorderStyle = BorderStyle.None;
                grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
                grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
                grid.EnableHeadersVisualStyles = false;
                grid.RowHeadersDefaultCellStyle.BackColor = Raised;
                grid.RowHeadersDefaultCellStyle.ForeColor = Muted;
                grid.EditingControlShowing += (_, e) => Apply(e.Control);
            }
            if (root is Button button)
            {
                button.FlatAppearance.MouseOverBackColor = Hover;
                button.FlatAppearance.MouseDownBackColor = Selection;
                if (button is not DarkButton) button.FlatAppearance.BorderColor = ControlBorder;
                button.UseVisualStyleBackColor = false;
            }
            root.ControlAdded += (_, e) => { if (e.Control is { } child) Apply(child); };
        }
        foreach (Control child in root.Controls) Apply(child);
    }

    internal static void StyleToolTip(ToolTip tooltip)
    {
        tooltip.OwnerDraw = true;
        tooltip.BackColor = Raised;
        tooltip.ForeColor = Text;
        tooltip.Popup += (_, e) => e.ToolTipSize = new Size(e.ToolTipSize.Width + 12, e.ToolTipSize.Height + 8);
        tooltip.Draw += (_, e) =>
        {
            using (var brush = new SolidBrush(Raised)) e.Graphics.FillRectangle(brush, e.Bounds);
            using (var pen = new Pen(Border)) e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font,
                Rectangle.Inflate(e.Bounds, -6, -4), Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
        };
    }

    internal static void ApplyNative(Form form)
    {
        if (!OperatingSystem.IsWindows() || SystemInformation.HighContrast)
            return;
        int enabled = Light ? 0 : 1;
        _ = DwmSetWindowAttribute(form.Handle, 20, ref enabled, sizeof(int));
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            int border = ColorTranslator.ToWin32(Border);
            int caption = ColorTranslator.ToWin32(Background);
            int text = ColorTranslator.ToWin32(Text);
            _ = DwmSetWindowAttribute(form.Handle, 34, ref border, sizeof(int));
            _ = DwmSetWindowAttribute(form.Handle, 35, ref caption, sizeof(int));
            _ = DwmSetWindowAttribute(form.Handle, 36, ref text, sizeof(int));
        }
    }

    internal static void ThemeScrollbars(Control control)
    {
        if (OperatingSystem.IsWindows() && !SystemInformation.HighContrast && control.IsHandleCreated)
        {
#pragma warning disable WFO5001
            string? theme = Light ? "Explorer" : Application.IsDarkModeEnabled ? null : "DarkMode_Explorer";
#pragma warning restore WFO5001
            _ = SetWindowTheme(control.Handle, theme, null);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr window,
        int attribute,
        ref int value,
        int size
    );

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string? theme, string? id);
}

public sealed class WorkspaceTabs : TabControl
{
    private bool runtimeNavigation;

    // A TabControl's own DoubleBuffered flag does not cover child HWNDs. Compose
    // just the transition, then return playback and scrolling to normal painting.
    private const int ExtendedStyle = -20, Composited = 0x02000000;
    private System.Windows.Forms.Timer? releaseBuffer;
    private bool addedBuffer;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int WindowStyle(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowStyle(IntPtr window, int index, int value);

    protected override void OnSelecting(TabControlCancelEventArgs e)
    {
        BufferNextPaint();
        base.OnSelecting(e);
    }

    internal void BufferNextPaint()
    {
        if (!runtimeNavigation || !IsHandleCreated || !Visible || DesignMode || IsDisposed || Disposing) return;
        if (releaseBuffer == null)
        {
            releaseBuffer = new System.Windows.Forms.Timer { Interval = 80 };
            releaseBuffer.Tick += (_, _) =>
            {
                releaseBuffer.Stop();
                if (addedBuffer && IsHandleCreated)
                    SetWindowStyle(Handle, ExtendedStyle, WindowStyle(Handle, ExtendedStyle) & ~Composited);
                addedBuffer = false;
            };
        }
        releaseBuffer.Stop();
        int style = WindowStyle(Handle, ExtendedStyle);
        if ((style & Composited) == 0)
        {
            SetWindowStyle(Handle, ExtendedStyle, style | Composited);
            addedBuffer = true;
        }
        releaseBuffer.Start();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        releaseBuffer?.Stop();
        addedBuffer = false;
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { releaseBuffer?.Dispose(); releaseBuffer = null; }
        base.Dispose(disposing);
    }

    protected override CreateParams CreateParams
    {
        get
        {
#pragma warning disable WFO5001
            SetStyle(ControlStyles.ApplyThemingImplicitly, true);
#pragma warning restore WFO5001
            return base.CreateParams;
        }
    }

    internal void UseRuntimeNavigation()
    {
        runtimeNavigation = true;
        Appearance = TabAppearance.FlatButtons;
        SizeMode = TabSizeMode.Fixed;
        ItemSize = new Size(1, 1);
        Multiline = true;
        TabStop = false;
        PerformLayout();
    }

    protected override void WndProc(ref Message message)
    {
        // Native tabs remain visible in Visual Studio for selecting each page.
        if (message.Msg == 0x1328 && runtimeNavigation && !DesignMode)
        {
            message.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref message);
    }
}

public sealed class DarkSurface : Panel
{
    public DarkSurface()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    protected override CreateParams CreateParams
    {
        get
        {
#pragma warning disable WFO5001
            SetStyle(ControlStyles.ApplyThemingImplicitly, true);
#pragma warning restore WFO5001
            return base.CreateParams;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!DesignMode && AutoScroll) AppTheme.ThemeScrollbars(this);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width > 0 && Height > 0)
        {
            using var pen = new Pen(AppTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }
}

public sealed class DarkRecordingList : ListView
{
    public DarkRecordingList()
    {
        DoubleBuffered = true;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!DesignMode) AppTheme.ThemeScrollbars(this);
    }
}

public sealed class DarkTranscriptGrid : DataGridView
{
    public DarkTranscriptGrid()
    {
        DoubleBuffered = true;
    }

    protected override CreateParams CreateParams
    {
        get
        {
#pragma warning disable WFO5001
            SetStyle(ControlStyles.ApplyThemingImplicitly, true);
#pragma warning restore WFO5001
            return base.CreateParams;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!DesignMode) AppTheme.ThemeScrollbars(this);
    }
}

internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    internal DarkMenuRenderer()
        : base(new DarkMenuColors())
    {
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(AppTheme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? AppTheme.Muted : e.Item.ForeColor;
        base.OnRenderItemText(e);
    }

    private sealed class DarkMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => AppTheme.Raised;
        public override Color ImageMarginGradientBegin => AppTheme.Raised;
        public override Color ImageMarginGradientMiddle => AppTheme.Raised;
        public override Color ImageMarginGradientEnd => AppTheme.Raised;
        public override Color MenuItemSelected => AppTheme.Selection;
        public override Color MenuItemSelectedGradientBegin => AppTheme.Selection;
        public override Color MenuItemSelectedGradientEnd => AppTheme.Selection;
        public override Color MenuItemBorder => AppTheme.Border;
        public override Color MenuBorder => AppTheme.Border;
        public override Color SeparatorDark => AppTheme.Border;
        public override Color SeparatorLight => AppTheme.Raised;
    }
}
