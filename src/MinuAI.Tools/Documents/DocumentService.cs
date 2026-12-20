using System.IO.Compression;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using MinuAI.Tools.Pdf;

namespace MinuAI.Tools.Documents;

public sealed record DocumentResult(
    bool Ok,
    string Kind,
    string Path,
    string Verify,
    string Error = "");

/// <summary>
/// Generates real Office/PDF files from a simple text body and re-opens each
/// result to prove it is a valid package with the expected content.
/// </summary>
public sealed class DocumentService
{
    private readonly PdfRenderer _pdf;

    public DocumentService(PdfRenderer? pdf = null) => _pdf = pdf ?? new PdfRenderer();

    public DocumentResult Generate(string kind, string title, string body, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var safe = SafeName(string.IsNullOrWhiteSpace(title) ? "document" : title);
        try
        {
            return kind switch
            {
                "docx" => Write(outputDir, safe, ".docx", DocxWriter.Build(DocSpec(title, body)), VerifyDocx),
                "xlsx" => Write(outputDir, safe, ".xlsx", XlsxWriter.Build(SheetSpec(title, body)), VerifyXlsx),
                "pptx" => Write(outputDir, safe, ".pptx", PptxWriter.Build(DeckSpec(title, body)), VerifyPptx),
                "pdf" => Write(outputDir, safe, ".pdf", Pdf(title, body), VerifyPdf),
                _ => new DocumentResult(false, kind, "", "", "unsupported_kind")
            };
        }
        catch (Exception ex)
        {
            return new DocumentResult(false, kind, "", "", ex.GetType().Name + ": " + ex.Message);
        }
    }

    private DocumentResult Write(string dir, string safe, string extension, byte[] bytes,
        Func<string, string> verify)
    {
        var path = Path.Combine(dir, safe + "-"
            + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + extension);
        File.WriteAllBytes(path, bytes);
        var verifyText = verify(path);
        return new DocumentResult(true, extension.TrimStart('.'), path, verifyText);
    }

    public static DocSpec DocSpec(string title, string body)
    {
        var blocks = new List<DocBlock>();
        foreach (var raw in (body ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("# ", StringComparison.Ordinal))
                blocks.Add(new DocBlock(line[2..], Heading: true));
            else if (line.StartsWith("- ", StringComparison.Ordinal))
                blocks.Add(new DocBlock(line[2..], Bullet: true));
            else
                blocks.Add(new DocBlock(line));
        }
        return new DocSpec(title, blocks);
    }

    public static SheetSpec SheetSpec(string title, string body)
    {
        var rows = new List<IReadOnlyList<SheetCell>>();
        foreach (var raw in (body ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var cells = raw.Split('|').Select(cell => cell.Trim()).ToList();
            var isHeader = rows.Count == 0;
            var row = new List<SheetCell>();
            foreach (var cell in cells)
            {
                if (cell.StartsWith('='))
                    row.Add(new SheetCell("", cell, isHeader));
                else
                    row.Add(new SheetCell(cell, null, isHeader, isHeader));
            }
            rows.Add(row);
        }
        if (rows.Count == 0) rows.Add(new[] { new SheetCell("", null, true, true) });
        return new SheetSpec(title, rows, rows.Count >= 3 ? title : null);
    }

    public static DeckSpec DeckSpec(string title, string body)
    {
        var slides = new List<SlideSpec>();
        SlideSpec? current = null;
        var bullets = new List<string>();
        void Flush()
        {
            if (current is not null) slides.Add(current with { Bullets = bullets.ToArray() });
            bullets = new List<string>();
        }
        foreach (var raw in (body ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                Flush();
                current = new SlideSpec(line[2..], Array.Empty<string>());
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                bullets.Add(line[2..]);
            }
            else if (line.Length > 0)
            {
                bullets.Add(line);
            }
        }
        Flush();
        if (slides.Count == 0) slides.Add(new SlideSpec(title, new[] { body ?? "" }));
        return new DeckSpec(title, slides);
    }

    private byte[] Pdf(string title, string body)
    {
        var paragraphs = new List<PdfParagraph>();
        foreach (var raw in (body ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("# ", StringComparison.Ordinal))
                paragraphs.Add(new PdfParagraph(line[2..], Heading: true));
            else if (line.StartsWith("- ", StringComparison.Ordinal))
                paragraphs.Add(new PdfParagraph("• " + line[2..]));
            else
                paragraphs.Add(new PdfParagraph(line));
        }
        return _pdf.Build(new PdfDocumentSpec(title, paragraphs));
    }

    // ---------- verification: reopen the produced file ----------

    public static string VerifyDocx(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        Require(archive, "[Content_Types].xml");
        Require(archive, "word/document.xml");
        var document = LoadXml(archive, "word/document.xml");
        XNamespace w = Ooxml.NsWord;
        var text = string.Join(" ", document.Descendants(w + "t").Select(t => t.Value));
        return $"docx ok · paragraphs={document.Descendants(w + "p").Count()} · chars={text.Length}";
    }

    public static string VerifyXlsx(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        Require(archive, "xl/workbook.xml");
        Require(archive, "xl/worksheets/sheet1.xml");
        var sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XNamespace s = Ooxml.NsSpreadsheet;
        var cells = sheet.Descendants(s + "c").ToList();
        var formulas = sheet.Descendants(s + "f").Count();
        var chart = archive.GetEntry("xl/charts/chart1.xml") is not null;
        if (chart) LoadXml(archive, "xl/charts/chart1.xml");
        return $"xlsx ok · cells={cells.Count} · formulas={formulas} · chart={(chart ? "yes" : "no")}";
    }

    public static string VerifyPptx(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        Require(archive, "ppt/presentation.xml");
        Require(archive, "ppt/slideMasters/slideMaster1.xml");
        Require(archive, "ppt/theme/theme1.xml");
        var slides = archive.Entries
            .Where(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal)
                        && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .ToList();
        if (slides.Count == 0) throw new InvalidDataException("no slides");
        XNamespace a = Ooxml.NsDrawing;
        var chars = 0;
        foreach (var slide in slides)
        {
            using var stream = slide.Open();
            var document = XDocument.Load(stream);
            chars += document.Descendants(a + "t").Sum(t => t.Value.Length);
        }
        return $"pptx ok · slides={slides.Count} · chars={chars}";
    }

    public static string VerifyPdf(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 100) throw new InvalidDataException("too small");
        var head = Encoding.Latin1.GetString(bytes, 0, 8);
        if (head != "%PDF-1.4") throw new InvalidDataException("bad header");
        var text = Encoding.Latin1.GetString(bytes);
        if (!text.Contains("%%EOF")) throw new InvalidDataException("missing eof");
        var startXref = text.LastIndexOf("startxref", StringComparison.Ordinal);
        if (startXref < 0) throw new InvalidDataException("missing startxref");
        var pages = CountOccurrences(text, "/Type /Page ");
        var images = CountOccurrences(text, "/DCTDecode");
        return $"pdf ok · pages={pages} · images={images} · bytes={bytes.Length}";
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    private static void Require(ZipArchive archive, string name)
    {
        if (archive.GetEntry(name) is null)
            throw new InvalidDataException("missing part: " + name);
    }

    private static XDocument LoadXml(ZipArchive archive, string name)
    {
        var entry = archive.GetEntry(name) ?? throw new InvalidDataException("missing part: " + name);
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static string SafeName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(title.Select(ch => invalid.Contains(ch) ? '-' : ch).ToArray()).Trim();
        if (clean.Length == 0) clean = "document";
        return clean.Length > 50 ? clean[..50] : clean;
    }
}
