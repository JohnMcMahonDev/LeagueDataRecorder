using System.Text.RegularExpressions;

namespace League_Data_Recorder;

internal static partial class CommsAnalysis
{
    private const string RoleWord = @"(?:top(?:\s*laner)?|jungler?|jg|mid(?:\s*laner)?|adc|ad carry|support|supp?)";
    private static Resolution Named(Mention m) => new(m.Player,
        m.Variant ? "roster spelling" : "explicit",
        m.Variant ? $"Matched '{m.Source}' to {m.Player.Champion} using the match roster and a nearby call cue."
            : $"The call names {m.Source}.", m.Time, Inferred: m.Variant);

    private static Resolution? ShortRole(Utterance u, System.Text.RegularExpressions.Group role, List<Player> players)
    {
        string before = u.Text[..role.Index];
        if (Regex.IsMatch(before, @"\b(?:at|from|to|on|in|into|going|coming|flashed|ulted)\s+$", Rx)) return null;
        bool ally = Regex.IsMatch(before, @"\b(?:our|allied)\s+$", Rx);
        bool qualified = ally || Regex.IsMatch(before, @"\b(?:their|enemy|opposing)\s+$", Rx);
        string word = role.Value.ToLowerInvariant().Replace(" ", "");
        string roleName = word switch
        {
            "top" or "toplaner" => "top",
            "mid" or "midlaner" => "mid",
            "jg" or "jungle" or "jungler" => "jungle",
            "adc" or "adcarry" => "adc",
            "sup" or "supp" or "support" => "support",
            _ => RoleReference(role.Value)
        };
        var choices = players.Where(p => p.Role == roleName && p.Ally == ally && !p.Generic).ToArray();
        return choices.Length != 1 ? null : new(choices[0], qualified ? "qualified role" : "role shorthand",
            qualified ? "Roster role and team are explicit." : $"'{role.Value}' is shorthand. The opposing {choices[0].Role} is a tentative match.",
            u.At(role.Index).Word.Start, Inferred: !qualified);
    }
    private static Resolution? RoleBefore(Utterance u, int start, int at, List<Player> players)
    {
        var role = Regex.Match(u.Text[..at], @"\b(?<role>" + RoleWord + @")\b(?:'s)?[,\s]+(?:(?:has|have|no|still|doesn't|does not|their|his|her|just|used|burned|can|might|is|could|be|probably)\s+)*$", Rx);
        if (!role.Success || role.Index < start || !Regex.IsMatch(u.Text[start..role.Index],
            @"^\s*(?:(?:no|without|and|their|enemy|our|allied|opposing|yeah|okay|ok|that was|that's|hey|oh|also|still|care)[,\s]+)*$", Rx)) return null;
        return ShortRole(u, role.Groups["role"], players);
    }
    // Split "Ahri flashed and Alistar ulted", but keep "Ahri and Alistar have no flash" together.
    private static (int Start, int End) SpellBounds(string text, SpellMention spell, List<Mention> mentions, SpellMention[] spells)
    {
        var bounds = ClauseBounds(text, spell.Match);
        int at = spell.Match.Index;
        var topic = mentions.LastOrDefault(m => m.Index + m.Length <= bounds.Start);
        if (topic != null && Regex.IsMatch(text[(topic.Index + topic.Length)..bounds.Start], @"^\s*,\s*$") &&
            Regex.IsMatch(text[bounds.Start..at], @"^(?:he|she)\b", Rx)) bounds.Start = topic.Index;
        if (spells.Length == 1) return bounds;
        int origin = bounds.Start;
        foreach (Match sep in Regex.Matches(text[origin..bounds.End], @"[,;]\s*(?:(?:and|but)\s+)?|\b(?:and|but)\s+", Rx))
        {
            int cut = origin + sep.Index, next = cut + sep.Length;
            if (!spells.Any(s => s.Match.Index >= origin && s.Match.Index < cut)) continue;
            var right = spells.FirstOrDefault(s => s.Match.Index >= next && s.Match.Index < bounds.End);
            if (right == null) continue;
            if (!mentions.Any(m => m.Index >= next && m.Index < right.Match.Index) &&
                !Regex.IsMatch(text[next..right.Match.Index], @"\b(?:i|we|he|she|they|you|" + RoleWord + @")\b", Rx)) continue;
            if (cut < at) bounds.Start = next;
            else { bounds.End = cut; break; }
        }
        return bounds;
    }
    // Walk backwards through adjacent names, stopping at a new predicate or ambiguous owner.
    private const string SpellLink = @"^[\s,]*(?:(?:'s|and|both|he|she|they|still|just|also|does|doesn't|does not|don't|do not|has|have|had|will|is|was|got|used|burned|blew|popped|wasted|cast|no|without|his|her|their|the|an?|any|really|already|probably|actually|definitely|fucking)\b[\s,]*)*$";
    private const string MissingLink = @"^[\s,]*(?:'s\s+)?(?:(?:is|are|still|both|just|now|also|probably|currently|completely|actually|really|he|she|they|might be|could be)\b[\s,]*)*$";
    private static List<Mention> SubjectList(string text, int start, int end, List<Mention> mentions, string link)
    {
        var list = new List<Mention>();
        foreach (var name in mentions.Where(m => m.Index >= start && m.Index + m.Length <= end).OrderByDescending(m => m.Index))
        {
            if (name.Index + name.Length > end) continue;
            if (mentions.Any(x => x.Index == name.Index && x.Length == name.Length && PlayerKey(x.Player) != PlayerKey(name.Player))) break;
            string gap = text[(name.Index + name.Length)..end];
            if (!Regex.IsMatch(gap, list.Count == 0 ? link : @"^\s*(?:,\s*(?:and\s+)?|and\s+|&\s*)$", Rx)) break;
            list.Insert(0, name);
            end = name.Index;
        }
        return list.DistinctBy(m => PlayerKey(m.Player)).ToList();
    }

    private static bool RejectedSpell(string before, string after, SpellMention spell, bool continuesList = false)
    {
        if (Regex.IsMatch(before, @"\b(?:don'?t|didn'?t|doesn'?t|do not|did not|does not|never|can'?t|haven'?t|hasn'?t|has not|have not)\s+(?:think\s+(?:that\s+)?(?:he|she|they|it)?\s*(?:(?:has|have|had|used|burned)\s+)?)?(?:(?:actually|just|even|really|ever|already|yet|still|use|used|burn|burned|pop|cast|press|his|her|their|our|my)\s*)*$", Rx)) return true;
        if (Regex.IsMatch(before, @"\b(?:if|unless|without needing to|as soon as|when)\b[^.!?;,]{0,45}$", Rx)) return true;
        if (Regex.IsMatch(after, @"^\s*(?:is\s+)?(?:wasn'?t|isn'?t|not|didn'?t|was not|is not)\s+(?:used|burned|cast|blown|down|gone)\b", Rx)) return true;
        if (spell.Name == "Flash" && Regex.IsMatch(after, @"^\s+(?:shield|drive|light|card|cards)\b", Rx)) return true;
        if (Regex.IsMatch(before, @"\b(?:should|can|might|could|may|would|will|gonna|going to|want to|need to|must|planning to)\s+(?:(?:use|cast|his|her|your|my|our|their|probably|just)\s+)*$", Rx)) return true;
        if (!continuesList && spell.Category == "Ability" && !Regex.IsMatch(spell.Match.Value, @"(?:'d|ed|ing)$", Rx) &&
            !Regex.IsMatch(before, @"\b(?:used|has|no|burned|without|wasted|have|cast|blew|spent)\s+(?:(?:his|her|their|my|our|your)\s+)?$", Rx) &&
            !Regex.IsMatch(after, @"^[\s,]*(?:'s\s+)?(?:is\s+)?(?:used|down|gone|up|in|ready|available|back|on cooldown|on cd)\b", Rx)) return true;
        return false;
    }

    private const string LostPattern =
        @"\b(?:missing(?:\s+(?:from|in|on)\s+(?:mid|top|bot))?|m[ .-]*i[ .-]*a|off\s+(?:the\s+)?(?:map|vision|screen)|out\s+of\s+(?:vision|lane)|unaccounted\s+for|nowhere\s+to\s+be\s+seen|(?:not|isn't|isnt|aren't|arent|wasn't|wasnt|no longer)\s+(?:even\s+|in\s+|on\s+|at\s+|around\s+)?(?:here|there|lane|mid|bot|top|river|vision|showing|visible|on\s+(?:the\s+)?map|with\s+them)|(?:left|has left|just left)\s+(?:the\s+)?(?:lane|mid|top|bot)|disappeared)\b";
    private const string LostPrefix =
        @"\b(?:(?:don'?t|doesn'?t|didn'?t|can'?t|do not|cannot|couldn'?t)\s+(?:really\s+)?(?:see|find|spot|locate)|(?:no|lost|losing|don'?t\s+have)\s+(?:sight|visual|vision|eyes)\s+(?:of|on)|no\s+idea\s+where|lost\s+track\s+of|haven'?t\s+seen|missing|mia)\s+(?:their\s+|enemy\s+|the\s+)?";
    private static bool IgnoreMapCall(string clause) =>
        Question(clause) || Regex.IsMatch(clause,
            @"\b(?:if|unless|what if|when|as soon as|in case|suppose|imagine|don'?t think|do not think|said|told|quoted|(?:last|previous) (?:game|match)|call out|say|tell me|ping|wasn't missing|isn'?t missing|aren'?t missing|not missing|not mia|not off|not sure if)\b", Rx);
    private static Resolution? MissingLane(string before, double at)
    {
        var match = Regex.Match(before, @"\b(?:(?<side>our|allied|enemy|their|opposing)\s+)?(?<lane>top|mid|middle|bot|bottom|jungle)\s+(?:is\s+)?$", Rx);
        if (!match.Success) return null;
        string lane = match.Groups["lane"].Value.ToLowerInvariant() switch
        { "bottom" => "bot", "middle" => "mid", var value => value };
        bool? ally = match.Groups["side"].Success ? Regex.IsMatch(match.Groups["side"].Value, "^(?:our|allied)$", Rx) : null;
        string label = char.ToUpperInvariant(lane[0]) + lane[1..] + (lane == "jungle" ? "" : " lane");
        var group = new Player
        {
            Champion = label + " (actors unspecified)",
            Role = "team",
            Generic = true,
            Ally = ally,
            Team = ally == true ? -2 : ally == false ? -1 : 0
        };
        return new(group, "lane missing warning", "The lane was called missing. No unique player or destination was identified.", at);
    }

    private static IEnumerable<(int Index, string Category, string Spell, CallState State, Resolution Target, string Kind)> ExtraCalls(
        Utterance u, List<Mention> mentions, List<Player> players, SpellMention[] spells)
    {
        // Preserve offsets for word timing while keeping dotted M.I.A. in one sentence.
        string s = Regex.Replace(u.Text, @"\bm\.i\.a\b", "M I A", Rx);
        foreach (var o in ObjectiveTargets(s).Where(t => t.Kind == "epic"))
        {
            var sides = ClauseBounds(s, o.Index, o.Length);
            if (sides.Start > o.Index || sides.End < o.Index + o.Length) continue;
            string part = s[sides.Start..sides.End];
            if (Question(part) || Regex.IsMatch(part, @"\b(?:if|unless|when|need|let's|killed|did|took|got|rushed|doing)\b", Rx)) continue;
            var timing = ParseTime(s[sides.Start..o.Index], s[(o.Index + o.Length)..sides.End], "Timer", o.Label);
            if (timing == null) continue;
            string objective = char.ToUpperInvariant(o.Label[0]) + o.Label[1..];
            yield return (o.Index, "Timer", objective, timing,
                new(new Player { Champion = objective, Role = "objective" }, "objective timer",
                    "Epic objective named with a timer.", u.At(o.Index).Word.Start), "");
        }

        if (spells.Length == 1 && spells[0].Name == "Flash" && !Question(s))
        {
            foreach (Match group in Regex.Matches(s, @"\b(?<role>" + RoleWord + @")\s+(?:at\s+)?" + TimeValue, Rx))
            {
                if (group.Index <= spells[0].Match.Index || Regex.IsMatch(s[(spells[0].Match.Index + spells[0].Match.Length)..group.Index], @"[.?!]")) continue;
                if (ShortRole(u, group.Groups["role"], players) is { } who)
                    yield return (group.Index, "Summoner", "Flash", Clock(group), who, "");
            }
        }

        foreach (Match sentence in Regex.Matches(s, @"[^.!?;]+[.!?;]?"))
        {
            if (IgnoreMapCall(sentence.Value)) continue;
            int left = sentence.Index, right = left + sentence.Length;
            var lost = new List<(int Index, Resolution Who)>();
            foreach (Match action in Regex.Matches(sentence.Value, LostPattern, Rx))
            {
                int at = left + action.Index;
                string tail = s[(at + action.Length)..right];
                if (Regex.IsMatch(tail, @"^\s+(?:a|an|the|his|her|their|your|my|our|some|any|[0-9]+|cs|farm|xp|gold|health|mana|pings?|shots?|hooks?|abilities|q|w|e|r|ult|flash|wave|waves|smite|creeps?|minions?|stacks?)\b", Rx)) continue;
                var owners = SubjectList(s, left, at, mentions, MissingLink);
                // Only fall back to an unspecified lane if there is no unique roster match.
                if (owners.Count == 0)
                {
                    var laneOwner = RoleBefore(u, left, at, players) ?? MissingLane(s[left..at], u.At(at).Word.Start);
                    if (laneOwner != null) lost.Add((at, laneOwner));
                }
                foreach (var owner in owners) lost.Add((at, Named(owner)));
            }
            foreach (Match prefix in Regex.Matches(sentence.Value, LostPrefix, Rx))
            {
                int at = left + prefix.Index;
                if (Regex.IsMatch(s[left..at], @"\b(?:not|isn't|isnt|aren't|arent|without|is|are|was|were)\s*$", Rx)) continue;
                int start = at + prefix.Length;
                var group = mentions.Where(m => m.Index == start).DistinctBy(m => PlayerKey(m.Player)).ToArray();
                if (group.Length != 1) continue;
                int end = start + group[0].Length;
                if (Regex.IsMatch(s[end..right], @"^[\s,]*(?:'s\s+)?(?:flash|tp|teleport|ultimate|ult|[qwer]|ignite|ping|on purpose|hit|miss)\b", Rx)) continue;
                lost.Add((at, Named(group[0])));
            }
            foreach (var item in lost.DistinctBy(x => PlayerKey(x.Who.Player)))
            {
                var who = item.Who;
                bool jungle = who.Player.Role == "jungle" && who.Player.Ally == false;
                var message = new CallState("missing_warning", "Missing or out of vision", null,
                    Regex.IsMatch(sentence.Value, @"\b(?:maybe|think|might|probably|could)\b", Rx));
                yield return (item.Index, jungle ? "Jungle <15:00" : "Roam", jungle ? "Tracking" : "Roam", message, who, "missing_warning");
            }

            foreach (Match movement in Regex.Matches(sentence.Value,
                @"\b(?:(?:moving|headed|heading|walking|coming|going|rotating|roaming|moving down|moving up)\s+(?:(?:up|down|into|through|towards?|to|in|from|the|our|your)\s+){0,3}(?:river|tri(?:bush)?|pixel|jungle|topside|botside)|(?:roaming|rotating|moving)\s+(?:up|down)(?!\s+(?:to\s+)?(?:mid|top|bot))|on\s+(?:his|her|their)\s+way\s+(?:to\s+)?(?:top|mid|bot|river))\b", Rx))
            {
                int at = left + movement.Index;
                var owners = SubjectList(s, left, at, mentions, MissingLink);
                foreach (var named in owners)
                {
                    var who = Named(named);
                    if (who.Player.Role == "jungle" && who.Player.Ally == false) continue;
                    yield return (at, "Roam", "Roam", new("rotation", movement.Value), who, "");
                }
            }
        }
    }
}
