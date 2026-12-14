namespace League_Data_Recorder;

public partial class Form1
{
    private Button scoutLoad = null!, scoutUseRoster = null!;
    private DarkTranscriptGrid scoutChampions = null!;
    private Label scoutChampionHeading = null!;

    private PublicPlayer? SelectedScout => scoutingGrid.CurrentRow?.Tag as PublicPlayer;

    private void BuildPublicScouting(TabPage page, Action showDraft)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new(0, 4, 0, 0) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 38, 25, 196, 30 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 124));
        scoutRoster = new TextBox
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 5, 8, 0),
            PlaceholderText = "OP.GG multi link or up to five Riot IDs", AccessibleName = "Enemy roster"
        };
        scoutLoad = WorkspaceButton("Load roster", 116, primary: true);
        scoutLoad.Enabled = false;
        scoutLoad.Click += async (_, _) => await LoadPublicRosterAsync();
        scoutRoster.TextChanged += (_, _) =>
        {
            ClearScouting("");
            scoutLoad.Enabled = OpGg.Roster(scoutRoster.Text).Length > 0;
        };
        scoutRoster.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || !scoutLoad.Enabled) return;
            e.Handled = e.SuppressKeyPress = true;
            await LoadPublicRosterAsync();
        };
        actions.Controls.Add(scoutRoster, 0, 0);
        actions.Controls.Add(scoutLoad, 1, 0);
        layout.Controls.Add(actions, 0, 0);

        scoutStatus = AnalysisLabel("");
        scoutStatus.AutoEllipsis = true;
        layout.Controls.Add(scoutStatus, 0, 1);
        scoutingGrid = ScoutGrid("Scouted roster", ("Riot ID", 35), ("Solo queue rank", 24), ("Solo queue win %", 20), ("Solo queue role · scope", 21));
        scoutingGrid.SelectionChanged += (_, _) => UpdateScoutPicks();
        layout.Controls.Add(scoutingGrid, 0, 2);

        scoutChampionHeading = AnalysisLabel("Ranked champion pool", true);
        layout.Controls.Add(scoutChampionHeading, 0, 3);
        scoutChampions = ScoutGrid("Selected player's ranked champion pool", ("Champion", 44), ("Games", 16), ("Win %", 18), ("W–L", 22));
        scoutChampions.RowTemplate.Height = 30;
        layout.Controls.Add(scoutChampions, 0, 4);

        var assign = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Margin = new Padding(0, 6, 0, 0)
        };
        scoutUseRoster = WorkspaceButton("Assign roster to draft", 174, primary: true);
        scoutUseRoster.Enabled = false;
        scoutUseRoster.Click += (_, _) =>
        {
            var suggested = DraftResearch.SuggestEnemyLanes(scoutedPlayers);
            changingDraft = true;
            try
            {
                foreach (var slot in slots)
                    slot.EnemyPlayer.SelectedItem = suggested.TryGetValue(slot.Role, out var player) ? player.Account : "Unassigned";
            }
            finally { changingDraft = false; }
            UpdateEnemyPickLists();
            EvaluateDraft();
            showDraft();
        };
        historyToolTip.SetToolTip(scoutUseRoster, "Assign unique roles using season solo queue role shares, with recent games as a fallback.");
        assign.Controls.Add(scoutUseRoster);
        layout.Controls.Add(assign, 0, 5);
        page.Controls.Add(layout);
    }

    private static DarkTranscriptGrid ScoutGrid(string name, params (string Title, float Weight)[] columns)
    {
        var grid = AnalysisGrid(name);
        grid.AutoGenerateColumns = false;
        grid.ColumnHeadersHeight = 32;
        grid.RowTemplate.Height = 32;
        foreach (var (title, weight) in columns)
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = title, FillWeight = weight, MinimumWidth = 68, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
        return grid;
    }

    private void CheckScoutingRegion()
    {
        if (scoutRoster == null || scoutedRegion == null || scoutedRegion == OpGg.RosterRegion(scoutRoster.Text, GlobalRegion)) return;
        ClearScouting("Region changed. Reload the roster to update the profiles.");
        scoutLoad.Enabled = OpGg.Roster(scoutRoster.Text).Length > 0;
    }

    private void ClearScouting(string status)
    {
        scoutRequest?.Cancel();
        scoutRequest = null;
        scoutedPlayers = [];
        scoutedRegion = null;
        scoutingGrid.Rows.Clear();
        scoutUseRoster.Enabled = false;
        scoutStatus.Text = status;
        UpdateScoutPicks();
        PopulateScoutedPlayers();
    }

    private async Task LoadPublicRosterAsync()
    {
        string input = scoutRoster.Text;
        var ids = OpGg.Roster(input);
        if (ids.Length == 0) return;
        string region = OpGg.RosterRegion(input, GlobalRegion);
        ClearScouting($"Loading {ids.Length} profiles from OP.GG…");
        scoutedRegion = region;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(backgroundServices.Token);
        scoutRequest = request;
        scoutLoad.Enabled = false;
        try
        {
            var results = await Task.WhenAll(ids.Select(async id =>
            {
                try { return (Id: id, Player: await OpGgDraftStats.PlayerAsync(id, region, request.Token)); }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("OP.GG profile lookup failed. " + ex.Message);
                    return (Id: id, Player: (PublicPlayer?)null);
                }
            }));
            if (IsDisposed || scoutRequest != request || request.IsCancellationRequested) return;
            if (region != OpGg.RosterRegion(scoutRoster.Text, GlobalRegion))
            {
                CheckScoutingRegion();
                return;
            }

            scoutedPlayers = results.Select(r => r.Player).OfType<PublicPlayer>().ToArray();
            var suggested = DraftResearch.SuggestEnemyLanes(scoutedPlayers);
            foreach (var (id, player) in results)
            {
                var role = player?.Roles.FirstOrDefault();
                int totalRoles = player?.Roles.Sum(r => r.Games) ?? 0;
                string scope = player?.HasSeasonRoles == true ? "Season" : "Recent";
                string rank = player == null ? "Unavailable" : player.Rank.Length == 0 ? "Unranked" : player.Rank;
                int index = scoutingGrid.Rows.Add(id, rank, player?.Solo?.ToString() ?? "—",
                    role is null ? "—" : $"{role.Name} {role.Games:N0}/{totalRoles:N0} · {scope}");
                var row = scoutingGrid.Rows[index];
                row.Tag = player;
                if (player?.Solo is { } solo)
                    row.Cells[2].Style.ForeColor = solo.Rate > .5 ? AppTheme.Success : solo.Rate < .5 ? AppTheme.Error : AppTheme.Text;
                row.Cells[0].ToolTipText = player == null ? "Check the Riot ID and region, then reload." : id;
                string? draftRole = suggested.FirstOrDefault(pair => pair.Value.Account == id).Key;
                row.Cells[3].ToolTipText = player is { Roles.Length: > 0 }
                    ? scope + " solo queue · " + string.Join(" · ", player.Roles.Select(r => $"{r.Name} {r.Games:N0} games")) +
                        $"\nSuggested draft role · {draftRole ?? "Unassigned"}"
                    : "No ranked role counts available.";
            }
            int season = scoutedPlayers.Count(player => player.HasSeasonRoles);
            scoutStatus.Text = $"OP.GG {region.ToUpperInvariant()} · {scoutedPlayers.Length}/{ids.Length} profiles · {season} with season roles";
            scoutUseRoster.Enabled = suggested.Count > 0;
            PopulateScoutedPlayers();
            var first = scoutingGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(row => row.Tag is PublicPlayer);
            if (first is not null) scoutingGrid.CurrentCell = first.Cells[0];
            UpdateScoutPicks();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (scoutRequest == request)
            {
                scoutRequest = null;
                if (!IsDisposed) scoutLoad.Enabled = OpGg.Roster(scoutRoster.Text).Length > 0;
            }
        }
    }

    private void PopulateScoutedPlayers()
    {
        changingDraft = true;
        try
        {
            foreach (var slot in slots)
            {
                string? selected = slot.EnemyPlayer.SelectedItem as string;
                slot.EnemyPlayer.Items.Clear();
                slot.EnemyPlayer.Items.Add("Unassigned");
                slot.EnemyPlayer.Items.AddRange(scoutedPlayers.Select(p => p.Account).ToArray());
                slot.EnemyPlayer.SelectedIndex = slot.EnemyPlayer.Items.IndexOf(selected ?? "") is >= 0 and int i ? i : 0;
            }
        }
        finally { changingDraft = false; }
        UpdateEnemyPickLists();
        EvaluateDraft();
    }

    private void UpdateScoutPicks()
    {
        if (scoutChampions == null) return;
        var player = SelectedScout;
        scoutChampionHeading.Text = player is null ? "Ranked champion pool" : player.Account + " · Ranked champion pool";
        scoutChampions.Rows.Clear();
        foreach (var pick in player?.Champions ?? [])
        {
            int index = scoutChampions.Rows.Add(pick.Name, pick.Record.Games, pick.Record.Rate.ToString("P1"),
                $"{pick.Record.Wins}–{pick.Record.Games - pick.Record.Wins}");
            var row = scoutChampions.Rows[index];
            row.Tag = pick;
            row.Cells[2].Style.ForeColor = pick.Record.Rate > .5 ? AppTheme.Success :
                pick.Record.Rate < .5 ? AppTheme.Error : AppTheme.Text;
        }
        scoutChampions.CurrentCell = null;
        scoutChampions.ClearSelection();
    }
}
