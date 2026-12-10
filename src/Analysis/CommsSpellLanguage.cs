using System.Globalization;
using System.Text.RegularExpressions;

namespace League_Data_Recorder;

internal static partial class CommsAnalysis
{
    private const string SpokenDigit = @"(?:one|two|three|four|five|six|seven|eight|nine)";
    private const string SpokenNumber = @"(?:\d+(?:\.\d+)?|(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[ -]+" + SpokenDigit + @")?|zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen)";

    private static CallState? SpellDuration(SpellMention spell, string before, string after)
    {
        var match = Regex.Match(after, @"^\s+(?:(?:is|back|up|ready|comes?\s+back|will\s+be\s+back)\s+)*(?<prep>in|on|for)\s+(?:(?:about|around|another)\s+)?(?<n>" + SpokenNumber + @")\s*(?<unit>seconds?|secs?|s|minutes?|mins?|m)?\b(?:\s+(?:and\s+)?(?<extra>" + SpokenNumber + @")\s*(?:seconds?|secs?|s)\b)?", Rx);
        if (!match.Success || match.Groups["prep"].Value.Equals("for", StringComparison.OrdinalIgnoreCase) &&
            !Regex.IsMatch(before, @"\b(?:no|without)\s*$", Rx)) return null;
        double value = NumberValue(match.Groups["n"].Value);
        bool minutes = match.Groups["unit"].Value.StartsWith("m", StringComparison.OrdinalIgnoreCase);
        bool extra = match.Groups["extra"].Success;
        if (extra && !minutes) return null;
        double seconds = value * (minutes ? 60 : 1) + (extra ? NumberValue(match.Groups["extra"].Value) : 0);
        if (!double.IsFinite(seconds) || seconds is < 0 or > 600) return null;
        if (spell.Category == "Summoner" && value <= 5 && !match.Groups["unit"].Success)
            return new("unavailable", "Cooldown reported: " + match.Groups["n"].Value + " (unit unstated)");
        return new("cooldown", "Back in " + seconds.ToString("0.##", CultureInfo.InvariantCulture) + "s", seconds);
    }

    private static double NumberValue(string text)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return value;
        string[] small = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
        string[] tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
        double total = 0;
        foreach (string word in Regex.Split(text.ToLowerInvariant(), "[ -]+"))
        {
            int index = Array.IndexOf(small, word);
            if (index >= 0) total += index;
            else if ((index = Array.IndexOf(tens, word)) >= 0) total += (index + 2) * 10;
            else return double.NaN;
        }
        return total;
    }
}
