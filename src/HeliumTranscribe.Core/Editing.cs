namespace HeliumTranscribe.Core;

/// <summary>
/// Edit-tab logic (Halo's ask, 2026-12-31): listen to a section, fix the
/// names/spellings the model got wrong, and the app learns from the
/// correction. Applying an edit marks the section Edited (persisted in the
/// job store, so resume and export use the fixed text), and any capitalised
/// name the edit introduces that is not already in the user's Names
/// dictionary is offered back for learning — fix Melchizedek once, the next
/// file spells it right automatically.
/// </summary>
public static class TranscriptEditor
{
    /// <summary>Dictionary growth cap: learned names stop being added past
    /// this, so a paste of a capitalised document can't flood Names.</summary>
    public const int MaxDictionaryNames = 200;

    /// <summary>Most names learned from a single section edit.</summary>
    public const int MaxLearnedPerEdit = 5;

    // Capitalised grammar, not names. Mirrors NameHarvester's stopwords;
    // duplicated small on purpose so edit-learning can also consider
    // sentence-start corrections ("Melchizedek was…" at a section start),
    // which the harvester deliberately ignores.
    private static readonly HashSet<string> Stopwords = new(StringComparer.OrdinalIgnoreCase)
    {
        "I", "The", "And", "But", "Or", "So", "Then", "Now", "Well", "Yes", "No",
        "He", "She", "It", "They", "We", "You", "This", "That", "There", "Here",
        "What", "When", "Where", "Why", "How", "Who", "If", "In", "On", "At",
        "To", "For", "With", "As", "By", "From", "An", "A", "My", "His", "Her",
        "Their", "Our", "Your", "Its", "Just", "Like", "One", "Two", "First",
        "After", "Before", "While", "Because", "However", "Also",
    };

    /// <summary>Returns the section with the edited text. Unchanged text
    /// returns the section as-is (no spurious Edited mark).</summary>
    public static TranscriptSection ApplyEdit(TranscriptSection section, string? newText)
    {
        var text = (newText ?? string.Empty).Trim();
        if (text == section.Text) return section;
        return section with { Text = text, Edited = true };
    }

    /// <summary>
    /// Plausible names an edit introduces: capitalised words (and
    /// capitalised sequences, via <see cref="NameHarvester"/>) present in
    /// the new text, absent from the old text, and not already in the
    /// dictionary. Sentence-start corrections count too, provided the word
    /// is new, at least 3 letters, title/mixed case (not ALL-CAPS), and not
    /// a stopword. Capped at <see cref="MaxLearnedPerEdit"/>.
    /// </summary>
    public static IReadOnlyList<string> NewNamesFromEdit(
        string? oldText, string? newText, IReadOnlyList<string> existingNames)
    {
        if (string.IsNullOrWhiteSpace(newText)) return Array.Empty<string>();
        var existing = new HashSet<string>(
            existingNames.Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
        var oldWords = new HashSet<string>(
            Words(oldText), StringComparer.OrdinalIgnoreCase);

        var learned = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Consider(string candidate)
        {
            var name = candidate.Trim();
            if (learned.Count >= MaxLearnedPerEdit) return;
            if (name.Length < 3 || Stopwords.Contains(name)) return;
            if (existing.Contains(name) || !seen.Add(name)) return;
            // A name already spelled that way in the old text was not
            // introduced by this edit.
            if (name.Split(' ').All(w => oldWords.Contains(w))) return;
            learned.Add(name);
        }

        // Capitalised sequences / mid-sentence names first (highest signal).
        var harvester = new NameHarvester();
        harvester.Harvest(newText);
        foreach (var name in harvester.TopNames(24)) Consider(name);

        // Then single capitalised words anywhere (covers a correction at
        // the very start of a section, which the harvester skips).
        foreach (var word in Words(newText))
        {
            if (IsPlausibleName(word)) Consider(word);
        }

        return learned;
    }

    private static bool IsPlausibleName(string word)
    {
        var w = word.EndsWith("'s", StringComparison.OrdinalIgnoreCase) ? word[..^2] : word;
        if (w.Length < 3 || Stopwords.Contains(w)) return false;
        if (!char.IsUpper(w[0])) return false;
        return w.Skip(1).Any(char.IsLower); // title/mixed case, not ALL-CAPS
    }

    private static IEnumerable<string> Words(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        var i = 0;
        while (i < text.Length)
        {
            if (char.IsLetter(text[i]))
            {
                var start = i;
                while (i < text.Length &&
                       (char.IsLetter(text[i]) ||
                        ((text[i] == '\'' || text[i] == '-') &&
                         i + 1 < text.Length && char.IsLetter(text[i + 1]))))
                    i++;
                var word = text[start..i];
                yield return word.EndsWith("'s", StringComparison.OrdinalIgnoreCase)
                    ? word[..^2] : word;
            }
            else i++;
        }
    }
}
