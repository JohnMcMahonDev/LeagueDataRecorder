using System.Net;
using System.Text;

namespace League_Data_Recorder;

internal static class GameHtmlReport
{
    private static string H(string? value) => WebUtility.HtmlEncode(value ?? "—");
    private static string N(double? number, string format = "N0") => number?.ToString(format) ?? "—";
    private static string D(double? delta) => N(delta, "+#,0;-#,0;0");

    internal static string Build(AnalysisDataset dataset, IReadOnlyDictionary<string, string>? portraits = null)
    {
        var teams = dataset.Games.OrderBy(g => g.TeamId).ToList();
        if (teams.Count == 0 || teams.Select(t => t.GameId).Distinct().Count() != 1)
            throw new InvalidDataException("This game has no usable post-game player statistics.");
        var first = teams[0];
        var html = new StringBuilder("""
<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:">
<title>League · Game report</title><style>
*{box-sizing:border-box}body{background:#10151f;color:#e8eef8;margin:0;font:15px/1.55 system-ui,sans-serif}
main{max-width:1270px;margin:auto;padding:32px 3vw}header{border-bottom:1px solid #39465c;margin-bottom:26px}
small,th,footer,p{color:#b0bfd5}small{letter-spacing:.1em;font-weight:650;text-transform:uppercase}
h1,h2{line-height:1.24;overflow-wrap:anywhere;margin:.55em 0}h1{font-size:clamp(26px,4vw,42px)}
section{padding:16px 20px;background:#192333;margin:18px 0;border-radius:10px;break-inside:avoid}
h2 span{font-size:16px;margin-left:12px}.win{color:#85dcb3}.loss{color:#ff9fae}
.scroll{overflow-x:auto}table{width:100%;border-collapse:collapse;white-space:nowrap;font:14px/1.35 system-ui;font-variant-numeric:tabular-nums}
th,td{border-bottom:1px solid #324057;text-align:right;padding:11px 8px}th:first-child,td:first-child{text-align:left;position:sticky;left:0;background:#192333;box-shadow:1px 0 #324057}th{font-size:12px}
.score{display:flex;gap:12px 30px;flex-wrap:wrap;margin:16px 0 8px}
.score b{display:block;font-size:20px;color:#f6d999}.score div{font-size:13px;color:#b0bfd5}
.team-metrics{display:grid;grid-template-columns:repeat(auto-fit,minmax(180px,1fr));gap:10px;margin:8px 0 18px}
.metric{padding:10px 14px;background:#112033;border-left:3px solid #6a92c5;border-radius:5px}
.metric dt{color:#b0bfd5;font-size:13px}.metric dd{margin:2px 0;font-size:19px;font-weight:650}
.objectives{display:flex;gap:8px;flex-wrap:wrap;margin:10px 0 18px}.objectives span{background:#111d2c;padding:5px 10px;border-radius:6px}
img{width:26px;height:26px;vertical-align:middle;margin-right:7px;border-radius:5px}td:nth-child(3),th:nth-child(3){text-align:left}
.scroll tbody tr:hover td{background:#25354b}
@media(max-width:640px){main{padding:18px 10px}section{padding:14px 12px}.score,.team-metrics{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:10px}
th,td{padding:8px 6px;font-size:12px}th:first-child,td:first-child{max-width:120px;overflow-wrap:anywhere;white-space:normal}
.metric{padding:8px 9px}.metric dd{font-size:17px}.objectives span{font-size:13px}img{width:22px;height:22px}}
h3{margin:14px 0 4px;font-size:16px}
footer{font-size:13px;padding:12px 2px}summary{cursor:pointer;color:#b8d7ff}details{margin-top:18px}
@media print{body,section{background:white}*{color:#142135!important}main,section{padding:0}td,th{font-size:9px;padding:5px 2px}.scroll{overflow:visible}@page{size:landscape}}
</style></head><body><main>
""");
        static string Icon(string? data) => data is null ? "" : $"<img src=\"{H(data)}\" alt=\"\">";
        string length = first.Minutes is double min ? $"{(int)min}:{(int)(min * 60) % 60:00}" : "—";
        html.Append($"<header><small>Game report &nbsp; / &nbsp; {H(first.GameType)} &nbsp; / &nbsp; {H(first.GameId)}</small>");
        html.Append($"<h1>{H(first.TeamName)} vs {H(first.OpponentName)}</h1><p>{H(first.PlayedAt?.ToString("MMM d, yyyy · h:mm tt"))} &nbsp; · &nbsp; {length} &nbsp; · &nbsp; Patch {H(first.Patch?.Label)}</p></header>");
        if (first.PartialStats) html.Append("<p>Partial score from the last available spectator data.</p>");
        foreach (var team in teams)
        {
            var m = team.Moments;
            var outcome = team.Won == true ? "<span class=win>Victory</span>" : team.Won == false ? "<span class=loss>Defeat</span>" : "";
            html.Append($"<section><small>{(team.TeamId == 100 ? "Blue" : "Red")} side</small><h2>{H(team.TeamName)} {outcome}</h2><div class=score>");
            void Stat(string label, string text) => html.Append($"<div>{H(label)}<b>{H(text)}</b></div>");
            string Sum(Func<AnalysisPlayerGame, double?> select) => team.Players.All(p => select(p).HasValue) ? N(team.Players.Sum(select)) : "—";
            Stat("Kills / deaths / assists", $"{Sum(p => p.Kills)} / {Sum(p => p.Deaths)} / {Sum(p => p.Assists)}");
            Stat("Gold earned", Sum(p => p.Gold));
            Stat("Gold difference at 10:00", D(m.Gold10));
            Stat("Gold difference at 15:00", D(m.Gold15));
            html.Append("</div><div class=scroll><table><thead><tr>");
            foreach (var name in new[] { "Player", "Role", "Champion", "K / D / A", "KP", "CS", "Gold", "Damage", "Dmg / gold", "ΔG 10", "ΔG 15", "Gank / roam deaths", "Picked off", "Solo deaths", "Vision" })
                html.Append($"<th>{H(name)}</th>");
            html.Append("</tr></thead><tbody>");
            foreach (var p in team.Players.OrderBy(p => Array.IndexOf(LaneMatchups.Roles, p.Role)))
            {
                string portrait = Icon(ReportIcons.Portrait(portraits, p.Champion));
                html.Append($"<tr><td>{H(p.Account)}</td><td>{H(p.Role)}</td><td>{portrait}{H(p.Champion)}</td>");
                foreach (var cell in new[] { $"{N(p.Kills)} / {N(p.Deaths)} / {N(p.Assists)}",
                    N(p.KillParticipation, "P0"), N(p.Cs), N(p.Gold), N(p.Damage), N(p.DamagePerGold, "0.00"),
                    D(p.LaneAt10?.Gold), D(p.LaneAt15?.Gold), N(p.GankDeaths), N(p.Picks), N(p.SoloDeaths), N(p.Vision) })
                    html.Append($"<td>{H(cell)}</td>");
                html.Append("</tr>");
            }
            html.Append("</tbody></table></div>");
            html.Append("<h3>Objectives taken</h3><div class=objectives>");
            var objectives = ObjectiveCaptures.Taken(team).ToList();
            if (objectives.Count == 0) html.Append(H(ObjectiveCaptures.Summary(team)));
            foreach (var entry in objectives)
                html.Append($"<span>{Icon(ReportIcons.Objective(entry.Key))}{H(entry.Label)}</span>");
            html.Append("</div>");
            html.Append("<h3>Team metrics</h3><dl class=team-metrics>");
            void Metric(string title, string value) => html.Append($"<div class=metric><dt>{H(title)}</dt><dd>{H(value)}</dd></div>");
            string Of(int count, int total) => total > 0 ? $"{count} of {total}" : "—";
            Metric("Won fights converted to objectives", Of(m.Converted, m.FightWins));
            Metric("Picks before epic objectives", m.ObjectiveWindows > 0 ? N((double)m.PicksBefore / m.ObjectiveWindows, "0.00") + " per capture" : "—");
            Metric("Average gold swing after Baron", m.BaronWindows > 0 ? D(m.BaronSwing / m.BaronWindows) + " in 3 min" : "—");
            Metric("Enemy objectives traded after 15:00", Of(m.Trades, m.EnemyAfter15));
            Metric("Enemy objectives unanswered after 15:00", Of(m.Unanswered, m.EnemyObjectives));
            Metric("Gold difference before first tower", D(m.GoldBeforeFirstTower));
            html.Append("</dl>");
            var breakdown = TeamMetrics.Summarize([team]).Where(r => r.Section != "Overview" && r.Value != "—").ToList();
            if (breakdown.Count == 0) { html.Append("</section>"); continue; }
            html.Append("<details><summary>Fights, gold and objective control</summary><dl class=team-metrics>");
            foreach (var row in breakdown)
                html.Append($"<div class=metric title=\"{H(row.Definition)}\"><dt>{H(row.Name)}</dt><dd>{H(row.Value)}</dd><dt>{H(row.Sample)}</dt></div>");
            html.Append("</dl><p>Fight gold swings and comms density cover 90 seconds after the last kill. Values between gold readings are estimates. Hover over a metric for its definition.</p></details></section>");
        }
        html.Append("<footer>A dash marks unavailable data. ≥ marks an objective count that may be higher. A fight converts when the winning team takes an objective within 60 seconds. An enemy objective is unanswered when there is no allied objective or kill within 60 seconds on either side.</footer></main></body></html>");
        return html.ToString();
    }
}
