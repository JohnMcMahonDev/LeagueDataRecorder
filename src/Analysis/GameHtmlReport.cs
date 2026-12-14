using System.Net;
using System.Text;

namespace League_Data_Recorder;

internal static class GameHtmlReport
{
    private static string H(string? value) => WebUtility.HtmlEncode(value ?? "—");
    private static string N(double? number, string format = "N0") => number?.ToString(format) ?? "—";
    private static string D(double? delta) => N(delta, "+#,0;-#,0;0");

    internal static string Build(AnalysisDataset dataset)
    {
        var teams = dataset.Games.OrderBy(g => g.TeamId).ToList();
        if (teams.Count == 0 || teams.Select(t => t.GameId).Distinct().Count() != 1)
            throw new InvalidDataException("This game has no usable post-game player statistics.");
        var first = teams[0];
        var html = new StringBuilder("""
<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
<title>League · Game report</title><style>
*{box-sizing:border-box}body{background:#10151f;color:#e8eef8;margin:0;font:15px/1.55 system-ui,sans-serif}
main{max-width:1270px;margin:auto;padding:32px 3vw}header{border-bottom:1px solid #39465c;margin-bottom:26px}
small,th,footer,p{color:#b0bfd5}small{letter-spacing:.1em;font-weight:650;text-transform:uppercase}
h1,h2{line-height:1.24;overflow-wrap:anywhere;margin:.55em 0}h1{font-size:clamp(26px,4vw,42px)}
section{padding:16px 20px;background:#192333;margin:18px 0;border-radius:10px;break-inside:avoid}
h2 span{font-size:16px;margin-left:12px}.win{color:#85dcb3}.loss{color:#ff9fae}
.scroll{overflow-x:auto}table{width:100%;border-collapse:collapse;white-space:nowrap;font:14px/1.35 system-ui;font-variant-numeric:tabular-nums}
th,td{border-bottom:1px solid #324057;text-align:right;padding:11px 8px}th:first-child,td:first-child{text-align:left}th{font-size:12px}
.score{display:flex;gap:12px 30px;flex-wrap:wrap;margin:16px 0 8px}
.score b{display:block;font-size:20px;color:#f6d999}.score div{font-size:13px;color:#b0bfd5}
footer{font-size:13px;padding:12px 2px}summary{cursor:pointer;color:#b8d7ff}details{margin-top:18px}
@media print{body,section{background:white}*{color:#142135!important}main,section{padding:0}td,th{font-size:9px;padding:5px 2px}.scroll{overflow:visible}@page{size:landscape}}
</style></head><body><main>
""");
        string length = first.Minutes is double min ? $"{(int)min}:{(int)(min * 60) % 60:00}" : "—";
        html.Append($"<header><small>Game report &nbsp; / &nbsp; {H(first.GameType)} &nbsp; / &nbsp; {H(first.GameId)}</small>");
        html.Append($"<h1>{H(first.TeamName)} vs {H(first.OpponentName)}</h1><p>{H(first.PlayedAt?.ToString("MMM d, yyyy · h:mm tt"))} &nbsp; · &nbsp; {length} &nbsp; · &nbsp; Patch {H(first.Patch?.Label)}</p></header>");
        foreach (var team in teams)
        {
            var m = team.Moments;
            var outcome = team.Won == true ? "<span class=win>Victory</span>" : team.Won == false ? "<span class=loss>Defeat</span>" : "";
            html.Append($"<section><small>{(team.TeamId == 100 ? "Blue" : "Red")} side</small><h2>{H(team.TeamName)} {outcome}</h2><div class=score>");
            void Stat(string label, string text) => html.Append($"<div>{H(label)}<b>{H(text)}</b></div>");
            string Sum(Func<AnalysisPlayerGame, double?> select) => team.Players.All(p => select(p).HasValue) ? N(team.Players.Sum(select)) : "—";
            Stat("Kills / deaths / assists", $"{Sum(p => p.Kills)} / {Sum(p => p.Deaths)} / {Sum(p => p.Assists)}");
            Stat("Gold earned", Sum(p => p.Gold));
            Stat("Gold Δ at 15", D(m.Gold15));
            Stat("First tower", m.FirstTower == true ? "Yes" : m.FirstTower == false ? "No" : "—");
            Stat("Fights converted", m.FightWins > 0 ? $"{m.Converted} / {m.FightWins}" : "—");
            var lead = GameAnalysis.Average(team.Preparation.Windows.Select(w => w.LeadSeconds));
            Stat("Prep lead time", lead.HasValue ? N(lead, "0.0") + "s" : "—");
            html.Append("</div><div class=scroll><table><thead><tr>");
            foreach (var name in new[] { "Player", "Role", "Champion", "K / D / A", "KP", "CS", "Gold", "Damage", "Dmg / gold", "ΔG 10", "ΔG 15", "Gank deaths", "Picked off", "Solo deaths", "Vision" })
                html.Append($"<th>{H(name)}</th>");
            html.Append("</tr></thead><tbody>");
            foreach (var p in team.Players.OrderBy(p => Array.IndexOf(LaneMatchups.Roles, p.Role)))
            {
                html.Append("<tr>");
                foreach (var cell in new[] { p.Account, p.Role, p.Champion, $"{N(p.Kills)} / {N(p.Deaths)} / {N(p.Assists)}",
                    N(p.KillParticipation, "P0"), N(p.Cs), N(p.Gold), N(p.Damage), N(p.DamagePerGold, "0.00"),
                    D(p.LaneAt10?.Gold), D(p.LaneAt15?.Gold), N(p.GankDeaths), N(p.Picks), N(p.SoloDeaths), N(p.Vision) })
                    html.Append($"<td>{H(cell)}</td>");
                html.Append("</tr>");
            }
            html.Append("</tbody></table></div>");
            var taken = team.Objectives.Where(kv => kv.Value == true).Select(kv => kv.Key).ToArray();
            html.Append("<p>Confirmed objectives &nbsp; " + H(taken.Length > 0 ? string.Join(" · ", taken) : "—") + "</p>");
            html.Append("<details><summary>Team metrics and definitions</summary><div class=scroll><table><tr><th>Metric</th><th>Value</th><th>Sample</th></tr>");
            foreach (var row in TeamMetrics.Summarize([team]))
                html.Append($"<tr><td>{H(row.Name)}<br><span style='white-space:normal;color:#a5b6cc;font-size:12px'>{H(row.Definition)}</span></td><td>{H(row.Value)}</td><td>{H(row.Sample)}</td></tr>");
            html.Append("</table></div></details></section>");
        }
        html.Append("<footer>A dash means insufficient data. Gold differences use measured frames. Gank deaths — " + TeamMetrics.GankRule + " Picked off — " + TeamMetrics.PickRule + " " + TeamMetrics.FightRule + " Solo deaths count deaths to an unassisted champion. Prep lead time measures seconds from the first mention to spawn. Negative values mean the call came after spawn.</footer></main></body></html>");
        return html.ToString();
    }
}
