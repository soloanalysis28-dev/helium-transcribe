using System.Text;

namespace HeliumTranscribe.Core;

public static partial class Exporters
{
    public static string ToTxt(IReadOnlyList<TranscriptSection> sections, bool timestamps = true)
    {
        var sb = new StringBuilder();
        foreach (var s in sections.OrderBy(s => s.Index))
        {
            if (string.IsNullOrWhiteSpace(s.Text)) continue;
            if (timestamps) sb.Append('[').Append(Stamp(s.Start)).Append("] ");
            if (!string.IsNullOrWhiteSpace(s.Speaker)) sb.Append(s.Speaker).Append(": ");
            sb.AppendLine(s.Text.Trim());
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    public static string ToSrt(IReadOnlyList<TranscriptSection> sections)
    {
        var sb = new StringBuilder();
        var cue = 1;
        foreach (var s in sections.OrderBy(s => s.Index))
        {
            if (string.IsNullOrWhiteSpace(s.Text)) continue;
            var end = s.End > s.Start ? s.End : s.Start + TimeSpan.FromSeconds(2);
            sb.AppendLine(cue++.ToString());
            sb.Append(SrtStamp(s.Start)).Append(" --> ").AppendLine(SrtStamp(end));
            if (!string.IsNullOrWhiteSpace(s.Speaker)) sb.Append(s.Speaker).Append(": ");
            sb.AppendLine(Wrap(s.Text.Trim(), 42));
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public static string Stamp(TimeSpan t) =>
        t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes:00}:{t.Seconds:00}";

    private static string SrtStamp(TimeSpan t) =>
        $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}";

    private static string Wrap(string text, int width)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>();
        var line = string.Empty;
        foreach (var w in words)
        {
            if (line.Length > 0 && line.Length + 1 + w.Length > width)
            {
                lines.Add(line);
                line = w;
            }
            else line = line.Length == 0 ? w : line + " " + w;
        }
        if (line.Length > 0) lines.Add(line);
        return string.Join(Environment.NewLine, lines);
    }
}
