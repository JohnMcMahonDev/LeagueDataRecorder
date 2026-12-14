namespace League_Data_Recorder;

public partial class Form1
{
    private ComboBox regionBox = null!;
    private Label regionCaption = null!;
    private DateTimeOffset nextRegionCheck;
    private string? detectedRegion;
    private bool checkingRegion;
    private string GlobalRegion => regionBox.SelectedIndex > 0 ? (string)regionBox.SelectedItem! : detectedRegion ?? "na";

    private void InitializeGlobalRegion()
    {
        regionCaption = AnalysisLabel("OP.GG region");
        regionBox = AnalysisCombo("Global OP.GG region");
        regionBox.Items.Add("Auto · League client");
        regionBox.Items.AddRange(OpGg.Regions);
        regionBox.SelectedIndex = 0;
        try
        {
            var saved = PreferenceFiles.Load<List<string>>("opgg-region.json");
            if (saved.FirstOrDefault() == "auto") detectedRegion = OpGg.PlatformRegion(saved.ElementAtOrDefault(1));
            else if (OpGg.PlatformRegion(saved.FirstOrDefault()) is { } manual) regionBox.SelectedItem = manual;
        }
        catch (Exception ex) { AppendToLog("Using automatic region. " + ex.Message); }
        UpdateRegionCaption();
        regionBox.SelectedIndexChanged += (_, _) =>
        {
            UpdateRegionCaption();
            SaveGlobalRegion();
            nextRegionCheck = default;
            if (regionBox.SelectedIndex == 0) _ = DetectRegionAsync();
        };
    }

    private void UpdateRegionCaption()
    {
        regionCaption.Text = "OP.GG region" + (regionBox.SelectedIndex == 0 ? "  ·  " +
            GlobalRegion.ToUpperInvariant() + (detectedRegion == null ? " default" : "") : "");
        regionCaption.AutoEllipsis = true;
        historyToolTip.SetToolTip(regionBox, "Auto checks League on Home. When offline, the last detected server is used, or NA if unknown.");
    }

    private void SaveGlobalRegion()
    {
        try
        {
            PreferenceFiles.Save("opgg-region.json", regionBox.SelectedIndex == 0
                ? new[] { "auto", detectedRegion ?? "" } : new[] { GlobalRegion });
        }
        catch (Exception ex) { AppendToLog("Could not save OP.GG region. " + ex.Message); }
    }

    private async Task DetectRegionAsync()
    {
        if (checkingRegion || regionBox.SelectedIndex != 0 || DateTimeOffset.UtcNow < nextRegionCheck) return;
        checkingRegion = true;
        nextRegionCheck = DateTimeOffset.UtcNow.AddSeconds(45);
        try
        {
            var token = backgroundServices.Token;
            var region = OpGg.PlatformRegion(await Task.Run(() => _leagueClientApi.GetPlatformAsync(token), token));
            if (IsDisposed || shuttingDownServices || regionBox.SelectedIndex != 0 || region == null || detectedRegion == region) return;
            detectedRegion = region;
            CheckScoutingRegion();
            EvaluateDraft();
            UpdateRegionCaption();
            SaveGlobalRegion();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("OP.GG region detection unavailable. " + ex.Message); }
        finally { checkingRegion = false; }
    }

}
