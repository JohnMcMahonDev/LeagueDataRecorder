using System.Globalization;
using System.Text.RegularExpressions;

namespace League_Data_Recorder;

internal static partial class CommsAnalysis
{
    private const string SpokenDigit = @"(?:one|two|three|four|five|six|seven|eight|nine)";
    private const string SpokenNumber = @"(?:\d+(?:\.\d+)?|(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[ -]+" + SpokenDigit + @")?|zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen)";

    private const string TimeValue = @"(?<min>[0-9]{1,2}):(?<sec>[0-5][0-9])\b";
    private const string SpanValue = @"(?<n>" + SpokenNumber + @"|an?)(?<half>\s+and\s+a\s+half)?\s*(?<unit>seconds?|secs?|s|minutes?|mins?|m)\b(?:\s+(?:and\s+)?(?<extra>" + SpokenNumber + @")\s*(?:seconds?|secs?|s)\b)?";
    private static CallState Clock(Match m, bool approximate = false)
    {
        int min = int.Parse(m.Groups["min"].Value, CultureInfo.InvariantCulture);
        int sec = int.Parse(m.Groups["sec"].Value, CultureInfo.InvariantCulture);
        return new("clock", $"Timer {min}:{sec:00}", min * 60 + sec, approximate);
    }
    private static CallState? ParseTime(string before, string after, string category, string name)
    {
        bool objective = category == "Timer";
        if (Regex.IsMatch(after, @"^\s*(?:is\s+)?(?:down|gone|used)\s+(?:to|on|in)\s+(?:my|our|his|their|your|her)\b", Rx)) return null;
        string value = Regex.Replace(after, @"^\s*(?:'s\s+)?(?:(?:is|back|down|up|ready|available|comes?\s+back|will\s+be|coming\s+up|respawns?|spawns?)\s+){0,4}", "", Rx);
        // "At" refers to the game clock. "In" introduces a duration, even for mm:ss.
        var clock = Regex.Match(value, @"^(?:(?:at|until|by|till?|til|around)\s+)?" + TimeValue, Rx);
        if (clock.Success) return Clock(clock, value.StartsWith("around ", StringComparison.OrdinalIgnoreCase));
        var alt = Regex.Match(value, @"^at\s+(?<first>\d{1,2})\s*(?:minutes?|mins?)?,?\s+(?:or|maybe)\s+(?<next>\d{1,2}:[0-5]\d)\b", Rx);
        if (alt.Success) return new("estimate", $"Around {alt.Groups["first"].Value} min or {alt.Groups["next"].Value}", null, true);
        // Smite damage is often called as a bare number such as 1200.
        if (name != "Smite")
        {
            var compact = Regex.Match(value, @"^(?:(?:at|until|by|till?|til)\s+)?(?<min>[0-9]{1,2})\s?(?<sec>[0-5][0-9])\b(?!\s*(?:hp|health|damage|gold|seconds?|secs?|s|cs|stacks?)\b)", Rx);
            if (compact.Success) return Clock(compact, true);
            var minute = Regex.Match(value, @"^(?:at|until|til|till)\s+(?<n>" + SpokenNumber + @")\b(?<unit>\s*(?:minutes?|mins?)\b)?(?=\s*[,!.?]|\s*$)", Rx);
            if (minute.Success && NumberValue(minute.Groups["n"].Value) is <= 99 and var n)
                return minute.Groups["unit"].Success ? new("clock", $"Timer {n}:00", n * 60) : new("estimate", "At " + minute.Groups["n"].Value + " (unit unstated)", null, true);
            // "Twelve thirty" and "twelve oh five" are plausible but unverified clock readings.
            var pair = Regex.Match(value, @"^(?:(?<prep>at|until|til|till|by|in)\s+)?(?<min>" + SpokenNumber + @")\s+(?:(?<zero>oh|zero)\s+)?(?<sec>" + SpokenNumber + @")\b(?!\s*(?:hp|health|damage|gold|items?|waves?|seconds?|secs?|s|cs)\b)", Rx);
            if (pair.Success)
            {
                double mins = NumberValue(pair.Groups["min"].Value), secs = NumberValue(pair.Groups["sec"].Value);
                if (mins is >= 0 and <= 99 && secs is >= 0 and < 60 &&
                    (pair.Groups["zero"].Success ? secs < 10 : secs >= 10 || pair.Groups["sec"].Value.Length == 2))
                {
                    if (pair.Groups["prep"].Value.Equals("in", StringComparison.OrdinalIgnoreCase)) return Countdown(mins * 60 + secs, true);
                    return new("clock", $"Timer {mins}:{secs:00}", mins * 60 + secs, true);
                }
            }
        }
        var prep = Regex.Match(value, @"^(?<p>in|on|for)\b(?:[\s,]+(?:about|around|another|roughly|like|uh|um|maybe|approximately)\b){0,4}[\s,]*", Rx);
        bool relative = prep.Success && (!prep.Groups["p"].Value.Equals("for", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(before, @"\b(?:no|without|(?:don't|doesn't|do not|does not) have)\s*$", Rx)
            || Regex.IsMatch(after, @"^\s+(?:is\s+)?down\s+", Rx));
        string tail = relative ? value[prep.Length..] : value;
        bool approximate = Regex.IsMatch(prep.Value, @"\b(?:about|around|like|maybe|roughly|approximately)\b", Rx);
        if (Regex.IsMatch(tail, @"^(?:a|one)\s+minute\s+and\s+a\s+half\b", Rx)) return Countdown(90, approximate);
        var span = Regex.Match(tail, "^" + SpanValue, Rx);
        if (!span.Success) span = Regex.Match(before, @"\b" + SpanValue + @"\s+(?:left\s+)?(?:until|on|to|for|till?)\s+(?:(?:his|her|their|the|our|next)\s+)?$", Rx);
        if (span.Success)
        {
            bool minutes = span.Groups["unit"].Value.StartsWith("m", StringComparison.OrdinalIgnoreCase);
            string num = span.Groups["n"].Value.ToLowerInvariant();
            double seconds = ((num is "a" or "an" ? 1 : NumberValue(num)) + (span.Groups["half"].Success ? .5 : 0)) * (minutes ? 60 : 1);
            if (span.Groups["extra"].Success)
            {
                double more = NumberValue(span.Groups["extra"].Value);
                if (!minutes || more >= 60) return null;
                seconds += more;
            }
            else if (minutes && tail.StartsWith(span.Value, StringComparison.OrdinalIgnoreCase))
            {
                var extra = Regex.Match(tail[span.Length..], @"^\s+(?:and\s+)?(?<n>" + SpokenNumber + @")(?=\s*[,!.?]|\s*$)", Rx);
                if (extra.Success && NumberValue(extra.Groups["n"].Value) is > 0 and < 60 and var more) seconds += more;
            }
            return Countdown(seconds, approximate);
        }
        if (!relative) return null;
        var interval = Regex.Match(tail, "^" + TimeValue, Rx);
        if (interval.Success) return Countdown(Clock(interval).Seconds!.Value, approximate);
        var bare = Regex.Match(tail, @"^(?<n>" + SpokenNumber + @")\b(?![:\d]|\s+(?:hp|health|damage|gold|cs|levels?|waves?|items?|autos?|minions?|people|players?|stacks?)\b)", Rx);
        if (!bare.Success) return null;
        double number = NumberValue(bare.Groups["n"].Value);
        if ((category == "Summoner" || objective) && number <= 5) return new("estimate", "In " + bare.Groups["n"].Value + " (unit unstated)", null, true);
        return Countdown(number, approximate);

        CallState? Countdown(double seconds, bool uncertain = false) => !double.IsFinite(seconds) || seconds is < 0 or > 600 ? null :
            new("cooldown", (objective ? "In " : "Back in ") + seconds.ToString("0.##", CultureInfo.InvariantCulture) + "s", seconds, uncertain);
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
