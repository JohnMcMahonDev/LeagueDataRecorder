using System.Drawing.Imaging;
using System.Drawing.Text;

namespace League_Data_Recorder;

internal static class GameScorecard
{
    internal static Bitmap Render(AnalysisDataset dataset, IReadOnlyDictionary<string, string>? portraits = null)
    {
        var teams = dataset.Games.OrderByDescending(team => team.IsPlayerTeam == true)
            .ThenBy(team => team.TeamId).ToArray();
        if (teams.Length is < 1 or > 2 || teams.Any(team => team.GameId != teams[0].GameId))
            throw new InvalidDataException("This recording has no usable two-team post-game statistics.");

        const int width = 1100, margin = 32, gap = 20;
        int playerRows = Math.Max(5, teams.Max(team => team.Players.Count));
        int objectivesTop = 360 + 55 * playerRows;
        int height = objectivesTop + 190;
        const int panelWidth = (width - 2 * margin - gap) / 2;
        var image = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            graphics.Clear(AppTheme.Background);
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var title = new Font("Segoe UI", 31, FontStyle.Bold, GraphicsUnit.Pixel);
            using var name = new Font("Segoe UI", 34, FontStyle.Bold, GraphicsUnit.Pixel);
            using var score = new Font("Segoe UI", 37, FontStyle.Bold, GraphicsUnit.Pixel);
            using var playerName = new Font("Segoe UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
            using var secondaryStat = new Font("Segoe UI", 17, FontStyle.Regular, GraphicsUnit.Pixel);
            using var champion = new Font("Segoe UI", 19, FontStyle.Regular, GraphicsUnit.Pixel);
            using var label = new Font("Segoe UI", 21, FontStyle.Regular, GraphicsUnit.Pixel);
            using var objectives = new Font("Segoe UI", 16, FontStyle.Regular, GraphicsUnit.Pixel);
            using var surface = new SolidBrush(AppTheme.Surface);
            using var divider = new Pen(AppTheme.Border);

            var first = teams[0];
            string metadata = string.Join(" · ", new[]
            {
                first.GameType == GameTypes.Unspecified ? "" : first.GameType,
                Duration(first.Minutes),
                first.PartialStats ? "Partial stats" : "",
                first.Patch is { } patch ? "Patch " + patch.Label : ""
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
            Text("Game scorecard", title, AppTheme.Text, new(margin, 24, 300, 48));
            Text(metadata, label, AppTheme.Muted, new(340, 24, width - margin - 340, 48), StringAlignment.Far);
            graphics.DrawLine(divider, margin, 86, width - margin, 86);

            var second = teams.ElementAtOrDefault(1);
            int secondSide = second?.TeamId ?? (first.TeamId is 100 or 200 ? 300 - first.TeamId : 0);
            DrawTeam(first, first.TeamId, margin);
            DrawTeam(second, secondSide, margin + panelWidth + gap);
            return image;

            void DrawTeam(AnalysisTeamGame? team, int side, int x)
            {
                var (sideName, sideColor) = side switch
                {
                    100 => ("Blue side", AppTheme.Accent),
                    200 => ("Red side", AppTheme.Error),
                    _ => ("Team", AppTheme.Muted)
                };
                graphics.FillRectangle(surface, x, 104, panelWidth, height - 104 - margin);
                using var sideBrush = new SolidBrush(sideColor);
                graphics.FillRectangle(sideBrush, x, 104, panelWidth, 3);

                const int padding = 22;
                int left = x + padding;
                int innerWidth = panelWidth - 2 * padding;
                var (result, resultColor) = team?.Won switch
                {
                    true => ("Victory", AppTheme.Success),
                    false => ("Defeat", AppTheme.Error),
                    _ => ("Result unavailable", AppTheme.Muted)
                };
                Text(sideName, label, sideColor, new(left, 122, 130, 28));
                Text(result, label, resultColor, new(left + 130, 122, innerWidth - 130, 28), StringAlignment.Far);
                string teamName = team is null ? "Opponent"
                    : string.IsNullOrWhiteSpace(team.TeamName) || team.TeamKey.StartsWith("unnamed:", StringComparison.Ordinal)
                        ? "Unnamed team"
                        : team.TeamName;
                Text(teamName, name, AppTheme.Text, new(left, 153, innerWidth, 49));

                double? kills = team is { Players.Count: > 0 } && team.Players.All(player => player.Kills.HasValue)
                    ? team.Players.Sum(player => player.Kills)
                    : null;
                int columnWidth = innerWidth / 3;
                DrawStat("Kills", kills, 0, false);
                DrawStat("Gold diff · 10:00", team?.Moments.Gold10, 1, true);
                DrawStat("Gold diff · 15:00", team?.Moments.Gold15, 2, true);

                graphics.DrawLine(divider, left, 304, left + innerWidth, 304);
                Text("Player / Champion", label, AppTheme.Muted, new(left, 313, innerWidth - 186, 28));
                Text("K / D / A", label, AppTheme.Muted, new(left + innerWidth - 186, 313, 186, 28), StringAlignment.Far);
                int y = 348;
                if (team is not null)
                {
                    foreach (var player in team.Players.OrderBy(p => GameAnalysis.RoleOrder(p.Role)))
                    {
                        using var portrait = ReportIcons.Decode(ReportIcons.Portrait(portraits, player.Champion));
                        int indent = portrait == null ? 0 : 52;
                        if (portrait != null) graphics.DrawImage(portrait, left, y + 4, 42, 42);
                        Text(player.Name, playerName, AppTheme.Text, new(left + indent, y, innerWidth - 191 - indent, 26));
                        Text(player.Champion, champion, AppTheme.Muted, new(left + indent, y + 26, innerWidth - 191 - indent, 24));
                        string kda = string.Join(" / ", new[] { player.Kills, player.Deaths, player.Assists }
                            .Select(value => FormatNumber(value, "N0")));
                        Text(kda, playerName, AppTheme.Text, new(left + innerWidth - 186, y, 186, 26), StringAlignment.Far);
                        string stats = $"{FormatNumber(player.Cs, "N0")} CS · {FormatNumber(player.Damage, "N0")} dmg";
                        Text(stats, secondaryStat, AppTheme.Muted, new(left + innerWidth - 186, y + 26, 186, 24), StringAlignment.Far);
                        y += 55;
                    }
                }

                graphics.DrawLine(divider, left, objectivesTop, left + innerWidth, objectivesTop);
                Text("Objectives taken", label, AppTheme.Muted, new(left, objectivesTop + 10, innerWidth, 27));
                int count = 0;
                foreach (var entry in ObjectiveCaptures.Taken(team))
                {
                    int column = left + count % 3 * (innerWidth / 3);
                    int top = objectivesTop + 45 + count / 3 * 35;
                    using var icon = ReportIcons.Decode(ReportIcons.Objective(entry.Key));
                    if (icon != null) graphics.DrawImage(icon, column, top, 26, 26);
                    Text(entry.Label, objectives, AppTheme.Text, new(column + 31, top, innerWidth / 3 - 32, 27));
                    count++;
                }
                if (count == 0) Text(ObjectiveCaptures.Summary(team), objectives, AppTheme.Muted, new(left, objectivesTop + 45, innerWidth, 30));

                void DrawStat(string caption, double? value, int column, bool signed)
                {
                    int statX = left + columnWidth * column;
                    Text(caption, champion, AppTheme.Muted, new(statX, 216, columnWidth, 27));
                    var color = signed && value > 0 ? AppTheme.Success : signed && value < 0 ? AppTheme.Error : AppTheme.Text;
                    Text(FormatNumber(value, signed ? "+#,0;-#,0;0" : "N0"), score, color,
                        new(statX, 244, columnWidth - 6, 50));
                }
            }

            void Text(string value, Font font, Color color, RectangleF bounds,
                StringAlignment alignment = StringAlignment.Near, bool wrap = false)
            {
                using var brush = new SolidBrush(color);
                using var format = new StringFormat
                {
                    Alignment = alignment,
                    LineAlignment = wrap ? StringAlignment.Near : StringAlignment.Center,
                    Trimming = wrap ? StringTrimming.EllipsisWord : StringTrimming.EllipsisCharacter,
                    FormatFlags = wrap ? StringFormatFlags.LineLimit : StringFormatFlags.NoWrap
                };
                graphics.DrawString(value, font, brush, bounds, format);
            }
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private static string Duration(double? minutes)
    {
        if (minutes is not (> 0 and < int.MaxValue / 60.0)) return "";
        int seconds = (int)Math.Round(minutes.Value * 60);
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    private static string FormatNumber(double? value, string format) =>
        value is double number && double.IsFinite(number) ? number.ToString(format) : "—";
}
