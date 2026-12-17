using System.Text.Json;

namespace League_Data_Recorder;

public partial class Form1
{
    private TabPage? gameCommsAnalysisPage, gameCommsCallsPage;
    private bool IsCommsAnalysisView => gameWorkspace?.SelectedTab is { } page &&
        (page == gameCommsAnalysisPage || page == gameCommsCallsPage);
    private Label? commsAnalysisStatus;
    private LoadingOverlay? commsAnalysisLoading, calloutsLoading;
    private void ShowAnalysisProgress(bool busy)
    {
        commsAnalysisLoading?.SetBusy(busy, "Analyzing comms…");
        calloutsLoading?.SetBusy(busy, "Analyzing callouts…");
    }
    private Label? commsCalloutSummary;
    private DataGridView? commsAnalysisPlayers, commsAnalysisCalls;
    private ComboBox? commsCallFilter, commsSpeakerFilter, commsScopeFilter;
    private TranscriptionResult? commsAnalysisTranscript;
    private IReadOnlyDictionary<string, string> commsAnalysisRoles = new Dictionary<string, string>();
    private CommsAnalysisReport? commsAnalysisReport;
    private CancellationTokenSource? commsAnalysisCts;
    private string? commsAnalysisGame;

    private void InitializeCommsAnalysisPage()
    {
        if (gameWorkspace is null) return;
        gameCommsAnalysisPage = WorkspacePage("Comms stats");
        gameCommsCallsPage = WorkspacePage("Callouts");
        gameWorkspace.TabPages.AddRange([gameCommsAnalysisPage, gameCommsCallsPage]);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        commsAnalysisStatus = AnalysisLabel("Select a transcribed game to analyze its comms.");
        layout.Controls.Add(commsAnalysisStatus, 0, 0);
        var summary = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        layout.Controls.Add(summary, 0, 1);
        commsAnalysisPlayers = NewCommsAnalysisGrid("Speaking time and callout counts by role");
        AddCommsColumns(commsAnalysisPlayers, ("Player", 140), ("Speech", 68), ("Comms share", 85), ("Fight speech", 85),
            ("Fight comms share", 110), ("Enemy callouts", 115), ("Tracking", 80), ("Objective calls", 108), ("Roam calls", 96));
        commsAnalysisPlayers.Columns[0].Frozen = true;
        commsAnalysisPlayers.Columns[4].DividerWidth = 2;
        for (int i = 1; i < commsAnalysisPlayers.Columns.Count; i++)
        {
            var column = commsAnalysisPlayers.Columns[i];
            column.DefaultCellStyle.Alignment = column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            if (i >= 5) column.DefaultCellStyle.ForeColor = column.DefaultCellStyle.SelectionForeColor = AppTheme.Accent;
            ConfigureFillColumn(column, ThemeDrawing.Px(commsAnalysisPlayers, i is 1 or 3 ? 70 : i == 4 ? 96 : 81));
        }
        commsAnalysisPlayers.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        string[] countRules = [CommsAnalysis.EnemyCountingRule, CommsAnalysis.JungleCountingRule, CommsAnalysis.ObjectiveCountingRule, CommsAnalysis.RoamCountingRule];
        for (int i = 0; i < countRules.Length; i++) commsAnalysisPlayers.Columns[i + 5].ToolTipText = countRules[i];
        summary.Controls.Add(commsAnalysisPlayers);
        historyToolTip.SetToolTip(commsAnalysisPlayers,
            "Click a callout count to see matching calls. Speaking time excludes silence; overlap and fight shares are estimates.");
        commsAnalysisPlayers.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 5 || commsCallFilter is null || commsSpeakerFilter is null || commsScopeFilter is null ||
                commsAnalysisPlayers.Rows[e.RowIndex].Tag is not CommsAnalysisPlayer player) return;
            commsCallFilter.SelectedIndex = e.ColumnIndex switch { 5 => 10, 6 => 3, 7 => 4, 8 => 5, _ => 0 };
            commsScopeFilter.SelectedIndex = e.ColumnIndex switch { 5 => 1, 7 => 4, _ => 0 };
            commsSpeakerFilter.SelectedIndex = Array.IndexOf(CommsAnalysis.Roles, player.Role) + 1;
            gameWorkspace.SelectedTab = gameCommsCallsPage;
        };
        commsAnalysisCalls = NewCommsAnalysisGrid("Detected callouts; double-click a row to open its video timestamp");
        AddCommsColumns(commsAnalysisCalls, ("Time", 95), ("Speaker", 88), ("About", 100), ("Callout type", 180), ("Callout details", 200), ("Transcript", 300));
        commsAnalysisCalls.Columns[0].Frozen = true;
        commsAnalysisCalls.Columns[5].MinimumWidth = 200;
        commsAnalysisCalls.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        commsAnalysisCalls.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
        commsAnalysisCalls.Columns[5].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        commsAnalysisCalls.CellDoubleClick += (_, e) => SeekToCommsFinding(commsAnalysisCalls, e.RowIndex);
        var callLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        callLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        callLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        callLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        callLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        commsCallFilter = new DarkComboBox { Width = 210, Margin = new Padding(0, 0, 12, 0), DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Filter callout type" };
        commsCallFilter.Items.AddRange(["All callouts", "Summoner spells", "Ultimates", "Tracking", "Objective calls", "Roam calls",
            "Missing", "Timers", "Basic abilities", "Needs review", "Summoners and ultimates"]);
        commsCallFilter.SelectedIndex = 0;
        commsCallFilter.SelectedIndexChanged += (_, _) =>
        {
            if (commsScopeFilter is not null)
            {
                if (commsCallFilter.SelectedIndex == 4) commsScopeFilter.SelectedIndex = 4;
                else if (commsScopeFilter.SelectedIndex == 4) commsScopeFilter.SelectedIndex = 0;
            }
            RenderCommsCallouts();
        };
        historyToolTip.SetToolTip(commsCallFilter, "Filter by the type of callout. Double-click a callout to play it in Overview.");
        commsSpeakerFilter = new DarkComboBox { Width = 170, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Filter callouts by speaker" };
        commsSpeakerFilter.Items.Add("All speakers");
        commsSpeakerFilter.Items.AddRange(CommsAnalysis.Roles.Select(CommsRoleName).Cast<object>().ToArray());
        commsSpeakerFilter.SelectedIndex = 0;
        commsSpeakerFilter.SelectedIndexChanged += (_, _) => RenderCommsCallouts();
        commsScopeFilter = new DarkComboBox { Width = 165, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Whose spells or actions were called" };
        commsScopeFilter.Items.AddRange(["All targets", "Enemy", "Allied teammates", "Unknown side", "Team objectives"]);
        commsScopeFilter.SelectedIndex = 0;
        commsScopeFilter.SelectedIndexChanged += (_, _) => RenderCommsCallouts();
        historyToolTip.SetToolTip(commsScopeFilter, "Enemy = opponents; Allied teammates = other or unspecified allies. The caller's own spell callouts are excluded.");
        var callFilters = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = true };
        callFilters.Controls.Add(commsCallFilter);
        callFilters.Controls.Add(commsScopeFilter);
        callFilters.Controls.Add(commsSpeakerFilter);
        commsCalloutSummary = AnalysisLabel("Select a transcribed game. Double-click a call to play it in Overview.");
        callLayout.Controls.Add(callFilters, 0, 0);
        callLayout.Controls.Add(commsCalloutSummary, 0, 1);
        callLayout.Controls.Add(commsAnalysisCalls, 0, 2);
        // Both pages keep their own controls. Switching tabs never reparents a populated grid.
        gameCommsCallsPage.Controls.Add(callLayout);
        gameCommsAnalysisPage.Controls.Add(layout);
        commsAnalysisLoading = LoadingOverlay.Attach(summary);
        calloutsLoading = LoadingOverlay.Attach(gameCommsCallsPage);
        gameWorkspace.Selected += async (_, _) =>
        {
            if (!IsCommsAnalysisView) return;
            if (commsAnalysisReport is null && commsAnalysisTranscript is not null && commsAnalysisCts is null)
                await RunCommsAnalysisAsync();
        };
        FormClosed += (_, _) => commsAnalysisCts?.Cancel();
    }

    private static DataGridView NewCommsAnalysisGrid(string name)
    {
        var grid = AnalysisGrid(name);
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        grid.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
        grid.DefaultCellStyle.NullValue = "—";
        return grid;
    }
    private static void AddCommsColumns(DataGridView grid, params (string Title, int Width)[] columns)
    {
        foreach (var column in columns) grid.Columns.Add(new DataGridViewTextBoxColumn { Name = column.Title,
            HeaderText = column.Title, Width = column.Width, MinimumWidth = 50, SortMode = DataGridViewColumnSortMode.NotSortable });
    }
    private void ResetCommsAnalysis()
    {
        commsAnalysisCts?.Cancel();
        ShowAnalysisProgress(false);
        commsAnalysisTranscript = null;
        commsAnalysisReport = null;
        commsAnalysisGame = null;
        if (commsCallFilter is not null) commsCallFilter.SelectedIndex = 0;
        if (commsSpeakerFilter is not null) commsSpeakerFilter.SelectedIndex = 0;
        if (commsScopeFilter is not null) commsScopeFilter.SelectedIndex = 0;
        foreach (var grid in new[] { commsAnalysisPlayers, commsAnalysisCalls }) grid?.Rows.Clear();
        if (commsAnalysisStatus is not null) commsAnalysisStatus.Text = "Select a transcribed game to analyze its comms.";
        if (commsCalloutSummary is not null) commsCalloutSummary.Text = "Select a transcribed game. Double-click a call to play it in Overview.";
    }
    private void SetCommsAnalysisInput(TranscriptionResult transcript, IReadOnlyDictionary<string, string>? roles,
        CommsAnalysisReport? report = null)
    {
        commsAnalysisGame = GetSelectedRecording()?.Name;
        commsAnalysisTranscript = transcript;
        commsAnalysisReport = report;
        commsAnalysisRoles = roles is null ? new Dictionary<string, string>() : new Dictionary<string, string>(roles);
        if (commsAnalysisStatus is not null) commsAnalysisStatus.Text = "Loading comms statistics…";
        if (report is not null)
        {
            RenderCommsAnalysis();
        }
        else if (IsCommsAnalysisView) _ = RunCommsAnalysisAsync();
    }
    private async Task RunCommsAnalysisAsync()
    {
        if (commsAnalysisTranscript is not { } transcript || commsAnalysisGame is not { } path ||
            GetSelectedRecording()?.Name != path || commsAnalysisCts is not null) return;
        var roles = commsAnalysisRoles;
        var settings = transcriptionSettings;
        using var cts = new CancellationTokenSource();
        commsAnalysisCts = cts;
        ShowAnalysisProgress(true);
        UpdateHistoryActions();
        if (commsAnalysisStatus is not null) commsAnalysisStatus.Text = "Analyzing saved comms and game events…";
        try
        {
            var result = await Task.Run(async () =>
            {
                return await CommsAnalysisCache.GetAsync(path, GetTranscriptOutputPath(path),
                    () => ReadTranscriptAsync(path), settings.CallDetectionEnabled,
                    cts.Token);
            }, cts.Token);
            if (result is null) return;
            if (cts.IsCancellationRequested || IsDisposed || Disposing || commsAnalysisGame != path ||
                !ReferenceEquals(transcript, commsAnalysisTranscript)) return;
            commsAnalysisReport = result;
            RenderCommsAnalysis();
            videoReview?.SetCalls(path, VideoCallTimeline.Build(result.Findings, roles,
                displayedShareChampions, VideoPortrait));
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        {
            if (cts.IsCancellationRequested || IsDisposed || Disposing || commsAnalysisGame != path) return;
            if (commsAnalysisStatus is not null) commsAnalysisStatus.Text = "Could not analyze this game: " + ex.Message;
            AppendToLog("Comms analysis: " + ex.Message);
        }
        finally
        {
            if (ReferenceEquals(commsAnalysisCts, cts))
            { commsAnalysisCts = null; if (!IsDisposed && !Disposing) ShowAnalysisProgress(false); }
            if (!IsDisposed && !Disposing)
            {
                UpdateHistoryActions();
                // A selection/role change can finish loading while the previous analysis is cancelling.
                if (IsCommsAnalysisView && commsAnalysisTranscript is not null &&
                    !ReferenceEquals(transcript, commsAnalysisTranscript) && commsAnalysisReport is null)
                    _ = RunCommsAnalysisAsync();
            }
        }
    }
    private void RenderCommsAnalysis()
    {
        if (commsAnalysisReport is not { } report || commsAnalysisPlayers is null) return;
        commsAnalysisPlayers.Rows.Clear();
        foreach (var p in report.Players)
        {
            string name = CommsRoleName(p.Role);
            if (displayedShareChampions.TryGetValue(p.Role, out string? champion)) name += " · " + champion;
            bool available = report.CallDetectionEnabled && (!CommsAnalysis.Roles.Take(5).Contains(p.Role) || p.HasSpeakerAssignment);
            int row = commsAnalysisPlayers.Rows.Add(name, CommsTime(p.Seconds), CommsPercent(p.Share), CommsTime(p.FightSeconds),
                CommsPercent(p.FightShare), available ? p.EnemyCallouts : "—", available ? p.JungleMentions?.ToString() ?? "—" : "—", available ? p.ObjectiveCalls : "—", available ? p.RoamCalls : "—");
            commsAnalysisPlayers.Rows[row].Tag = p;
            for (int column = 5; column < 9; column++)
                commsAnalysisPlayers.Rows[row].Cells[column].ToolTipText =
                    commsAnalysisPlayers.Columns[column].ToolTipText + "\nClick to show this speaker's matching callouts.";
        }
        RenderCommsCallouts();
        string timing = report.AudioToGameSeconds.HasValue
            ? "Select a call count to review those calls."
            : "Tracking uses recording time. Fight shares require game-clock timing.";
        int enemy = report.Findings.Count(f => CommsAnalysis.IsSpellCall(f) && f.Scope == "Enemy");
        commsAnalysisStatus!.Text = $"{enemy} enemy callouts · " +
            $"{report.Findings.Count(f => f.Category == "Jungle <15:00")} tracking · " +
            $"{report.Findings.Count(f => f.Category == "Objective")} objective calls · {report.Findings.Count(f => f.Category == "Roam")} roam calls.\n{timing}";
        if (!report.CallDetectionEnabled) commsAnalysisStatus.Text = "Call detection is disabled in Settings → Analysis.\n" + timing;

        commsAnalysisPlayers.ClearSelection();
    }
    private void RenderCommsCallouts()
    {
        if (commsAnalysisCalls is null) return;
        commsAnalysisCalls.Rows.Clear();
        if (commsAnalysisReport is { CallDetectionEnabled: false })
        {
            if (commsCalloutSummary is not null) commsCalloutSummary.Text = "Call detection is disabled. Enable it in Settings → Analysis to detect calls.";
            return;
        }
        string filter = commsCallFilter?.SelectedIndex switch
        {
            1 => "Summoner", 2 => "Ultimate", 3 => "Jungle <15:00", 4 => "Objective", 5 => "Roam",
            6 => "Missing", 7 => "Timers", 8 => "Ability", 9 => "Needs review", 10 => "Summoners and ultimates",
            _ => ""
        };
        int speakerIndex = commsSpeakerFilter?.SelectedIndex ?? 0;
        string? speaker = speakerIndex > 0 ? CommsAnalysis.Roles[speakerIndex - 1] : null;
        string targetScope = commsScopeFilter?.SelectedIndex switch { 1 => "Enemy", 2 => "Ally", 3 => "Unknown", 4 => "Team", _ => "" };
        foreach (var f in commsAnalysisReport?.Findings ?? [])
        {
            if (!CommsAnalysis.MatchesFilter(f, filter)) continue;
            if (targetScope.Length > 0 && f.Scope != targetScope) continue;
            if (speaker is not null && f.Role != speaker) continue;
            string at = f.GameSeconds is >= 0 ? CommsTime(f.GameSeconds) : "A " + CommsTime(f.AudioSeconds);
            string topic = f.CallKind == "missing_warning" ? "Missing" : CommsAnalysis.TopicName(f.Category);
            if (f.Uncertain) topic = "Check · " + topic;
            int row = commsAnalysisCalls.Rows.Add(at, CommsRoleName(f.Role), CommsAnalysis.ScopeName(f.Scope),
                topic, f.Subject, f.Text);
            commsAnalysisCalls.Rows[row].Tag = f;
            foreach (DataGridViewCell cell in commsAnalysisCalls.Rows[row].Cells)
                cell.ToolTipText = (f.GameSeconds is >= 0 ? "Game time" : "Audio time (A)") + " · " + topic + "\n" + f.Text + "\n\n" + f.Evidence;
        }
        commsAnalysisCalls.ClearSelection();
        if (commsCalloutSummary is not null)
        {
            string scope = speaker is not null ? CommsRoleName(speaker) + " · " : "All speakers · ";
            string type = filter.Length > 0 ? CommsAnalysis.TopicName(filter) : "all callout types";
            if (targetScope.Length > 0) type = CommsAnalysis.ScopeName(targetScope) + " · " + type;
            string rule = filter switch { "Summoner" => CommsAnalysis.SummonerCountingRule,
                "Ultimate" => CommsAnalysis.UltimateCountingRule, "Jungle <15:00" => CommsAnalysis.JungleCountingRule,
                "Objective" => CommsAnalysis.ObjectiveCountingRule, "Roam" => CommsAnalysis.RoamCountingRule,
                "Missing" => "Includes players and lanes reported missing or out of vision, including the enemy jungler.",
                "Timers" => "Includes game-clock times, countdowns and estimates for spells, abilities and epic objectives.",
                "Ability" => "Includes Q, W, E and Hexflash. The caller’s own abilities are excluded.",
                "Needs review" => "Check the transcript and target. Hover over a row for the reason, or double-click to play it.",
                "Summoners and ultimates" => CommsAnalysis.EnemyCountingRule,
                _ => "Counts describe what was said. Double-click a row to play the callout in Overview." };
            string result = speaker is not null && CommsAnalysis.Roles.Take(5).Contains(speaker) &&
                    commsAnalysisReport?.Players.Any(p => p.Role == speaker && p.HasSpeakerAssignment) != true
                    ? "unavailable — no confident speaker assignment" : $"{commsAnalysisCalls.Rows.Count} detected";
            commsCalloutSummary.Text = $"{scope}{type}: {result}.\n{rule}";
        }
    }
    private void SeekToCommsFinding(DataGridView grid, int row)
    { if (row >= 0 && grid.Rows[row].Tag is CommsAnalysisFinding finding) SeekToAnalysisAudio(finding.AudioSeconds); }
    private void SeekToAnalysisAudio(double seconds)
    {
        if (commsAnalysisGame != GetSelectedRecording()?.Name || videoReview?.HasVideo != true) return;
        if (gameWorkspace is not null) gameWorkspace.SelectedIndex = 0;
        videoReview.SeekToComms(seconds);
    }
    private static string CommsRoleName(string role) => role switch { "adc" => "ADC", "unknown" => "Unassigned", "overlap" => "Overlap", _ => char.ToUpperInvariant(role[0]) + role[1..] };
    private static string CommsPercent(double? value) => value.HasValue ? $"{value:F1}%" : "—";
    private static string CommsTime(double? seconds) => seconds is double s && double.IsFinite(s) && s >= 0 ? $"{(int)(s / 60):00}:{s % 60:00.0}" : "—";

    private IReadOnlyDictionary<string, string> displayedShareChampions = new Dictionary<string, string>();

    private void ClearCommsShares()
    {
        ResetCommsAnalysis();
        displayedShareChampions = new Dictionary<string, string>();
    }

    private void UpdateCommsShares(TranscriptionResult? transcript, IReadOnlyDictionary<string, string>? roles,
        IReadOnlyDictionary<string, string> champions, CommsAnalysisReport? report = null)
    {
        ClearCommsShares();
        if (transcript is null) return;
        displayedShareChampions = new Dictionary<string, string>(champions);
        SetCommsAnalysisInput(transcript, roles, report);
    }
}
