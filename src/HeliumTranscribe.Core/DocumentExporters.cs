using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace HeliumTranscribe.Core;

/// <summary>
/// Document exports (Halo, 2026-12-31: "export to pdf, word, text and
/// other relevant formats"). Hand-rolled in Core, zero dependencies:
/// .docx is a zip of OOXML, .pdf is a small text-PDF writer (Helvetica,
/// WinAnsi encoding — Latin accents like Portuguese ã/ç/é survive;
/// characters outside WinAnsi become '?', never a broken file).
/// Timestamps ride along as subtle headings, matching the Edit sections.
/// Edited sections are exported as-is (callers flush pending edits first).
/// </summary>
public static partial class Exporters
{
    private static List<TranscriptSection> Clean(IReadOnlyList<TranscriptSection> sections) =>
        sections.OrderBy(s => s.Index).Where(s => !string.IsNullOrWhiteSpace(s.Text)).ToList();

    // ===== WebVTT =====
    public static string ToVtt(IReadOnlyList<TranscriptSection> sections)
    {
        var sb = new StringBuilder("WEBVTT\n\n");
        foreach (var s in Clean(sections))
        {
            var end = s.End > s.Start ? s.End : s.Start + TimeSpan.FromSeconds(2);
            sb.Append(VttStamp(s.Start)).Append(" --> ").AppendLine(VttStamp(end));
            if (!string.IsNullOrWhiteSpace(s.Speaker)) sb.Append(s.Speaker).Append(": ");
            sb.AppendLine(Wrap(s.Text.Trim(), 42)).AppendLine();
        }
        return sb.ToString();
    }

    private static string VttStamp(TimeSpan t) =>
        $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";

    // ===== Markdown =====
    public static string ToMarkdown(IReadOnlyList<TranscriptSection> sections, string title)
    {
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(title).AppendLine();
        sb.Append("*Transcribed with Helium Transcribe · ")
          .Append(DateTime.Now.ToString("d MMMM yyyy")).AppendLine("*").AppendLine();
        foreach (var s in Clean(sections))
        {
            sb.Append("**[").Append(Stamp(s.Start)).Append("]**");
            if (!string.IsNullOrWhiteSpace(s.Speaker)) sb.Append(' ').Append(s.Speaker).Append(':');
            sb.AppendLine().AppendLine(s.Text.Trim()).AppendLine();
        }
        return sb.ToString();
    }

    // ===== JSON (developers / pipelines) =====
    public static string ToJson(IReadOnlyList<TranscriptSection> sections, string title)
    {
        var payload = new
        {
            title,
            exportedUtc = DateTimeOffset.UtcNow,
            generator = $"Helium Transcribe {AppVersion.Display}",
            sections = Clean(sections).Select(s => new
            {
                index = s.Index,
                startSeconds = Math.Round(s.Start.TotalSeconds, 3),
                endSeconds = Math.Round(s.End.TotalSeconds, 3),
                speaker = s.Speaker,
                edited = s.Edited,
                text = s.Text.Trim(),
            }),
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    // ===== Word (.docx, real OOXML) =====
    public static byte[] ToDocx(IReadOnlyList<TranscriptSection> sections, string title)
    {
        string Esc(string t) => t.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                                 .Replace("\"", "&quot;");
        var body = new StringBuilder();
        void Para(string text, int halfPoints, bool bold = false, string? color = null, int after = 120)
        {
            body.Append("<w:p><w:pPr><w:spacing w:after=\"").Append(after).Append("\"/></w:pPr><w:r><w:rPr>");
            if (bold) body.Append("<w:b/>");
            body.Append("<w:sz w:val=\"").Append(halfPoints).Append("\"/>");
            if (color is not null) body.Append("<w:color w:val=\"").Append(color).Append("\"/>");
            body.Append("</w:rPr><w:t xml:space=\"preserve\">").Append(Esc(text)).Append("</w:t></w:r></w:p>");
        }
        Para(title, 36, bold: true, after: 60);
        Para($"Transcribed with Helium Transcribe · {DateTime.Now:d MMMM yyyy}", 20, color: "777777", after: 300);
        foreach (var s in Clean(sections))
        {
            var head = $"[{Stamp(s.Start)}]" +
                       (string.IsNullOrWhiteSpace(s.Speaker) ? "" : $"  {s.Speaker}");
            Para(head, 19, bold: true, color: "C94E2C", after: 40);
            Para(s.Text.Trim(), 22, after: 240);
        }
        var document =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
            "<w:body>" + body +
            "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/>" +
            "<w:pgMar w:top=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:right=\"1134\"/></w:sectPr>" +
            "</w:body></w:document>";
        const string contentTypes =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
            "</Types>";
        const string rels =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
            "</Relationships>";
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Entry(string name, string content)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(content);
            }
            Entry("[Content_Types].xml", contentTypes);
            Entry("_rels/.rels", rels);
            Entry("word/document.xml", document);
        }
        return ms.ToArray();
    }

    // ===== PDF (small text writer, A4) =====
    public static byte[] ToPdf(IReadOnlyList<TranscriptSection> sections, string title)
    {
        // Build display lines: (text, font, size, leading, r,g,b, spaceBefore)
        var lines = new List<(string Text, string Font, int Size, int Lead, string Color, int Before)>();
        foreach (var l in Wrap(title, 44).Split('\n'))
            lines.Add((l.Trim(), "F2", 18, 22, "0.15 0.13 0.11", 0));
        lines.Add(($"Transcribed with Helium Transcribe - {DateTime.Now:d MMMM yyyy}",
            "F1", 10, 14, "0.45 0.45 0.45", 2));
        foreach (var s in Clean(sections))
        {
            var head = $"[{Stamp(s.Start)}]" +
                       (string.IsNullOrWhiteSpace(s.Speaker) ? "" : $"  {s.Speaker}");
            lines.Add((head, "F2", 10, 13, "0.79 0.31 0.17", 14));
            foreach (var l in Wrap(s.Text.Trim(), 88).Split('\n'))
                lines.Add((l.Trim(), "F1", 11, 15, "0.15 0.13 0.11", 0));
        }

        const int pageW = 595, pageH = 842, margin = 56;
        var pages = new List<List<string>>();
        var page = new List<string>();
        var y = pageH - margin;
        foreach (var (text, font, size, lead, color, before) in lines)
        {
            if (y - before - lead < margin) { pages.Add(page); page = new(); y = pageH - margin; }
            y -= before;
            page.Add($"BT /{font} {size} Tf {color} rg {margin} {y - size} Td ({PdfEscape(text)}) Tj ET");
            y -= lead;
        }
        pages.Add(page);

        // Assemble objects with byte-accurate xref (Latin-1 = WinAnsi subset).
        var enc = Encoding.Latin1;
        using var ms = new MemoryStream();
        var offsets = new List<long>();
        void Raw(string s) { var b = enc.GetBytes(s); ms.Write(b, 0, b.Length); }
        void Obj(int n, string content)
        {
            while (offsets.Count < n) offsets.Add(0);
            offsets[n - 1] = ms.Position;
            Raw($"{n} 0 obj\n{content}\nendobj\n");
        }
        Raw("%PDF-1.4\n");
        // 1 catalog, 2 pages, 3/4 fonts, then page+content pairs.
        var pageObjNums = pages.Select((_, i) => 5 + i * 2).ToList();
        Obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
        Obj(2, $"<< /Type /Pages /Kids [{string.Join(" ", pageObjNums.Select(n => $"{n} 0 R"))}] /Count {pages.Count} >>");
        Obj(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Obj(4, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        for (var i = 0; i < pages.Count; i++)
        {
            var content = string.Join("\n", pages[i]);
            Obj(pageObjNums[i],
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {pageW} {pageH}] " +
                $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {pageObjNums[i] + 1} 0 R >>");
            Obj(pageObjNums[i] + 1, $"<< /Length {enc.GetByteCount(content)} >>\nstream\n{content}\nendstream");
        }
        var xrefAt = ms.Position;
        var total = 4 + pages.Count * 2;
        Raw($"xref\n0 {total + 1}\n0000000000 65535 f \n");
        for (var n = 1; n <= total; n++) Raw($"{offsets[n - 1]:0000000000} 00000 n \n");
        Raw($"trailer\n<< /Size {total + 1} /Root 1 0 R >>\nstartxref\n{xrefAt}\n%%EOF");
        return ms.ToArray();
    }

    /// <summary>WinAnsi-safe: Latin-1 accents pass through, common smart
    /// punctuation maps to WinAnsi slots, anything else becomes '?'.</summary>
    private static string PdfEscape(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            var c = ch switch
            {
                '‘' or '’' => '\'',
                '“' or '”' => '"',
                '–' or '—' => '-',
                '…' => '.',
                '·' => '-',
                _ => ch,
            };
            if (c is '(' or ')' or '\\') sb.Append('\\');
            sb.Append(c <= 0xFF && !char.IsControl(c) ? c : '?');
        }
        return sb.ToString();
    }
}
