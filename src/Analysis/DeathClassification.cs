using System.Text.Json;

namespace League_Data_Recorder;

internal static partial class TeamMetrics
{
    internal const string GankRule = "Before 15:00, an enemy outside the victim’s lane killed or assisted. ADC and support share a lane. Only the bot lane partner may be nearby. Trades and multiple allied deaths are excluded.";
    internal const string PickRule = "After 15:00, an isolated death to an enemy champion. No other allied death or allied kill in the same fight.";
    internal const string FightRule = "Checks kills and assists up to 12 seconds before and after each death. Positions help separate simultaneous fights when available. Unrecorded participation can be missed.";

    private sealed record Death(double Time, AnalysisPlayerGame Victim, AnalysisPlayerGame? Killer,
        AnalysisPlayerGame[] Assists, bool? Solo, int AssistCount, (int X, int Y)? Position = null)
    {
        internal int? KillerTeam => Killer?.Game.TeamId;
        internal IEnumerable<AnalysisPlayerGame> Attackers => Killer is null ? Assists : Assists.Prepend(Killer);
    }

    private static bool SameLane(string a, string b) => a == b ||
        (a is "ADC" or "Support") && (b is "ADC" or "Support");

    // Use the same interval between kills as the comms fight timeline. A player's own
    // kill/assist always links the events, even if the damage came from across the map.
    private static bool SameFight(Death a, Death b)
    {
        if (ReferenceEquals(a, b) || Math.Abs(a.Time - b.Time) > 12) return false;
        if (a.Attackers.Contains(b.Victim) || b.Attackers.Contains(a.Victim) ||
            a.Attackers.Intersect(b.Attackers).Any()) return true;
        if (a.Position is not { } p || b.Position is not { } q) return true;
        double dx = p.X - (double)q.X, dy = p.Y - (double)q.Y;
        return dx * dx + dy * dy <= 2500 * 2500;
    }

    // Minute-spaced snapshots usually say nothing about a fight. Only use an ally's
    // position if measured just before the kill, never extrapolate across a minute.
    private static bool HasNearbyAlly(Death death, IEnumerable<JsonElement> frames)
    {
        if (death.Position is not { } at) return false;
        foreach (var frame in frames)
        {
            if (Time(frame, "timestamp") is not double ms || death.Time - ms / 1000 is < 0 or > 3) continue;
            var people = MatchGoldHistory.Get(frame, "participantFrames");
            var samples = people.ValueKind == JsonValueKind.Object
                ? people.EnumerateObject().Select(pair => pair.Value) : Items(people);
            foreach (var sample in samples)
            {
                int id = Id(sample, "participantId");
                var ally = death.Victim.Game.Players.FirstOrDefault(p => id > 0 && p.ParticipantId == id);
                if (ally is null || ally == death.Victim) continue;
                if (death.Time < 900 && ally.Role != death.Victim.Role && SameLane(ally.Role, death.Victim.Role)) continue;
                if (Location(sample) is not { } pos) continue;
                double dx = pos.X - (double)at.X, dy = pos.Y - (double)at.Y;
                if (dx * dx + dy * dy <= 1300 * 1300) return true;
            }
        }
        return false;
    }

    private static (int X, int Y)? Location(JsonElement e)
    {
        var p = MatchGoldHistory.Get(e, "position");
        int x = Id(p, "x"), y = Id(p, "y");
        return x > 0 && y > 0 ? (x, y) : null;
    }

    private static bool? IsGank(Death d)
    {
        static bool Known(string role) => role is "Top" or "Jungle" or "Mid" or "ADC" or "Support";
        if (!Known(d.Victim.Role)) return null;
        if (d.Attackers.Any(p => Known(p.Role) && !SameLane(d.Victim.Role, p.Role))) return true;
        if (d.Solo is null || d.AssistCount > d.Assists.Length ||
            d.Attackers.Any(p => !Known(p.Role))) return null;
        return false;
    }
}
