namespace HeliumTranscribe.Core;

/// <summary>
/// Joins section texts. Neighbouring sections overlap by ~1.5 s of audio, so the
/// end of one text often repeats the start of the next. We drop the duplicated
/// opening words of the new section (word match ignores case and punctuation).
/// </summary>
public static class Stitcher
{
    public static string Append(string existing, string next)
    {
        existing = (existing ?? string.Empty).Trim();
        next = (next ?? string.Empty).Trim();
        if (existing.Length == 0) return next;
        if (next.Length == 0) return existing;

        var a = existing.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var b = next.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var maxOverlap = Math.Min(Math.Min(a.Length, b.Length), 24);
        var drop = 0;
        for (var k = maxOverlap; k >= 2; k--)
        {
            var match = true;
            for (var i = 0; i < k; i++)
            {
                if (Normalize(a[a.Length - k + i]) != Normalize(b[i])) { match = false; break; }
            }
            if (match) { drop = k; break; }
        }
        var rest = string.Join(' ', b.Skip(drop));
        return rest.Length == 0 ? existing : existing + " " + rest;
    }

    /// <summary>
    /// Removes the duplicated opening words of <paramref name="next"/> that
    /// already end <paramref name="previous"/> (the ~1.5 s audio overlap).
    /// Applied when a section completes so the on-screen transcript, TXT and
    /// SRT exports are all clean, not just Copy. Found on Halo's first real
    /// file, 2026-12-31: every join repeated its overlap phrase.
    /// </summary>
    public static string TrimOverlap(string previous, string next)
    {
        previous = (previous ?? string.Empty).Trim();
        next = (next ?? string.Empty).Trim();
        if (previous.Length == 0 || next.Length == 0) return next;

        var a = previous.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var b = next.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var maxOverlap = Math.Min(Math.Min(a.Length, b.Length), 24);
        for (var k = maxOverlap; k >= 2; k--)
        {
            var match = true;
            for (var i = 0; i < k; i++)
            {
                if (Normalize(a[a.Length - k + i]) != Normalize(b[i])) { match = false; break; }
            }
            if (match) return string.Join(' ', b.Skip(k));
        }
        return next;
    }

    public static string StitchAll(IEnumerable<TranscriptSection> sections)
    {
        var text = string.Empty;
        foreach (var s in sections.OrderBy(s => s.Index))
            text = Append(text, s.Text);
        return text;
    }

    private static string Normalize(string word) =>
        new string(word.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
}
