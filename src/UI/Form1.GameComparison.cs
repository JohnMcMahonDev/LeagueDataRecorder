using System.Data;

namespace League_Data_Recorder;

public partial class Form1
{
    private TabPage analysisComparisonPage = null!;
    private ComboBox comparisonCurrent = null!, comparisonPrevious = null!, comparisonScope = null!;
    private DarkTranscriptGrid comparisonGrid = null!;
    private Label comparisonHint = null!;
    private bool updatingComparison;
    private sealed record TeamAverageChoice
    { public override string ToString() => "Team average (other filtered games)"; }
    private sealed record GameComparisonChoice(AnalysisTeamGame Game)
    {
        public override string ToString() => $"{Game.PlayedAt:g} · vs {Game.OpponentName} · {Game.GameId}";
    }
    private static string SecondsLabel(double? seconds) => seconds is double s ? $"{s:0.0}s" : "—";
    private static string TeamChoiceSide(IEnumerable<AnalysisTeamGame> games)
    {
        var sides = games.Select(g => g.IsPlayerTeam).Distinct().ToArray();
        return sides.Length != 1 ? "Mixed sides" : sides[0] == true ? "Ally" : sides[0] == false ? "Enemy" : "Unknown side";
    }
    private void ConfigureTeamChoiceColors()
    {
        analysisTeamCombo.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || analysisTeamCombo.Items[e.Index] is not AnalysisChoice choice) return;
            Color color = choice.Side == "Ally" ? AppTheme.Success : choice.Side == "Enemy" ? AppTheme.Error : AppTheme.Muted;
            using var brush = new SolidBrush((e.State & DrawItemState.Selected) != 0 ? AppTheme.Selection : analysisTeamCombo.BackColor);
            e.Graphics.FillRectangle(brush, e.Bounds);
            var rect = Rectangle.Inflate(e.Bounds, -7, 0);
            string label = choice.Name + (choice.Side.Length > 0 ? " · " + choice.Side : "");
            TextRenderer.DrawText(e.Graphics, label, e.Font ?? analysisTeamCombo.Font, rect, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
    }
    private void InitializeGameComparison()
    {
        analysisComparisonPage = WorkspacePage("Compare games");
        analysisWorkspace.TabPages.Add(analysisComparisonPage);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        comparisonPrevious = AnalysisCombo("Comparison baseline"); comparisonCurrent = AnalysisCombo("Current game");
        layout.Controls.Add(AnalysisLabel("Compare against"), 0, 0);
        layout.Controls.Add(AnalysisLabel("Current game"), 1, 0);
        layout.Controls.Add(comparisonPrevious, 0, 1); layout.Controls.Add(comparisonCurrent, 1, 1);
        var options = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 162));
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        comparisonScope = AnalysisCombo("Compare stats for", emphasized: true);
        comparisonScope.Items.AddRange(new[] { "Team" }.Concat(LaneMatchups.Roles).Append("All stats").ToArray());
        comparisonScope.SelectedIndex = 0;
        comparisonHint = AnalysisLabel("Change = current − baseline");
        comparisonHint.AutoEllipsis = true;
        options.Controls.Add(AnalysisLabel("Compare role", true), 0, 0);
        options.Controls.Add(comparisonScope, 1, 0);
        options.Controls.Add(comparisonHint, 2, 0);
        layout.Controls.Add(options, 0, 2); layout.SetColumnSpan(options, 2);
        comparisonGrid = AnalysisGrid("Individual game comparison");
        layout.Controls.Add(comparisonGrid, 0, 3); layout.SetColumnSpan(comparisonGrid, 2);
        analysisComparisonPage.Controls.Add(layout);
        comparisonCurrent.SelectedIndexChanged += (_, _) => RenderGameComparison();
        comparisonPrevious.SelectedIndexChanged += (_, _) => RenderGameComparison();
        comparisonScope.SelectedIndexChanged += (_, _) => RenderGameComparison();
    }
    private void UpdateGameComparisonChoices()
    {
        string? current = (comparisonCurrent.SelectedItem as GameComparisonChoice)?.Game.GameId;
        string? previous = (comparisonPrevious.SelectedItem as GameComparisonChoice)?.Game.GameId;
        bool average = comparisonPrevious.SelectedItem is TeamAverageChoice;
        var choices = analysisFilteredGames.OrderByDescending(g => g.PlayedAt).ThenByDescending(g => g.GameId)
            .DistinctBy(g => g.GameId).Select(g => new GameComparisonChoice(g)).ToArray();
        updatingComparison = true;
        try
        {
            comparisonCurrent.Items.Clear(); comparisonPrevious.Items.Clear();
            var averageChoice = new TeamAverageChoice();
            comparisonPrevious.Items.Add(averageChoice);
            comparisonCurrent.Items.AddRange(choices); comparisonPrevious.Items.AddRange(choices);
            if (choices.Length > 0)
            {
                comparisonCurrent.SelectedItem = choices.FirstOrDefault(c => c.Game.GameId == current) ?? choices[0];
                comparisonPrevious.SelectedItem = average ? averageChoice :
                    (object?)choices.FirstOrDefault(c => c.Game.GameId == previous) ?? choices.ElementAtOrDefault(1) ?? (object)averageChoice;
            }
        }
        finally { updatingComparison = false; }
        RenderGameComparison();
    }
    private void RenderGameComparison()
    {
        if (updatingComparison) return;
        var current = (comparisonCurrent.SelectedItem as GameComparisonChoice)?.Game;
        var previous = (comparisonPrevious.SelectedItem as GameComparisonChoice)?.Game;
        bool average = comparisonPrevious.SelectedItem is TeamAverageChoice;
        var baseline = average && current is not null ? GameAnalysis.ComparisonAverageGames(analysisFilteredGames, current)
            : previous is null ? [] : new List<AnalysisTeamGame> { previous };
        comparisonHint.Text = average ? $"Change vs. average of {baseline.Count} other games" : "Change vs. previous game";
        historyToolTip.SetToolTip(comparisonHint, "Positive lane differences favor the selected team. A dash indicates missing data.");
        string scope = comparisonScope.Text;
        bool showAll = scope == "All stats";
        var table = new DataTable();
        foreach (string name in new[] { "Scope", "Metric", "Baseline", "Current", "Change" }) table.Columns.Add(name);
        string Format(double? n, bool percent) => n is double value ? value.ToString(percent ? "P1" : "0.0") : "—";
        void Row(string section, string metric, double? a, double? b, bool percent = false)
        {
            if (!showAll && section != scope) return;
            string delta = a.HasValue && b.HasValue ? percent ? $"{(b - a) * 100:+0.0;-0.0;0.0} pp"
                : $"{b - a:+0.0;-0.0;0.0}" : "—";
            table.Rows.Add(section, metric, Format(a, percent), Format(b, percent), delta);
        }
        double? Team(AnalysisTeamGame? g, Func<AnalysisPlayerGame, double?> stat) => g is null || g.Players.Any(p => !stat(p).HasValue)
            ? null : g.Players.Sum(p => stat(p));
        double? Prep(AnalysisTeamGame? g) => g is null ? null : GameAnalysis.Average(g.Preparation.Windows.Select(w => w.LeadSeconds));
        double? Base(Func<AnalysisTeamGame, double?> stat) => GameAnalysis.Average(baseline.Select(stat));
        Row("Team", "Duration (min)", Base(g => g.Minutes), current?.Minutes);
        Row("Team", "Kills", Base(g => Team(g, p => p.Kills)), Team(current, p => p.Kills));
        Row("Team", "Deaths", Base(g => Team(g, p => p.Deaths)), Team(current, p => p.Deaths));
        Row("Team", "Gold", Base(g => Team(g, p => p.Gold)), Team(current, p => p.Gold));
        Row("Team", "Gold Δ @15", Base(g => g.Moments.Gold15), current?.Moments.Gold15);
        Row("Team", "Prep lead time (s)",
            GameAnalysis.Average(baseline.SelectMany(g => g.Preparation.Windows).Select(w => w.LeadSeconds)), Prep(current));
        Row("Team", "Outlook", Base(g => g.Outlook), current?.Outlook);
        foreach (string role in LaneMatchups.Roles)
        {
            if (!showAll && role != scope) continue;
            var a = GameAnalysis.RoleRow(baseline, role);
            var b = current is null ? null : GameAnalysis.RoleRow([current], role);
            string Identity(AnalysisTeamGame? g)
            {
                var people = g?.Players.Where(p => p.Role == role).ToArray();
                var player = people?.Length == 1 ? people[0] : null;
                return player is null ? "—" : player.Name + " · " + player.Champion;
            }
            table.Rows.Add(role, "Player / champion", average ? a is null ? "—" : $"Role average · {a.Games} games"
                : Identity(previous), Identity(current), "");
            foreach (var metric in new (string Name, Func<AnalysisStatRow, double?> Value, bool Percent)[]
            {
                ("KP %", r => r.KillParticipation, true), ("Kills", r => r.Kills, false),
                ("Deaths", r => r.Deaths, false), ("Assists", r => r.Assists, false), ("KDA", r => r.Kda, false),
                ("Damage / gold", r => r.DamagePerGold, false), ("Gank deaths", r => r.GankDeaths, false), ("Picked off", r => r.Picks, false),
                ("Solo deaths", r => r.SoloDeaths, false),
                ("CS/min", r => r.CsPerMinute, false), ("Damage/min", r => r.DamagePerMinute, false),
                ("Taken/min", r => r.TakenPerMinute, false), ("Gold/min", r => r.GoldPerMinute, false),
                ("Vision/min", r => r.VisionPerMinute, false),
                ("Gold Δ @10", r => r.GoldDiff10, false), ("CS Δ @10", r => r.CsDiff10, false), ("XP Δ @10", r => r.XpDiff10, false),
                ("Gold Δ @15", r => r.GoldDiff15, false), ("CS Δ @15", r => r.CsDiff15, false), ("XP Δ @15", r => r.XpDiff15, false),
                ("Comms share", r => r.CommsShare, true), ("Tracking calls", r => r.Tracking, false),
                ("Objective calls", r => r.ObjectiveCalls, false), ("Roam calls", r => r.RoamCalls, false),
                ("Summoner spell calls", r => r.SummonerCallouts, false), ("Ultimate calls", r => r.UltimateCallouts, false),
                ("Fight comms share", r => r.FightCommsShare, true)
            }) Row(role, metric.Name, a is null ? null : metric.Value(a), b is null ? null : metric.Value(b), metric.Percent);
        }
        comparisonGrid.DataSource = table;
        comparisonGrid.Columns["Baseline"]!.HeaderText = average ? "Team average" : "Previous";
        comparisonGrid.Columns["Scope"]!.Width = 84;
        comparisonGrid.Columns["Scope"]!.Visible = showAll;
        ConfigureFillColumn(comparisonGrid.Columns["Metric"]!, 196);
        foreach (string c in new[] { "Baseline", "Current", "Change" })
        {
            var column = comparisonGrid.Columns[c]!;
            ConfigureFillColumn(column, 102);
            column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        }
    }
}
