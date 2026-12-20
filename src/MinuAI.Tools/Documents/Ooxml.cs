using System.IO.Compression;
using System.Globalization;
using System.Text;

namespace MinuAI.Tools.Documents;

/// <summary>Small helpers for writing Office Open XML packages by hand.</summary>
public static class Ooxml
{
    public const string NsRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    public const string NsContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    public const string NsWord = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    public const string NsSpreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public const string NsDrawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    public const string NsPresentation = "http://schemas.openxmlformats.org/presentationml/2006/main";
    public const string NsChart = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    public const string NsSheetDrawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    public const string NsRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public const string RelOfficeDocument =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    public const string RelCoreProperties =
        "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
    public const string RelExtendedProperties =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties";
    public const string RelStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    public const string RelWorksheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    public const string RelDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    public const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    public const string RelSlideMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster";
    public const string RelSlideLayout = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";
    public const string RelSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
    public const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";

    public const string ContentDocument =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
    public const string ContentStyles =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml";
    public const string ContentWorkbook =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
    public const string ContentWorksheet =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    public const string ContentSharedStrings =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml";
    public const string ContentSpreadsheetStyles =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml";
    public const string ContentDrawing =
        "application/vnd.openxmlformats-officedocument.drawing+xml";
    public const string ContentChart =
        "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";
    public const string ContentPresentation =
        "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
    public const string ContentSlideMaster =
        "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml";
    public const string ContentSlideLayout =
        "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml";
    public const string ContentSlide =
        "application/vnd.openxmlformats-officedocument.presentationml.slide+xml";
    public const string ContentTheme =
        "application/vnd.openxmlformats-officedocument.theme+xml";
    public const string ContentCoreProperties =
        "application/vnd.openxmlformats-package.core-properties+xml";
    public const string ContentExtendedProperties =
        "application/vnd.openxmlformats-officedocument.extended-properties+xml";

    public static string XmlEscape(string? value) =>
        (value ?? "")
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&apos;");

    public static string Declaration => "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";

    public static byte[] Package(IReadOnlyList<(string Path, string Content)> parts)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in parts)
            {
                var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
                using var stream = entry.Open();
                var bytes = new UTF8Encoding(false).GetBytes(content);
                stream.Write(bytes, 0, bytes.Length);
            }
        }
        return output.ToArray();
    }

    public static string ContentTypes(IReadOnlyList<(string Part, string Type)> overrides)
    {
        var builder = new StringBuilder();
        builder.Append(Declaration);
        builder.Append($"<Types xmlns=\"{NsContentTypes}\">");
        builder.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
        builder.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
        foreach (var (part, type) in overrides)
            builder.Append($"<Override PartName=\"{part}\" ContentType=\"{type}\"/>");
        builder.Append("</Types>");
        return builder.ToString();
    }

    public static string Relationships(IReadOnlyList<(string Id, string Type, string Target)> rels)
    {
        var builder = new StringBuilder();
        builder.Append(Declaration);
        builder.Append($"<Relationships xmlns=\"{NsRelationships}\">");
        foreach (var (id, type, target) in rels)
            builder.Append($"<Relationship Id=\"{id}\" Type=\"{type}\" Target=\"{target}\"/>");
        builder.Append("</Relationships>");
        return builder.ToString();
    }

    public static string CoreProperties(string title, string creator = "MinuAI Pro")
    {
        // OOXML metadata must be a Gregorian W3CDTF stamp; the current culture may
        // use the Persian calendar, which Word rejects as corrupt.
        var now = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        return Declaration +
            "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" " +
            "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" " +
            "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
            $"<dc:title>{XmlEscape(title)}</dc:title>" +
            $"<dc:creator>{XmlEscape(creator)}</dc:creator>" +
            $"<cp:lastModifiedBy>{XmlEscape(creator)}</cp:lastModifiedBy>" +
            $"<dcterms:created xsi:type=\"dcterms:W3CDTF\">{now}</dcterms:created>" +
            $"<dcterms:modified xsi:type=\"dcterms:W3CDTF\">{now}</dcterms:modified>" +
            "</cp:coreProperties>";
    }

    public static string AppProperties(string application = "MinuAI Pro")
    {
        return Declaration +
            "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\">" +
            $"<Application>{XmlEscape(application)}</Application>" +
            "</Properties>";
    }

    public static string RootRelationships(string mainPart, string mainType)
    {
        return Relationships(new[]
        {
            ("rId1", mainType, mainPart),
            ("rId2", RelCoreProperties, "docProps/core.xml"),
            ("rId3", RelExtendedProperties, "docProps/app.xml")
        });
    }
}
