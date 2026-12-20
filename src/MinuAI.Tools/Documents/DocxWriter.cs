using System.Text;

namespace MinuAI.Tools.Documents;

public sealed record DocBlock(string Text, bool Heading = false, bool Bullet = false);

public sealed record DocSpec(string Title, IReadOnlyList<DocBlock> Blocks, string Font = "Tahoma");

/// <summary>Writes a real .docx with RTL paragraphs and a Persian-capable font.</summary>
public static class DocxWriter
{
    public static byte[] Build(DocSpec spec)
    {
        var parts = new List<(string, string)>
        {
            ("[Content_Types].xml", Ooxml.ContentTypes(new[]
            {
                ("/word/document.xml", Ooxml.ContentDocument),
                ("/word/styles.xml", Ooxml.ContentStyles),
                ("/docProps/core.xml", Ooxml.ContentCoreProperties),
                ("/docProps/app.xml", Ooxml.ContentExtendedProperties)
            })),
            ("_rels/.rels", Ooxml.RootRelationships("word/document.xml", Ooxml.RelOfficeDocument)),
            ("word/document.xml", Document(spec)),
            ("word/styles.xml", Styles(spec.Font)),
            ("word/_rels/document.xml.rels",
                Ooxml.Relationships(new[] { ("rId1", Ooxml.RelStyles, "styles.xml") })),
            ("docProps/core.xml", Ooxml.CoreProperties(spec.Title)),
            ("docProps/app.xml", Ooxml.AppProperties())
        };
        return Ooxml.Package(parts);
    }

    private static string Run(string text, string font, int halfPoints, bool bold)
    {
        var builder = new StringBuilder();
        builder.Append("<w:r><w:rPr>");
        builder.Append($"<w:rFonts w:ascii=\"{font}\" w:hAnsi=\"{font}\" w:cs=\"{font}\"/>");
        if (bold) builder.Append("<w:b/><w:bCs/>");
        builder.Append($"<w:sz w:val=\"{halfPoints}\"/><w:szCs w:val=\"{halfPoints}\"/>");
        builder.Append("<w:rtl/></w:rPr>");
        builder.Append($"<w:t xml:space=\"preserve\">{Ooxml.XmlEscape(text)}</w:t></w:r>");
        return builder.ToString();
    }

    private static string Paragraph(string text, string font, int halfPoints, bool bold,
        bool bullet, string? align = "right")
    {
        var builder = new StringBuilder();
        // Word is strict about child order inside w:pPr: numPr, bidi, jc, rPr.
        builder.Append("<w:p><w:pPr>");
        builder.Append("<w:bidi/>");
        if (align is not null) builder.Append($"<w:jc w:val=\"{align}\"/>");
        builder.Append("<w:rPr><w:rtl/></w:rPr></w:pPr>");
        builder.Append(Run(bullet ? "• " + text : text, font, halfPoints, bold));
        builder.Append("</w:p>");
        return builder.ToString();
    }

    private static string Document(DocSpec spec)
    {
        var builder = new StringBuilder();
        builder.Append(Ooxml.Declaration);
        builder.Append($"<w:document xmlns:w=\"{Ooxml.NsWord}\"><w:body>");
        builder.Append(Paragraph(spec.Title, spec.Font, 36, true, false, "center"));
        foreach (var block in spec.Blocks)
        {
            var lines = (block.Text ?? "").Replace("\r\n", "\n").Split('\n');
            foreach (var line in lines)
                builder.Append(Paragraph(line, spec.Font,
                    block.Heading ? 28 : 24, block.Heading, block.Bullet));
        }
        builder.Append("<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/>");
        builder.Append("<w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" " +
                       "w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/>");
        builder.Append("<w:bidi/></w:sectPr>");
        builder.Append("</w:body></w:document>");
        return builder.ToString();
    }

    private static string Styles(string font)
    {
        return Ooxml.Declaration +
            $"<w:styles xmlns:w=\"{Ooxml.NsWord}\">" +
            "<w:docDefaults><w:rPrDefault><w:rPr>" +
            $"<w:rFonts w:ascii=\"{font}\" w:hAnsi=\"{font}\" w:cs=\"{font}\"/>" +
            "<w:sz w:val=\"24\"/><w:szCs w:val=\"24\"/><w:rtl/>" +
            "</w:rPr></w:rPrDefault>" +
            "<w:pPrDefault><w:pPr><w:bidi/><w:jc w:val=\"right\"/></w:pPr></w:pPrDefault>" +
            "</w:docDefaults>" +
            "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\">" +
            "<w:name w:val=\"Normal\"/><w:qFormat/></w:style>" +
            "</w:styles>";
    }
}
