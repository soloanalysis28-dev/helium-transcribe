namespace HeliumTranscribe.Core;

/// <summary>
/// Automatic name recognition, Halo's ask 2026-12-31: the model mangled
/// Melchizedek/Abram/Heiser because every section was transcribed in
/// isolation and re-guessed every name. This harvests likely proper names
/// from finished sections (capitalised words mid-sentence, capitalised
/// sequences like "Sylvester Stallone") so the Runner can feed them back
/// into the next section's prompt. Once the model spells a name right once,
/// later sections lock onto that spelling — no user dictionary needed.
/// Limit: the very first mention can still be wrong; harvesting locks in
/// from the first correct spelling onward.
/// </summary>
public sealed class NameHarvester
{
    private readonly Dictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _casing = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _order = new();

    // Capitalised at sentence start is grammar, not a name; these are also
    // excluded mid-sentence (pronouns, days/months are kept — they are
    // legitimately capitalised and harmless in a prompt).
    private static readonly HashSet<string> Stopwords = new(StringComparer.OrdinalIgnoreCase)
    {
        "I", "The", "And", "But", "Or", "So", "Then", "Now", "Well", "Yes", "No",
        "He", "She", "It", "They", "We", "You", "This", "That", "There", "Here",
        "What", "When", "Where", "Why", "How", "Who", "If", "In", "On", "At",
        "To", "For", "With", "As", "By", "From", "An", "A", "My", "His", "Her",
        "Their", "Our", "Your", "Its", "Just", "Like", "One", "Two", "First",
    };

    public int Count => _counts.Count;

    public void Harvest(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var words = Tokenize(text);
        var i = 0;
        while (i < words.Count)
        {
            var (word, sentenceStart, _) = words[i];
            if (sentenceStart || !IsNameWord(word))
            {
                i++;
                continue;
            }
            // Capitalised sequence: "Sylvester Stallone", "New York".
            // A comma/semicolon between words breaks the sequence, so a
            // list "Abram, Isaac, Jacob" stays three names, not one.
            var j = i;
            while (j + 1 < words.Count && !words[j + 1].SentenceStart &&
                   !words[j + 1].BreakBefore && IsNameWord(words[j + 1].Word))
                j++;
            if (j > i)
            {
                Add(string.Join(' ', words.Skip(i).Take(j - i + 1).Select(w => Clean(w.Word))));
                i = j + 1;
            }
            else
            {
                Add(Clean(word));
                i++;
            }
        }
    }

    /// <summary>Most frequent harvested names first; ties keep first-seen order.</summary>
    public IReadOnlyList<string> TopNames(int max)
    {
        if (max <= 0) return Array.Empty<string>();
        return _order
            .OrderByDescending(n => _counts[n]) // stable: ties keep first-seen order
            .Take(max)
            .Select(n => _casing[n])
            .ToList();
    }

    private void Add(string name)
    {
        if (name.Length < 2 || Stopwords.Contains(name)) return;
        if (!_counts.ContainsKey(name))
        {
            _counts[name] = 0;
            _casing[name] = name;
            _order.Add(name);
        }
        _counts[name]++;
    }

    private static string Clean(string word) =>
        word.EndsWith("'s", StringComparison.OrdinalIgnoreCase) ? word[..^2] : word;

    private static bool IsNameWord(string word)
    {
        var w = Clean(word);
        if (w.Length < 2 || Stopwords.Contains(w)) return false;
        if (!char.IsUpper(w[0])) return false;
        // Titlecase or mixed (McDonald, O'Brien); skip ALL-CAPS shouting.
        return w.Skip(1).Any(char.IsLower);
    }

    private static List<(string Word, bool SentenceStart, bool BreakBefore)> Tokenize(string text)
    {
        var words = new List<(string, bool, bool)>();
        var sentenceStart = true;
        var breakBefore = false;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsLetter(c))
            {
                var start = i;
                while (i < text.Length &&
                       (char.IsLetter(text[i]) ||
                        ((text[i] == '\'' || text[i] == '-') && i + 1 < text.Length && char.IsLetter(text[i + 1]))))
                    i++;
                words.Add((text[start..i], sentenceStart, breakBefore));
                sentenceStart = false;
                breakBefore = false;
            }
            else
            {
                if (c is '.' or '!' or '?' or '…') sentenceStart = true;
                else if (c is ',' or ';' or ':' or '(' or ')' or '—' or '–') breakBefore = true;
                i++;
            }
        }
        return words;
    }
}

/// <summary>
/// Builds the Whisper prompt for one section: user dictionary names first
/// (they outrank harvested ones), then top harvested names, then the tail
/// of the previous section so spelling, style and topic carry across the
/// join. Whisper's prompt budget is ~224 tokens; names + a ~200-char tail
/// stays well under it.
/// </summary>
public static class PromptBuilder
{
    public const int MaxHarvestedNames = 12;
    public const int TailChars = 200;
    public const int MaxPromptChars = 720;

    public static string TailOf(string? text, int maxChars = TailChars)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var t = text.Trim();
        if (t.Length <= maxChars) return t;
        var cut = t.Length - maxChars;
        var space = t.IndexOf(' ', cut);
        return space >= 0 ? t[(space + 1)..] : t[cut..];
    }

    public static string Build(
        IReadOnlyList<string> userNames,
        IReadOnlyList<string> harvestedNames,
        string? previousText)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in userNames.Concat(harvestedNames))
        {
            var name = n?.Trim();
            if (!string.IsNullOrEmpty(name) && seen.Add(name)) names.Add(name);
        }

        var parts = new List<string>();
        if (names.Count > 0)
            parts.Add("Names: " + string.Join(", ", names) + ".");
        var tail = TailOf(previousText);
        if (tail.Length > 0)
            parts.Add(tail);

        var prompt = string.Join(' ', parts);
        if (prompt.Length > MaxPromptChars)
        {
            // Keep the names (highest value), trim the tail from the front.
            var namesPart = names.Count > 0 ? parts[0] : string.Empty;
            var room = MaxPromptChars - namesPart.Length - 1;
            prompt = room > 40
                ? namesPart + " " + TailOf(tail, room)
                : namesPart[..Math.Min(namesPart.Length, MaxPromptChars)];
        }
        return prompt.Trim();
    }
}
