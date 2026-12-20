using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using MinuAI.Tools.Documents;

namespace MinuAI.Tools.Attachments;

/// <summary>
/// Pulls readable text out of the file types the chat accepts. Office files are
/// read from their XML parts, PDFs from their text operators, and plain text
/// files as UTF-8. Anything else is reported as binary instead of being faked.
/// </summary>
public static class TextExtractor
{
    public sealed record Result(string Kind, string Text, string Note);

    public static Result Extract(string fileName, byte[] bytes)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        try
        {
            return extension switch
            {
                ".docx" => new Result("docx", Docx(bytes), ""),
                ".xlsx" => new Result("xlsx", Xlsx(bytes), ""),
                ".pptx" => new Result("pptx", Pptx(bytes), ""),
                ".pdf" => new Result("pdf", PdfText.Extract(bytes), "pdf_text_best_effort"),
                ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" =>
                    new Result("image", "", "image_not_extracted"),
                _ => Plain(bytes, extension)
            };
        }
        catch (Exception ex)
        {
            return new Result("unknown", "", "extract_failed: " + ex.GetType().Name);
        }
    }

    private static Result Plain(byte[] bytes, string extension)
    {
        if (Array.IndexOf(bytes, (byte)0) >= 0)
            return new Result("binary", "", "binary_file");
        var text = new UTF8Encoding(false, false).GetString(bytes);
        if (text.Length > 400_000) text = text[..400_000] + "\n…(truncated)";
        return new Result(extension.TrimStart('.').Length == 0 ? "text" : extension.TrimStart('.'), text, "");
    }

    private static string Docx(byte[] bytes)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var entry = archive.GetEntry("word/document.xml")
            ?? throw new InvalidDataException("word/document.xml missing");
        using var stream = entry.Open();
        var document = XDocument.Load(stream);
        XNamespace w = Ooxml.NsWord;
        var paragraphs = document.Descendants(w + "p")
            .Select(p => string.Concat(p.Descendants(w + "t").Select(t => t.Value)));
        return string.Join('\n', paragraphs);
    }

    private static string Xlsx(byte[] bytes)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var builder = new StringBuilder();
        foreach (var entry in archive.Entries
                     .Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)
                                 && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
                     .OrderBy(e => e.FullName))
        {
            using var stream = entry.Open();
            var sheet = XDocument.Load(stream);
            XNamespace s = Ooxml.NsSpreadsheet;
            foreach (var row in sheet.Descendants(s + "row"))
            {
                var cells = row.Descendants(s + "c").Select(cell =>
                {
                    var inline = cell.Descendants(s + "t").FirstOrDefault()?.Value;
                    if (!string.IsNullOrEmpty(inline)) return inline;
                    return cell.Descendants(s + "v").FirstOrDefault()?.Value ?? "";
                });
                builder.AppendLine(string.Join(" | ", cells));
            }
        }
        return builder.ToString();
    }

    private static string Pptx(byte[] bytes)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var builder = new StringBuilder();
        foreach (var entry in archive.Entries
                     .Where(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal)
                                 && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
                     .OrderBy(e => e.FullName))
        {
            using var stream = entry.Open();
            var slide = XDocument.Load(stream);
            XNamespace a = Ooxml.NsDrawing;
            builder.AppendLine("## " + entry.FullName);
            foreach (var paragraph in slide.Descendants(a + "p"))
            {
                var text = string.Concat(paragraph.Descendants(a + "t").Select(t => t.Value));
                if (text.Length > 0) builder.AppendLine(text);
            }
        }
        return builder.ToString();
    }
}

/// <summary>
/// Best-effort text extraction for PDFs: decompresses Flate streams and reads
/// literal and hex strings used by Tj/TJ. Glyph-id encoded fonts (Identity-H)
/// are not decoded; the caller is told this is best effort.
/// </summary>
public static class PdfText
{
    public static string Extract(byte[] pdf)
    {
        var raw = Encoding.Latin1.GetString(pdf);
        var builder = new StringBuilder();
        var index = 0;
        while (true)
        {
            index = raw.IndexOf("stream", index, StringComparison.Ordinal);
            if (index < 0) break;
            var start = index + "stream".Length;
            if (start < raw.Length && raw[start] == '\r') start++;
            if (start < raw.Length && raw[start] == '\n') start++;
            var end = raw.IndexOf("endstream", start, StringComparison.Ordinal);
            if (end < 0) break;
            var slice = pdf[start..end];
            index = end + "endstream".Length;

            byte[] data;
            try
            {
                using var input = new MemoryStream(slice);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                data = output.ToArray();
            }
            catch
            {
                data = slice;
            }
            var content = Encoding.Latin1.GetString(data);
            if (content.Contains("Tj", StringComparison.Ordinal) ||
                content.Contains("TJ", StringComparison.Ordinal))
                ReadOperators(content, builder);
        }
        return builder.ToString().Trim();
    }

    private static void ReadOperators(string content, StringBuilder builder)
    {
        for (var i = 0; i < content.Length; i++)
        {
            var ch = content[i];
            if (ch == '(')
            {
                var text = new StringBuilder();
                i++;
                while (i < content.Length && content[i] != ')')
                {
                    if (content[i] == '\\' && i + 1 < content.Length)
                    {
                        i++;
                        text.Append(content[i] switch
                        {
                            'n' => '\n',
                            'r' => '\r',
                            't' => '\t',
                            _ => content[i]
                        });
                    }
                    else
                    {
                        text.Append(content[i]);
                    }
                    i++;
                }
                var value = text.ToString();
                if (value.Length > 0) builder.Append(value);
            }
            else if (ch == '<' && i + 1 < content.Length && content[i + 1] != '<')
            {
                var close = content.IndexOf('>', i);
                if (close < 0) break;
                var hex = content[(i + 1)..close];
                var bytes = new List<byte>();
                for (var h = 0; h + 1 < hex.Length; h += 2)
                {
                    if (byte.TryParse(hex.AsSpan(h, 2), System.Globalization.NumberStyles.HexNumber,
                            null, out var value)) bytes.Add(value);
                }
                builder.Append(Encoding.Latin1.GetString(bytes.ToArray()));
                i = close;
            }
            else if (ch == 'T' && i + 1 < content.Length && (content[i + 1] == 'j' || content[i + 1] == 'J'))
            {
                builder.Append(' ');
            }
        }
    }
}
