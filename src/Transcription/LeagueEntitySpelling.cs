using System.Text.RegularExpressions;

namespace League_Data_Recorder;

/// <summary>Recovers tokenization and repeated-letter variants, never arbitrary fuzzy guesses.</summary>
internal static class LeagueEntitySpelling
{
    private sealed record Candidate(string Name, string Form, string Kind, string? Context = null);

    internal static IEnumerable<TranscriptCorrectionRule> BuildRules(List<WordResult> words, TranscriptVocabulary vocabulary)
    {
        if (vocabulary.Match is not { } match) yield break;
        var disabled = vocabulary.Rules.Where(r => !r.Enabled).Select(r => r.Canonical).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var knownForms = match.Champions.Concat(match.Items).Concat(match.Abilities).Concat(match.SummonerSpells)
            .SelectMany(e => e.Terms).Select(PhraseKey).ToHashSet(StringComparer.Ordinal);
        var all = match.Champions.SelectMany(e => Forms(e, "champion"))
            .Concat(match.Items.SelectMany(e => Forms(e, "item")))
            .Concat(match.Abilities.SelectMany(e => Forms(e, "ability")))
            .Concat(QualifiedForms(match))
            .Where(c => LeagueAliasCatalog.Key(c.Form).Length >= 4).ToArray();
        var candidates = all.Where(c => c.Kind != "qualified spell")
            .GroupBy(c => Shape(c.Form)).ToDictionary(g => g.Key, g => g.Distinct().ToArray());
        // Never collapse repeated letters across a name/slot boundary: Gnar R and Gnar differ.
        var qualified = all.Where(c => c.Kind == "qualified spell")
            .GroupBy(c => LeagueAliasCatalog.Key(c.Form)).ToDictionary(g => g.Key, g => g.Distinct().ToArray());
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < words.Count; i++)
        {
            if (words[i].SpeakerSource == "asr_gap" || words[i].OverlappingSpeech) continue;
            for (int count = 1; count <= 3 && i + count <= words.Count; count++)
            {
                if (count > 1 && (words[i + count - 1].Speaker != words[i].Speaker
                    || words[i + count - 1].OverlappingSpeech
                    || TranscriptPostProcessor.EndsSentence(words[i + count - 2])
                    || words[i + count - 1].Start < words[i + count - 2].Start
                    || words[i + count - 1].Start - words[i + count - 2].End > 0.45)) break;
                string spoken = string.Join(' ', words.Skip(i).Take(count).Select(w => w.Word.Trim()));
                bool possessive = TranscriptPostProcessor.Key(words[i + count - 1].Word).EndsWith("'s", StringComparison.Ordinal);
                string bare = possessive ? Regex.Replace(spoken, @"['’]s(?=[^\p{L}\p{N}]*$)", "", RegexOptions.IgnoreCase) : spoken;
                var found = (candidates.GetValueOrDefault(Shape(bare)) ?? [])
                    .Concat(count == 1 ? qualified.GetValueOrDefault(LeagueAliasCatalog.Key(bare)) ?? [] : []).ToArray();
                if (found.Length == 0) continue;
                // Check all competing match entities, including those opting out of alias expansion.
                string[] owners = found.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (owners.Length != 1) continue;
                var candidate = found[0];
                if (disabled.Contains(candidate.Name) || candidate.Context is not null && disabled.Contains(candidate.Context)) continue;
                string sourceKey = string.Join(' ', Regex.Split(bare, @"\s+").Select(TranscriptPostProcessor.Key));
                string targetKey = string.Join(' ', Regex.Split(candidate.Name, @"\s+").Select(TranscriptPostProcessor.Key));
                if (sourceKey == targetKey || knownForms.Contains(sourceKey) || sourceKey.Length < 4 || !seen.Add(sourceKey)) continue;
                // Whitespace variants cannot combine normal short words into a champion name.
                if (count > 1 && words.Skip(i).Take(count).Any(w => TranscriptPostProcessor.Key(w.Word).Length < 2)) continue;
                if (count > 1 && !found.Any(c => c.Form.Contains(' '))) continue;
                yield return new TranscriptCorrectionRule
                {
                    Canonical = candidate.Name, Aliases = [bare.Trim().Trim('.', ',', '!', '?', ';', ':', '"')],
                    ContextTerm = candidate.Context,
                    FromAliasCatalog = true, CatalogKind = candidate.Kind,
                    CorrectionReason = "Unique match entity with the same letters after normalizing spacing, punctuation and repeated letters; no fuzzy substitution.",
                };
            }
        }

        static IEnumerable<Candidate> Forms(LeagueVocabularyEntity e, string kind)
        {
            yield return new(e.Name, e.Name, kind);
            // Explicit [] means preserve shorthand, including item and ability names.
            foreach (string alias in e.PostProcessingAliases ?? e.Aliases)
                if (alias.Length >= 4) yield return new(e.Name, alias, kind);
        }
    }

    private static string Shape(string text) => Regex.Replace(LeagueAliasCatalog.Key(text), @"(.)\1+", "$1");
    private static string PhraseKey(string text) => string.Join(' ', Regex.Split(text.Trim(), @"\s+").Select(TranscriptPostProcessor.Key));

    private static IEnumerable<Candidate> QualifiedForms(LeagueMatchVocabulary match)
    {
        foreach (var champion in match.Champions)
        {
            foreach (var ability in match.Abilities.Where(a => a.ChampionId?.ToString() == champion.Id && a.Slot is not null))
            {
                string slot = ability.Slot == "R" ? "ult" : ability.Slot == "P" ? "passive" : ability.Slot!;
                foreach (string name in champion.Terms)
                foreach (string form in ability.Slot == "R" ? new[] { "ult", "ulti", "ultimate", "R" } : new[] { slot })
                    yield return new(champion.Name + " " + slot, name + " " + form, "qualified spell", champion.Name);
            }
            foreach (var spell in match.SummonerSpells)
            foreach (string name in champion.Terms)
            foreach (string form in spell.Terms)
                yield return new(champion.Name + " " + form, name + " " + form, "qualified spell", champion.Name);
        }
    }
}
