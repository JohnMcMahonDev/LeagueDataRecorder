using System.Diagnostics;

namespace League_Data_Recorder;

public partial class Form1
{
    private readonly Dictionary<string, string> analysisChampionIconPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> analysisChampionDisplayNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Image> analysisChampionImages = new(StringComparer.OrdinalIgnoreCase);
    private Bitmap? analysisMissingChampionIcon;
    private readonly Dictionary<string, Bitmap?> statIcons = new(StringComparer.Ordinal);

    private void PaintAnalysisIcon(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || sender is not DataGridView grid ||
            grid.Columns[e.ColumnIndex].Name is not ("Role" or "Objective" or "Scope") ||
            e.Value is not string name || e.Graphics == null) return;
        if (!statIcons.TryGetValue(name, out var icon))
            statIcons[name] = icon = LaneMatchups.Roles.Contains(name) ? RoleIcon(name) : ReportIcons.Decode(ReportIcons.Objective(name));
        if (icon == null) return;
        e.Paint(e.ClipBounds, e.PaintParts);
        int size = Math.Min(ThemeDrawing.Px(grid, 22), e.CellBounds.Height - 2);
        var state = e.Graphics.Save();
        e.Graphics.SetClip(e.ClipBounds, System.Drawing.Drawing2D.CombineMode.Intersect);
        e.Graphics.DrawImage(icon, e.CellBounds.X + ThemeDrawing.Px(grid, 7), e.CellBounds.Y + (e.CellBounds.Height - size) / 2, size, size);
        e.Graphics.Restore(state);
        e.Handled = true;
    }

    private static Bitmap RoleIcon(string role)
    {
        var bitmap = new Bitmap(72, 72);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.ScaleTransform(3, 3);
        using var gold = new SolidBrush(AppTheme.Light ? Color.FromArgb(144, 83, 9) : Color.FromArgb(247, 208, 134));
        using var muted = new SolidBrush(AppTheme.Light ? AppTheme.Muted : Color.FromArgb(112, 139, 166));
        void Shape(Brush brush, params PointF[] points) => g.FillPolygon(brush, points);
        if (role == "Jungle")
        {
            Shape(gold, new(2, 5), new(9, 10), new(7, 1), new(13, 8), new(15, 18), new(12, 23), new(8, 16));
            Shape(gold, new(14, 7), new(19, 1), new(17, 12), new(23, 7), new(17, 20));
        }
        else if (role == "Support")
        {
            Shape(gold, new(1, 5), new(8, 6), new(12, 10), new(16, 6), new(23, 5), new(20, 11),
                new(15, 12), new(17, 16), new(12, 22), new(7, 16), new(9, 12), new(4, 11));
            Shape(gold, new(12, 1), new(15, 4), new(12, 7), new(9, 4));
        }
        else
        {
            Shape(role == "Top" ? gold : muted, new(2, 2), new(21, 2), new(17, 6), new(6, 6), new(6, 17), new(2, 21));
            Shape(role == "ADC" ? gold : muted, new(22, 22), new(3, 22), new(7, 18), new(18, 18), new(18, 7), new(22, 3));
            if (role == "Mid") Shape(gold, new(2, 19), new(19, 2), new(23, 5), new(5, 22));
            else g.FillRectangle(muted, 9, 9, 6, 6);
        }
        return bitmap;
    }

    private void InitializeAnalysisChampionIcons()
    {
        // Reuse the recorder's existing versioned Data Dragon cache, including
        // when offline. The first review refresh can supply a newer catalog.
        string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "League Data Recorder", "DataDragon");
        try
        {
            if (!Directory.Exists(cache)) return;
            var newest = Directory.EnumerateDirectories(cache)
                .Select(path => (Path: path, Version: Version.TryParse(Path.GetFileName(path), out var v) ? v : null))
                .Where(x => x.Version != null && File.Exists(Path.Combine(x.Path, "champion.json")) &&
                    Directory.Exists(Path.Combine(x.Path, "icons")))
                .OrderByDescending(x => x.Version).FirstOrDefault();
            if (newest.Path != null)
                SetAnalysisChampionIconSource(Path.Combine(newest.Path, "champion.json"), Path.Combine(newest.Path, "icons"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or
            KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        { Debug.WriteLine("Could not read cached analysis champion icons: " + ex.Message); }
    }

    private void SetAnalysisChampionIconSource(string catalog, string icons)
    {
        UpdateKnownPatch(catalog);
        if (IsDisposed || Disposing) return;
        var champions = LoadChampionCatalog(catalog);
        analysisChampionIconPaths.Clear();
        analysisChampionDisplayNames.Clear();
        foreach (var (id, champion) in champions)
        {
            if (!champion.IconFileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(champion.IconFileName) != champion.IconFileName ||
                champion.IconFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
            string path = Path.Combine(icons, champion.IconFileName);
            foreach (string name in new[] { champion.Name, champion.Id, "Champion " + id })
            {
                analysisChampionIconPaths[ChampionIconKey(name)] = path;
                analysisChampionDisplayNames[ChampionIconKey(name)] = champion.Name;
            }
        }
        playerDetailDirty = matchupDirty = true;
        if (analysisChampionsGrid?.DataSource != null) RenderAnalysisChampions();
        if (scoutingGrid != null && tabControl1.SelectedTab == draftTab) PopulateDraft();
        videoPortraits.Clear();
        videoReview?.RefreshFightPortraits();
        if (!movingRecording && commsRoleContext is { } view)
            TrackGameRead(UpdateVideoCommsAsync(view.GamePath, view.Transcript, view.Labels, commsRequestId));
    }

    private static string ChampionIconKey(string name) => ReportIcons.Key(name);

    private string AnalysisChampionDisplayName(string name) =>
        analysisChampionDisplayNames.GetValueOrDefault(ChampionIconKey(name), name);

    private Image GetAnalysisChampionIcon(string name)
    {
        if (analysisChampionIconPaths.TryGetValue(ChampionIconKey(name), out string? path))
        {
            if (analysisChampionImages.TryGetValue(path, out var cached)) return cached;
            try
            {
                if (File.Exists(path))
                {
                    using var original = Image.FromFile(path);
                    var icon = new Bitmap(original);
                    analysisChampionImages[path] = icon;
                    return icon;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException)
            { Debug.WriteLine("Could not load champion portrait: " + ex.Message); }
        }
        if (analysisMissingChampionIcon == null)
        {
            analysisMissingChampionIcon = new Bitmap(32, 32);
            using var graphics = Graphics.FromImage(analysisMissingChampionIcon);
            graphics.Clear(AppTheme.Raised);
            using var pen = new Pen(AppTheme.Muted, 1.5F);
            graphics.DrawEllipse(pen, 8, 8, 16, 16);
            graphics.DrawLine(pen, 12, 16, 20, 16);
        }
        return analysisMissingChampionIcon;
    }

    private void ConfigureAnalysisChampionCells()
    {
        analysisChampionsGrid.CellToolTipTextNeeded += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && analysisChampionsGrid.Columns[e.ColumnIndex].Name == "ChampionIcon")
                e.ToolTipText = analysisChampionsGrid.Rows[e.RowIndex].Cells["Name"].Value as string ?? "Unknown champion";
        };
        analysisChampionsGrid.DataBindingComplete += (_, _) =>
        {
            if (!analysisChampionsGrid.Columns.Contains("ChampionIcon")) return;
            foreach (DataGridViewRow row in analysisChampionsGrid.Rows)
            {
                string name = row.Cells["Name"].Value as string ?? "Unknown champion";
                row.Cells["ChampionIcon"].ToolTipText = name;
                row.Cells["ChampionIcon"].AccessibilityObject.Name = name;
            }
        };
    }

    private void DisposeAnalysisImages()
    {
        foreach (var icon in statIcons.Values) icon?.Dispose();
        statIcons.Clear();
        foreach (Image image in analysisChampionImages.Values) image.Dispose();
        analysisChampionImages.Clear();
        analysisMissingChampionIcon?.Dispose();
        analysisMissingChampionIcon = null;
    }
}
