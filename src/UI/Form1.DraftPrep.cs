using System.Diagnostics;

namespace League_Data_Recorder;

public partial class Form1
{
    private ComboBox draftTeam = null!;
    private sealed record DraftCard(ComboBox Player, DraftPickButton Pick, Label Record, Label SoloRecord, Label PublicRecord);
    private sealed record DraftSlot(string Role, DraftCard Ally, DraftCard Enemy, Label Matchup, Panel MatchupLine, Label ScrimMatchup,
        LinkLabel StatsLink)
    {
        internal ComboBox AllyPlayer => Ally.Player;
        internal DraftPickButton AllyPick => Ally.Pick;
        internal ComboBox EnemyPlayer => Enemy.Player;
        internal DraftPickButton EnemyPick => Enemy.Pick;
    }
    private sealed record DraftPlayerChoice(AnalysisPlayerGame? Player, string? Imported = null)
    {
        public override string ToString() => Imported ?? Player?.Name ?? "Any player · team history";
    }
    private readonly List<DraftSlot> slots = [];
    private readonly Dictionary<(string Role, string Pick, string Opponent), PublicLane> publicLanes = new();
    private readonly Dictionary<(string Carry, string Support), DraftWinRate> draftDuos = new();
    private readonly Dictionary<(string Region, string Account), PublicPlayer> draftProfiles = new();
    private readonly Dictionary<string, string> draftAllyAccounts = new(StringComparer.OrdinalIgnoreCase);
    private PublicPlayer[] scoutedPlayers = [], importedAllies = [], importedEnemies = [];
    private string? scoutedRegion, importedAllyRegion, importedEnemyRegion, rosterTeam;
    private CancellationTokenSource? scoutRequest, draftEstimateRequest;
    private Label scoutStatus = null!, draftNote = null!, draftSummary = null!;
    private Button draftEstimateButton = null!, pinDraft = null!, restoreDraft = null!;
    private Panel draftScroll = null!;
    private DraftSynergyLinks draftSynergies = null!;
    private TableLayoutPanel draftBreakdown = null!, draftOddsBar = null!;
    private Label draftResultTitle = null!, draftCoverage = null!, draftRisk = null!, draftStrength = null!, draftOnly = null!;
    private readonly Dictionary<DraftFactor, (string Label, TeamStatTile Tile)> draftFactors = new();
    private DraftEstimate? displayedEstimate;
    private sealed record DraftPin(string Context, string[] Picks, DraftLane[] Lanes, DraftEstimate Estimate);
    private DraftPin? restoredDraft;
    private DraftPin? pinnedDraft;
    private string? draftEstimatedFor, draftLoadingFor;
    private AnalysisPlayerGame[] draftAllies = [];
    private TextBox scoutRoster = null!;
    private DarkTranscriptGrid scoutingGrid = null!;
    private bool changingDraft;
    private AnalysisDataset draftDataset = new();
    private int draftLoadVersion;
    private TabPage draftTab = null!;

    private void OpenStats(string? url)
    {
        if (url == null)
        {
            MessageBox.Show(this, "Choose a known champion or a full Riot ID (name#tag) first.", "OP.GG");
            return;
        }
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Recovery("Browser unavailable", ex.Message, "Retry", () => OpenStats(url)); }
    }

    private void AddStatsLinks(TableLayoutPanel player, TableLayoutPanel champ)
    {
        static string Selected(DataGridView grid, string col) => grid.CurrentRow?.Cells[col].Value as string ?? "";
        void ActionButton(TableLayoutPanel heading, string text, int width, Func<string?> url)
        {
            int column = heading.ColumnCount++;
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            var link = WorkspaceButton(text, width - 8);
            link.Click += (_, _) => OpenStats(url());
            heading.Controls.Add(link, column, 0);
        }
        ActionButton(player, "OP.GG profile", 130, () => OpGg.Player(Selected(analysisPlayersGrid, "Name"), GlobalRegion));
        ActionButton(champ, "Champion stats", 142, () => OpGg.Champion(Selected(analysisChampionsGrid, "Name"),
            Selected(analysisChampionsGrid, "Role"), region: GlobalRegion));
        ActionButton(champ, "Matchup stats", 132, () => OpGg.Champion(Selected(analysisChampionsGrid, "Name"),
            Selected(analysisMatchupsGrid, "Role"), Selected(analysisMatchupsGrid, "Name"), GlobalRegion));
    }

    private void InitializeDraftWorkspace()
    {
        draftTab = WorkspacePage("Draft prep");
        tabControl1.TabPages.Add(draftTab);
        var button = WorkspaceButton("Draft prep", 108);
        button.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        navigationLayout.Controls.Add(button, 4, 0);
        button.Click += (_, _) => tabControl1.SelectedTab = draftTab;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new(12, 6, 12, 6) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        draftTab.Controls.Add(root);

        var pages = WorkspaceView();
        var draft = WorkspacePage("Draft board");
        var scout = WorkspacePage("Scouting");
        pages.TabPages.AddRange([draft, scout]);
        var teamRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
        teamRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 290));
        teamRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        teamRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        teamRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
        teamRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        teamRow.Controls.Add(SectionNavigation(pages, (draft, "Draft board"), (scout, "Scouting")), 0, 0);
        draftTeam = AnalysisCombo("Recorded scrim team", emphasized: true);
        draftTeam.Margin = new Padding(0, 2, 10, 0);
        var reload = WorkspaceButton("Reload scrims", 140);
        var caption = AnalysisLabel("Scrim team", true);
        caption.Margin = new Padding(0, 0, 4, 10);
        teamRow.Controls.Add(caption, 1, 0);
        teamRow.Controls.Add(draftTeam, 2, 0);
        teamRow.Controls.Add(reload, 3, 0);
        root.Controls.Add(teamRow, 0, 0);
        root.Controls.Add(pages, 0, 1);
        draftNote = AnalysisLabel("");
        draftNote.AutoEllipsis = true;
        root.Controls.Add(draftNote, 0, 2);
        BuildDraftBoard(draft);
        BuildPublicScouting(scout, () => pages.SelectedTab = draft);
        pages.SelectedIndexChanged += (_, _) => draftNote.Visible = pages.SelectedTab == draft;

        draftTeam.SelectedIndexChanged += (_, _) => PopulateDraft();
        async Task LoadDraftAsync(bool onlyIfChanged = false)
        {
            if (movingRecording || shuttingDownServices) return;
            int version = ++draftLoadVersion;
            string folder = folderTextBox.Text.Trim(), recordings = SharingRecordingsRoot();
            var token = backgroundServices.Token;
            try
            {
                var stamp = await Task.Run(() => RecordingCatalog.Stamp(recordings, true, token), token);
                if (IsDisposed || version != draftLoadVersion || folder != folderTextBox.Text.Trim()) return;
                if (onlyIfChanged && draftStamp == stamp) return;
                draftNote.Text = "Loading scrims…";
                reload.Enabled = false;
                var data = await Task.Run(() => GameAnalysis.Load(folder, backgroundServices.Token));
                if (IsDisposed || version != draftLoadVersion || folder != folderTextBox.Text.Trim()) return;
                data.Games.RemoveAll(g => !DraftWinEstimate.IsScrim(g));
                draftDataset = data;
                tabControl1.BufferNextPaint();
                UpdateDraftTeams();
                draftStamp = stamp;
            }
            catch (OperationCanceledException) when (shuttingDownServices) { }
            catch (Exception ex)
            {
                if (!IsDisposed && version == draftLoadVersion)
                {
                    draftStamp = null;
                    draftDataset = new();
                    UpdateDraftTeams();
                    draftNote.Text = "Could not load scrims. " + ex.Message;
                }
            }
            finally { if (!IsDisposed && version == draftLoadVersion) reload.Enabled = true; }
        }

        reload.Click += async (_, _) => await LoadDraftAsync();
        tabControl1.Selected += async (_, _) =>
        {
            StyleMainNavigation(button, tabControl1.SelectedTab == draftTab);
            if (tabControl1.SelectedTab == draftTab) await LoadDraftAsync(onlyIfChanged: true);
        };
        regionBox.SelectedIndexChanged += (_, _) =>
        {
            CheckScoutingRegion();
            EvaluateDraft();
        };
        EvaluateDraft();
    }

    private void UpdateDraftTeams()
    {
        pinnedDraft = restoredDraft = null;
        draftEstimatedFor = null;
        changingDraft = true;
        try
        {
            var choices = draftDataset.Games.GroupBy(g => g.TeamKey).OrderByDescending(g => g.Count())
                .Select(g => new AnalysisChoice(g.Key, g.First().TeamName)).ToArray();
            if (choices.Length == 0) choices = [new AnalysisChoice("", "No scrims · use Scouting")];
            string previous = AnalysisSelectedKey(draftTeam);
            draftTeam.Items.Clear();
            draftTeam.Items.AddRange(choices);
            draftTeam.SelectedItem = choices.FirstOrDefault(t => t.Key == previous) ??
                choices.FirstOrDefault(t => t.Name.Equals(allyTeamTextBox.Text, StringComparison.OrdinalIgnoreCase)) ??
                choices.FirstOrDefault();
        }
        finally { changingDraft = false; }
        PopulateDraft();
    }

    private void PopulateDraft(IReadOnlyDictionary<string, PublicPlayer>? assigned = null)
    {
        if (changingDraft) return;
        changingDraft = true;
        try
        {
            string team = AnalysisSelectedKey(draftTeam);
            if (!string.IsNullOrEmpty(rosterTeam) && team != rosterTeam)
            {
                importedAllies = [];
                importedAllyRegion = null;
            }
            rosterTeam = team;
            draftAllies = DraftResearch.Allies(draftDataset.Games, team);
            draftAllyAccounts.Clear();
            foreach (var player in draftAllies.OrderByDescending(p => p.Game.PlayedAt))
                if (OpGg.Roster(player.Account).FirstOrDefault() is { } account)
                    draftAllyAccounts.TryAdd(player.Identity, account);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var slot in slots)
            {
                var box = slot.AllyPlayer;
                var previous = box.SelectedItem as DraftPlayerChoice;
                var local = draftAllies.Where(p => p.Role == slot.Role && p.Identity.Length > 0)
                    .GroupBy(p => p.Identity, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(p => p.Game.PlayedAt))
                    .Select(g => g.MaxBy(p => p.Game.PlayedAt) ?? g.First()).ToArray();
                var options = importedAllies.Select(profile =>
                    new DraftPlayerChoice(local.FirstOrDefault(p => string.Equals(draftAllyAccounts.GetValueOrDefault(p.Identity),
                        profile.Account, StringComparison.OrdinalIgnoreCase)), profile.Account)).ToList();
                options.AddRange(local.Where(p => !options.Any(o => o.Player == p)).Select(p => new DraftPlayerChoice(p)));
                DraftPlayerChoice? selected;
                if (assigned != null)
                    selected = assigned.TryGetValue(slot.Role, out var p) ? options.FirstOrDefault(o => o.Imported == p.Account) : null;
                else if (box.Tag as string == team && previous != null)
                    selected = options.FirstOrDefault(o => previous.Imported != null ? o.Imported == previous.Imported :
                        previous.Player != null && o.Player?.Identity == previous.Player.Identity);
                else selected = options.FirstOrDefault(o => o.Player != null && !used.Contains(o.Player.Identity));
                if (selected?.Player is { } player) used.Add(player.Identity);
                box.BeginUpdate();
                box.Items.Clear();
                box.Items.Add(new DraftPlayerChoice(null));
                box.Items.AddRange(options.ToArray());
                box.SelectedIndex = selected == null ? 0 : options.IndexOf(selected) + 1;
                box.Tag = team;
                box.EndUpdate();
                if (slot.EnemyPlayer.Items.Count == 0)
                {
                    slot.EnemyPlayer.Items.Add("Unassigned");
                    slot.EnemyPlayer.SelectedIndex = 0;
                }
            }
        }
        finally { changingDraft = false; }
        EvaluateDraft();
    }

    private Image? DraftPortrait(string name)
    {
        if (name.Length == 0) return null;
        var icon = GetAnalysisChampionIcon(name);
        return ReferenceEquals(icon, analysisMissingChampionIcon) ? null : icon;
    }

    private void ChooseDraftChampion(string role, bool enemy)
    {
        var slot = slots.First(s => s.Role == role);
        var button = enemy ? slot.EnemyPick : slot.AllyPick;
        var lane = (restoredDraft?.Lanes ?? ReadDraft()).First(l => l.Role == role);
        var player = enemy ? lane.EnemyPlayer : lane.AllyPublic;
        var pool = new Dictionary<string, string>();
        if (!enemy)
        {
            var history = draftAllies.Where(p => p.Role == role &&
                (lane.AllyPlayer == null || p.Identity == lane.AllyPlayer.Identity));
            foreach (var group in history.GroupBy(p => OpGg.Slug(AnalysisChampionDisplayName(p.Champion))))
                if (DraftWinEstimate.Record(group) is { } r) pool[group.Key] = $"S {r.Wins}–{r.Games-r.Wins}";
        }
        foreach (var main in player?.Champions ?? [])
            pool.TryAdd(OpGg.Slug(main.Name), $"R {main.Record.Wins}–{main.Record.Games-main.Record.Wins}");
        var names = analysisChampionDisplayNames.Values.Concat(DraftChampion.Catalog.Select(c => c.Name))
            .Concat(draftAllies.SelectMany(p => new[] { p.Champion, p.OpponentChampion }).Select(AnalysisChampionDisplayName))
            .Concat(player?.Champions.Select(c => DraftChampion.Display(c.Name)) ?? [])
            .Where(n => OpGg.Slug(n) is { Length: > 0 } k && k != "unknown").DistinctBy(OpGg.Slug);
        var options = names.Select(name =>
        {
            string key = OpGg.Slug(name);
            bool current = key == OpGg.Slug(button.Text);
            var own = slots.FirstOrDefault(s => OpGg.Slug((enemy ? s.EnemyPick : s.AllyPick).Text) == key);
            bool locked = slots.Any(s => OpGg.Slug((enemy ? s.AllyPick : s.EnemyPick).Text) == key);
            bool onRole = DraftChampion.Find(name)?.Fits(role) == true || publicLanes.ContainsKey((role, key, ""));
            string hint = current ? "Selected" : locked ? "Taken" : own != null ? "Swap " + own.Role :
                pool.GetValueOrDefault(key, onRole ? role : "");
            return new DraftOption(name, onRole, pool.ContainsKey(key), current, locked, hint);
        }).ToArray();
        using var dialog = new DraftPicker($"{(enemy ? "Enemy" : "Ally")} · {role}   |   S = scrims   R = ranked", role, options, DraftPortrait);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Choice is not { } choice || choice == button.Text) return;
        if (choice.Length > 0)
        {
            var other = slots.Select(s => enemy ? s.EnemyPick : s.AllyPick)
                .FirstOrDefault(b => b != button && OpGg.Slug(b.Text) == OpGg.Slug(choice));
            if (other != null) other.Text = button.Text;
        }
        button.Text = choice;
        EvaluateDraft();
    }

    private (string Region, string? Account) AllyAccount(DraftSlot slot)
    {
        var selected = slot.AllyPlayer.SelectedItem as DraftPlayerChoice;
        if (selected?.Imported != null) return (importedAllyRegion ?? GlobalRegion, selected.Imported);
        return (GlobalRegion, selected?.Player is not { } p ? null : draftAllyAccounts.GetValueOrDefault(p.Identity));
    }

    private DraftLane[] ReadDraft() => slots.Select(slot =>
    {
        string a = OpGg.Slug(slot.AllyPick.Text), b = OpGg.Slug(slot.EnemyPick.Text);
        PublicLane? Data(string key, string other, bool enemy)
        {
            var data = publicLanes.GetValueOrDefault((slot.Role, key, other)) ??
                publicLanes.GetValueOrDefault((slot.Role, key, ""));
            if (slot.Role != "ADC") return data;
            var support = slots.Single(s => s.Role == "Support");
            string partner = OpGg.Slug((enemy ? support.EnemyPick : support.AllyPick).Text);
            return draftDuos.TryGetValue((key, partner), out var duo)
                ? (data ?? new PublicLane(null, null, "")) with { Duo = duo } : data;
        }
        var enemyPlayer = importedEnemies.FirstOrDefault(p => p.Account == slot.EnemyPlayer.SelectedItem as string);
        var ally = slot.AllyPlayer.SelectedItem as DraftPlayerChoice;
        var (region, account) = AllyAccount(slot);
        var profile = account == null ? null : draftProfiles.GetValueOrDefault((region, account.ToUpperInvariant()));
        return new DraftLane(slot.Role, slot.AllyPick.Text, slot.EnemyPick.Text, ally?.Player, enemyPlayer,
            Data(a, b, false), Data(b, "", true), profile);
    }).ToArray();

    private string DraftContext() => System.Text.Json.JsonSerializer.Serialize(
        new[] { AnalysisSelectedKey(draftTeam), GlobalRegion, importedAllyRegion, importedEnemyRegion }.Concat(slots.SelectMany(s =>
            new[] { (s.AllyPlayer.SelectedItem as DraftPlayerChoice)?.Player?.Identity, AllyAccount(s).Account, s.EnemyPlayer.SelectedItem as string })));

    private string[] BoardPicks() => slots.SelectMany(s => new[] { s.AllyPick.Text, s.EnemyPick.Text }).ToArray();
    private string DraftKey() => DraftContext() + System.Text.Json.JsonSerializer.Serialize(BoardPicks());
    private void SetBoard(string[]? values)
    {
        int i = 0;
        foreach (var slot in slots)
        {
            slot.AllyPick.Text = values == null ? "" : values[i++];
            slot.EnemyPick.Text = values == null ? "" : values[i++];
        }
        EvaluateDraft();
    }

    private bool DraftDuplicates()
    {
        var picks = BoardPicks().Select(OpGg.Slug).Where(k => k.Length > 0).ToArray();
        var identities = slots.Select(s => (s.AllyPlayer.SelectedItem as DraftPlayerChoice)?.Player?.Identity).OfType<string>().ToArray();
        var ids = slots.Select(AllyAccount).Concat(slots.Select(s => (Region: importedEnemyRegion ?? GlobalRegion,
            Account: s.EnemyPlayer.SelectedItem as string))).Where(p => p.Account?.Contains('#') == true)
            .Select(p => $"{p.Region}/{p.Account}").ToArray();
        return picks.Length != picks.Distinct().Count() || ids.Length != ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() ||
            identities.Length != identities.Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    private void EvaluateDraft()
    {
        if (changingDraft || draftEstimateButton == null || scoutRoster == null || slots.Count != 5) return;
        string key = DraftKey();
        int picks = BoardPicks().Count(n => n.Length > 0);
        bool duplicates = DraftDuplicates();
        if (draftLoadingFor != key) draftEstimateRequest?.Cancel();
        if (pinnedDraft != null && pinnedDraft.Context != DraftContext()) pinnedDraft = null;
        if (draftEstimatedFor != key || duplicates)
        {
            draftEstimatedFor = null;
            restoredDraft = null;
        }
        var draft = restoredDraft?.Lanes ?? ReadDraft();
        bool loading = draftLoadingFor == key && draftEstimateRequest is { IsCancellationRequested: false };
        bool complete = picks == 10;
        var estimate = restoredDraft?.Estimate ?? DraftWinEstimate.Calculate(draft, draftAllies, AnalysisChampionDisplayName);
        displayedEstimate = !duplicates && draftEstimatedFor != null && estimate.Chance != null ? estimate : null;
        draftEstimateButton.Enabled = !duplicates && picks > 0 && draftEstimateRequest == null;
        pinDraft.Enabled = pinnedDraft != null || complete && displayedEstimate != null;
        pinDraft.Text = pinnedDraft == null ? "Pin draft" : "Unpin";
        pinDraft.AccessibleName = pinDraft.Text;
        restoreDraft.Enabled = pinnedDraft != null && !BoardPicks().SequenceEqual(pinnedDraft.Picks);
        string summary = duplicates ? "Each champion and player can appear only once." :
            loading ? "Loading OP.GG statistics…" :
            displayedEstimate?.Chance is double chance ?
                $"{(complete ? "Ally" : $"Partial · {picks}/10")} {chance:P1}   /   Enemy {1 - chance:P1}" :
            draftEstimatedFor != null ? "No usable data for these picks." :
            picks > 0 ? $"{picks}/10 picks   ·   {(complete ? "Ready to estimate" : "Draft in progress")}" :
            "Select a portrait to pick a champion";
        if (pinnedDraft != null && complete && displayedEstimate?.Chance is double now)
        {
            string delta = (100 * (now - pinnedDraft.Estimate.Chance!.Value)).ToString("+0.0;-0.0;0.0");
            summary += $"   ·   {delta} pp vs pin";
        }
        draftSummary.Text = summary;
        historyToolTip.SetToolTip(draftSummary, summary);
        draftNote.Text = displayedEstimate is { } shown ? shown.Coverage +
            (pinnedDraft != null && shown.Coverage != pinnedDraft.Estimate.Coverage ? "   ·   Data coverage differs from pin" : "") :
            $"{estimate.ScrimCount} allied scrims   ·   {(importedAllyRegion ?? GlobalRegion).ToUpperInvariant()} allies   ·   " +
            $"{(importedEnemyRegion ?? GlobalRegion).ToUpperInvariant()} enemies   ·   Scouting accepts an OP.GG multi for either team.";
        historyToolTip.SetToolTip(draftNote, draftNote.Text);
        for (int i = 0; i < slots.Count; i++) RenderDraftLane(slots[i], draft[i], estimate.LaneStats[i]);
        var links = duplicates ? [] : estimate.Synergies.Select(pair =>
            new DraftSynergyLink(Array.FindIndex(draft, l => l.Ally == pair.First), Array.FindIndex(draft, l => l.Ally == pair.Second), pair)).ToArray();
        draftSynergies.SetLinks(links);
        if (displayedEstimate != null) ShowDraftBreakdown(estimate);
        else draftBreakdown.Visible = false;
    }

    private void RenderDraftLane(DraftSlot slot, DraftLane lane, DraftLaneStats scrims)
    {
        static string Rate(DraftWinRate? record) => record is { } r ? $"{r.Rate:P0}" : "—";
        static string Detail(DraftWinRate? record) => record is { } r ? $"{r.Rate:P1} · {r.Games:N0} games" : "Unavailable";
        void Draw(DraftCard card, string pick, PublicPlayer? player, PublicLane? data, bool enemy)
        {
            card.Pick.SetPortrait(DraftPortrait(pick));
            historyToolTip.SetToolTip(card.Pick, pick.Length == 0 ? "Choose champion" : pick + " · Change, swap or clear");
            var onPick = DraftWinEstimate.OnPick(player, pick)?.Record;
            card.SoloRecord.Text = $"Solo {Rate(player?.Solo)}   ·   Ranked pick {Rate(onPick)}";
            historyToolTip.SetToolTip(card.SoloRecord, player == null ? "No ranked data. Assign a roster in Scouting or estimate with a full Riot ID." :
                $"{player.Account} · {player.Rank}\nSolo queue   {Detail(player.Solo)}\nRanked on pick   {Detail(onPick)}");
            card.PublicRecord.Text = data?.Champion is { } global ? $"Role WR {global.Rate:P1}   ·   {global.Games:N0} games" : "Role WR —";
            historyToolTip.SetToolTip(card.PublicRecord, $"OP.GG · {slot.Role} · {pick}\n{Detail(data?.Champion)}");
            if (!enemy)
            {
                card.Record.Text = lane.AllyPlayer == null ? $"Team on pick {Rate(scrims.Pick)}" :
                    $"Scrims {Rate(scrims.Player)}   ·   Pick {Rate(scrims.Pick)}";
                historyToolTip.SetToolTip(card.Record, $"Role scrims   {Detail(scrims.Player)}\nOn pick   {Detail(scrims.Pick)}");
            }
            else
            {
                card.Record.Text = player == null ? "Assign in Scouting" : player.Rank.Length > 0 ? player.Rank : "Rank unavailable";
                historyToolTip.SetToolTip(card.Record, player?.Account ?? "Load an enemy roster to include solo queue stats.");
            }
        }
        Draw(slot.Ally, lane.Ally, lane.AllyPublic, lane.AllyGlobal, false);
        Draw(slot.Enemy, lane.Enemy, lane.EnemyPlayer, lane.EnemyGlobal, true);
        var global = lane.AllyGlobal?.Matchup;
        slot.Matchup.Text = global is { } m ? $"OP.GG {m.Rate:P1} ({m.Games:N0})" : "OP.GG —";
        slot.ScrimMatchup.Text = scrims.Matchup is { } s ? $"Scrim {s.Rate:P0} ({s.Games})" : "Scrim —";
        Color Edge(DraftWinRate? r) => r?.Rate > .5 ? AppTheme.Success : r?.Rate < .5 ? AppTheme.Error : AppTheme.Muted;
        slot.Matchup.ForeColor = Edge(global);
        slot.ScrimMatchup.ForeColor = Edge(scrims.Matchup);
        slot.MatchupLine.BackColor = global == null && scrims.Matchup == null ? AppTheme.Border : Edge(global ?? scrims.Matchup);
        historyToolTip.SetToolTip(slot.Matchup, $"OP.GG · Allied win rate in this matchup\n{Detail(global)}");
        historyToolTip.SetToolTip(slot.ScrimMatchup, $"Allied scrims · Exact role matchup\n{Detail(scrims.Matchup)}");
        slot.StatsLink.Enabled = lane.Ally.Length > 0;
    }
}
