namespace League_Data_Recorder;

// Count appearances on the actual role. A flex player can lead two roles.
internal sealed record RoleSlot(string Identity, string Role, string Name, AnalysisPlayerGame[] Appearances)
{
    internal string Key => Role + "|" + Identity;
    public override string ToString() => $"{Role}  ·  {Name}  ({Appearances.Length})";
}

internal static class StatsRoster
{
    internal static RoleSlot[] Slots(IEnumerable<AnalysisTeamGame> games, bool includeOthers)
    {
        var players = games.SelectMany(g => g.Players).Where(p => p.Identity.Length > 0)
            .GroupBy(p => p.Role).OrderBy(g => GameAnalysis.RoleOrder(g.Key));
        var slots = new List<RoleSlot>();
        foreach (var role in players)
        {
            if (!includeOthers && !LaneMatchups.Roles.Contains(role.Key)) continue;
            var ranked = role.GroupBy(p => p.Identity, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderBy(p => p.Game.PlayedAt).ThenBy(p => p.Game.GameId, StringComparer.Ordinal)
                    .DistinctBy(p => p.Game.GameId).ToArray())
                .OrderByDescending(a => a.Length).ThenByDescending(a => a[^1].Game.PlayedAt)
                .ThenBy(a => a[^1].Identity, StringComparer.OrdinalIgnoreCase);
            foreach (var entries in ranked)
            {
                slots.Add(new(entries[^1].Identity, role.Key, entries[^1].Name, entries));
                if (!includeOthers) break;
            }
        }
        return slots.ToArray();
    }

    internal static AnalysisTeamGame[] LineupGames(IEnumerable<AnalysisTeamGame> games, RoleSlot[] leaders)
    {
        if (leaders.Length != LaneMatchups.Roles.Length) return [];
        var sets = leaders.Select(slot => slot.Appearances.Select(p => p.Game).ToHashSet()).ToArray();
        return games.Where(g => g.Players.Count == 5 && sets.All(s => s.Contains(g))).ToArray();
    }
}
