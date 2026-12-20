using System.Text;

namespace MinuAI.Tools.Documents;

public sealed record SlideSpec(string Title, IReadOnlyList<string> Bullets);

public sealed record DeckSpec(string Title, IReadOnlyList<SlideSpec> Slides, string Font = "Tahoma");

/// <summary>Writes a real .pptx with RTL title and bullet slides.</summary>
public static class PptxWriter
{
    private const string GrpSpPr =
        "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/>" +
        "<a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";

    public static byte[] Build(DeckSpec spec)
    {
        var slides = new List<SlideSpec>();
        slides.Add(new SlideSpec(spec.Title, Array.Empty<string>()));
        slides.AddRange(spec.Slides);
        if (slides.Count == 1) slides.Add(new SlideSpec(spec.Title, new[] { "" }));

        var parts = new List<(string, string)>
        {
            ("[Content_Types].xml", ContentTypes(slides.Count)),
            ("_rels/.rels", Ooxml.RootRelationships("ppt/presentation.xml", Ooxml.RelOfficeDocument)),
            ("ppt/presentation.xml", Presentation(slides.Count)),
            ("ppt/_rels/presentation.xml.rels", PresentationRels(slides.Count)),
            ("ppt/slideMasters/slideMaster1.xml", Master()),
            ("ppt/slideMasters/_rels/slideMaster1.xml.rels",
                Ooxml.Relationships(new[]
                {
                    ("rId1", Ooxml.RelSlideLayout, "../slideLayouts/slideLayout1.xml"),
                    ("rId2", Ooxml.RelTheme, "../theme/theme1.xml")
                })),
            ("ppt/slideLayouts/slideLayout1.xml", Layout()),
            ("ppt/slideLayouts/_rels/slideLayout1.xml.rels",
                Ooxml.Relationships(new[] { ("rId1", Ooxml.RelSlideMaster, "../slideMasters/slideMaster1.xml") })),
            ("ppt/theme/theme1.xml", Theme()),
            ("docProps/core.xml", Ooxml.CoreProperties(spec.Title)),
            ("docProps/app.xml", Ooxml.AppProperties())
        };

        for (var index = 0; index < slides.Count; index++)
        {
            var number = index + 1;
            parts.Add(($"ppt/slides/slide{number}.xml", Slide(slides[index], spec.Font, index == 0)));
            parts.Add(($"ppt/slides/_rels/slide{number}.xml.rels",
                Ooxml.Relationships(new[] { ("rId1", Ooxml.RelSlideLayout, "../slideLayouts/slideLayout1.xml") })));
        }
        return Ooxml.Package(parts);
    }

    private static string ContentTypes(int slideCount)
    {
        var list = new List<(string, string)>
        {
            ("/ppt/presentation.xml", Ooxml.ContentPresentation),
            ("/ppt/slideMasters/slideMaster1.xml", Ooxml.ContentSlideMaster),
            ("/ppt/slideLayouts/slideLayout1.xml", Ooxml.ContentSlideLayout),
            ("/ppt/theme/theme1.xml", Ooxml.ContentTheme),
            ("/docProps/core.xml", Ooxml.ContentCoreProperties),
            ("/docProps/app.xml", Ooxml.ContentExtendedProperties)
        };
        for (var i = 1; i <= slideCount; i++)
            list.Add(($"/ppt/slides/slide{i}.xml", Ooxml.ContentSlide));
        return Ooxml.ContentTypes(list.ToArray());
    }

    private static string Presentation(int slideCount)
    {
        var builder = new StringBuilder();
        builder.Append(Ooxml.Declaration);
        builder.Append($"<p:presentation xmlns:a=\"{Ooxml.NsDrawing}\" xmlns:r=\"{Ooxml.NsRel}\" " +
                       $"xmlns:p=\"{Ooxml.NsPresentation}\">");
        builder.Append("<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst>");
        builder.Append("<p:sldIdLst>");
        for (var i = 0; i < slideCount; i++)
            builder.Append($"<p:sldId id=\"{256 + i}\" r:id=\"rId{2 + i}\"/>");
        builder.Append("</p:sldIdLst>");
        builder.Append("<p:sldSz cx=\"12192000\" cy=\"6858000\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/>");
        builder.Append("</p:presentation>");
        return builder.ToString();
    }

    private static string PresentationRels(int slideCount)
    {
        var rels = new List<(string, string, string)>
        {
            ("rId1", Ooxml.RelSlideMaster, "slideMasters/slideMaster1.xml")
        };
        for (var i = 0; i < slideCount; i++)
            rels.Add(($"rId{2 + i}", Ooxml.RelSlide, $"slides/slide{i + 1}.xml"));
        return Ooxml.Relationships(rels.ToArray());
    }

    private static string Master() =>
        Ooxml.Declaration +
        $"<p:sldMaster xmlns:a=\"{Ooxml.NsDrawing}\" xmlns:r=\"{Ooxml.NsRel}\" xmlns:p=\"{Ooxml.NsPresentation}\">" +
        "<p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
        GrpSpPr + "</p:spTree></p:cSld>" +
        "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" " +
        "accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>" +
        "<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/></p:sldLayoutIdLst>" +
        "</p:sldMaster>";

    private static string Layout() =>
        Ooxml.Declaration +
        $"<p:sldLayout xmlns:a=\"{Ooxml.NsDrawing}\" xmlns:r=\"{Ooxml.NsRel}\" xmlns:p=\"{Ooxml.NsPresentation}\" " +
        "type=\"blank\" preserve=\"1\">" +
        "<p:cSld name=\"Blank\"><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
        GrpSpPr + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>";

    private static string Slide(SlideSpec spec, string font, bool titleSlide)
    {
        var builder = new StringBuilder();
        builder.Append(Ooxml.Declaration);
        builder.Append($"<p:sld xmlns:a=\"{Ooxml.NsDrawing}\" xmlns:r=\"{Ooxml.NsRel}\" xmlns:p=\"{Ooxml.NsPresentation}\">");
        builder.Append("<p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>");
        builder.Append(GrpSpPr);

        var titleTop = titleSlide ? 2200000 : 457200;
        var titleHeight = titleSlide ? 1400000 : 1143000;
        var titleSize = titleSlide ? 4400 : 3200;
        builder.Append(TextBox(2, "Title", 609600, titleTop, 10972800, titleHeight,
            new[] { (spec.Title, titleSize, true) }, font, false));

        if (spec.Bullets.Count > 0)
        {
            var bodyTop = titleSlide ? 3800000 : 1752600;
            var bodyHeight = titleSlide ? 2000000 : 4000000;
            var lines = spec.Bullets.Select(text => (text, 2000, false)).ToArray();
            builder.Append(TextBox(3, "Body", 609600, bodyTop, 10972800, bodyHeight, lines, font, true));
        }

        builder.Append("</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
        return builder.ToString();
    }

    private static string TextBox(int id, string name, int x, int y, int cx, int cy,
        IReadOnlyList<(string Text, int Size, bool Bold)> lines, string font, bool bullets)
    {
        var builder = new StringBuilder();
        builder.Append("<p:sp><p:nvSpPr>");
        builder.Append($"<p:cNvPr id=\"{id}\" name=\"{name}\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr/>");
        builder.Append("</p:nvSpPr><p:spPr>");
        builder.Append($"<a:xfrm><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm>");
        builder.Append("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>");
        builder.Append("<p:txBody><a:bodyPr wrap=\"square\" rtlCol=\"1\"><a:normAutofit/></a:bodyPr><a:lstStyle/>");
        foreach (var (text, size, bold) in lines)
        {
            builder.Append("<a:p><a:pPr algn=\"r\">");
            if (bullets) builder.Append("<a:buChar char=\"•\"/>");
            else builder.Append("<a:buNone/>");
            builder.Append("</a:pPr>");
            builder.Append($"<a:r><a:rPr lang=\"fa-IR\" sz=\"{size}\" b=\"{(bold ? 1 : 0)}\" dirty=\"0\">");
            builder.Append($"<a:solidFill><a:srgbClr val=\"{(bold ? "1F1F28" : "3A3A46")}\"/></a:solidFill>");
            builder.Append($"<a:latin typeface=\"{font}\"/><a:cs typeface=\"{font}\"/></a:rPr>");
            builder.Append($"<a:t>{Ooxml.XmlEscape(text)}</a:t></a:r>");
            builder.Append("<a:endParaRPr lang=\"fa-IR\"/></a:p>");
        }
        builder.Append("</p:txBody></p:sp>");
        return builder.ToString();
    }

    private static string Theme() =>
        Ooxml.Declaration +
        $"<a:theme xmlns:a=\"{Ooxml.NsDrawing}\" name=\"MinuAI\"><a:themeElements>" +
        "<a:clrScheme name=\"MinuAI\">" +
        "<a:dk1><a:srgbClr val=\"1F1F28\"/></a:dk1><a:lt1><a:srgbClr val=\"FFFFFF\"/></a:lt1>" +
        "<a:dk2><a:srgbClr val=\"2B2B36\"/></a:dk2><a:lt2><a:srgbClr val=\"F4F4F8\"/></a:lt2>" +
        "<a:accent1><a:srgbClr val=\"4C6FFF\"/></a:accent1><a:accent2><a:srgbClr val=\"8A5CFF\"/></a:accent2>" +
        "<a:accent3><a:srgbClr val=\"22B8A6\"/></a:accent3><a:accent4><a:srgbClr val=\"F2A33A\"/></a:accent4>" +
        "<a:accent5><a:srgbClr val=\"E2586B\"/></a:accent5><a:accent6><a:srgbClr val=\"5B8DEF\"/></a:accent6>" +
        "<a:hlink><a:srgbClr val=\"4C6FFF\"/></a:hlink><a:folHlink><a:srgbClr val=\"8A5CFF\"/></a:folHlink>" +
        "</a:clrScheme>" +
        "<a:fontScheme name=\"MinuAI\">" +
        "<a:majorFont><a:latin typeface=\"Tahoma\"/><a:ea typeface=\"\"/><a:cs typeface=\"Tahoma\"/></a:majorFont>" +
        "<a:minorFont><a:latin typeface=\"Tahoma\"/><a:ea typeface=\"\"/><a:cs typeface=\"Tahoma\"/></a:minorFont>" +
        "</a:fontScheme>" +
        "<a:fmtScheme name=\"MinuAI\">" +
        "<a:fillStyleLst>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:fillStyleLst>" +
        "<a:lnStyleLst>" +
        "<a:ln w=\"6350\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>" +
        "<a:ln w=\"12700\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>" +
        "<a:ln w=\"19050\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln></a:lnStyleLst>" +
        "<a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle>" +
        "<a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst>" +
        "<a:bgFillStyleLst>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:bgFillStyleLst>" +
        "</a:fmtScheme></a:themeElements></a:theme>";
}
