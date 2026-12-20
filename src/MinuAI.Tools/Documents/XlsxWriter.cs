using System.Globalization;
using System.Text;

namespace MinuAI.Tools.Documents;

public sealed record SheetCell(string Value, string? Formula = null, bool Bold = false, bool Header = false);

public sealed record SheetSpec(
    string Name,
    IReadOnlyList<IReadOnlyList<SheetCell>> Rows,
    string? ChartTitle = null,
    int CategoryColumn = 0,
    int ValueColumn = 1);

/// <summary>Writes a real .xlsx with formulas and an embedded bar chart.</summary>
public static class XlsxWriter
{
    public static byte[] Build(SheetSpec spec)
    {
        var hasChart = spec.ChartTitle is not null && spec.Rows.Count >= 3;
        var parts = new List<(string, string)>
        {
            ("[Content_Types].xml", Ooxml.ContentTypes(ContentTypes(hasChart))),
            ("_rels/.rels", Ooxml.RootRelationships("xl/workbook.xml", Ooxml.RelOfficeDocument)),
            ("xl/workbook.xml", Workbook(spec.Name)),
            ("xl/_rels/workbook.xml.rels", WorkbookRels(hasChart)),
            ("xl/worksheets/sheet1.xml", Sheet(spec, hasChart)),
            ("xl/styles.xml", Styles()),
            ("docProps/core.xml", Ooxml.CoreProperties(spec.Name)),
            ("docProps/app.xml", Ooxml.AppProperties())
        };
        if (hasChart)
        {
            parts.Add(("xl/worksheets/_rels/sheet1.xml.rels",
                Ooxml.Relationships(new[] { ("rId1", Ooxml.RelDrawing, "../drawings/drawing1.xml") })));
            parts.Add(("xl/drawings/drawing1.xml", Drawing()));
            parts.Add(("xl/drawings/_rels/drawing1.xml.rels",
                Ooxml.Relationships(new[] { ("rId1", Ooxml.RelChart, "../charts/chart1.xml") })));
            parts.Add(("xl/charts/chart1.xml", Chart(spec)));
        }
        return Ooxml.Package(parts);
    }

    private static (string, string)[] ContentTypes(bool hasChart)
    {
        var list = new List<(string, string)>
        {
            ("/xl/workbook.xml", Ooxml.ContentWorkbook),
            ("/xl/worksheets/sheet1.xml", Ooxml.ContentWorksheet),
            ("/xl/styles.xml", Ooxml.ContentSpreadsheetStyles),
            ("/docProps/core.xml", Ooxml.ContentCoreProperties),
            ("/docProps/app.xml", Ooxml.ContentExtendedProperties)
        };
        if (hasChart)
        {
            list.Add(("/xl/drawings/drawing1.xml", Ooxml.ContentDrawing));
            list.Add(("/xl/charts/chart1.xml", Ooxml.ContentChart));
        }
        return list.ToArray();
    }

    private static string Workbook(string name) =>
        Ooxml.Declaration +
        $"<workbook xmlns=\"{Ooxml.NsSpreadsheet}\" xmlns:r=\"{Ooxml.NsRel}\">" +
        "<bookViews><workbookView rightToLeft=\"1\"/></bookViews>" +
        $"<sheets><sheet name=\"{Ooxml.XmlEscape(SafeSheetName(name))}\" sheetId=\"1\" r:id=\"rId1\"/></sheets>" +
        "</workbook>";

    private static string WorkbookRels(bool hasChart) =>
        Ooxml.Relationships(new[]
        {
            ("rId1", Ooxml.RelWorksheet, "worksheets/sheet1.xml"),
            ("rId2", Ooxml.RelStyles, "styles.xml")
        });

    private static string SafeSheetName(string name)
    {
        var clean = new string((name ?? "").Where(ch => "[]:*?/\\".IndexOf(ch) < 0).ToArray()).Trim();
        if (clean.Length == 0) clean = "Sheet1";
        return clean.Length > 31 ? clean[..31] : clean;
    }

    private static string Column(int index)
    {
        var name = "";
        var value = index + 1;
        while (value > 0)
        {
            var remainder = (value - 1) % 26;
            name = (char)('A' + remainder) + name;
            value = (value - 1) / 26;
        }
        return name;
    }

    private static string Cell(string reference, SheetCell cell)
    {
        var style = cell.Header ? 2 : (cell.Bold ? 1 : 3);
        if (cell.Formula is { Length: > 0 })
        {
            var cached = double.TryParse(cell.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var number)
                ? number.ToString(CultureInfo.InvariantCulture) : "0";
            return $"<c r=\"{reference}\" s=\"{style}\"><f>{Ooxml.XmlEscape(cell.Formula)}</f><v>{cached}</v></c>";
        }
        if (double.TryParse(cell.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var numeric) &&
            !string.IsNullOrWhiteSpace(cell.Value))
        {
            return $"<c r=\"{reference}\" s=\"{style}\"><v>{numeric.ToString(CultureInfo.InvariantCulture)}</v></c>";
        }
        return $"<c r=\"{reference}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">" +
               $"{Ooxml.XmlEscape(cell.Value)}</t></is></c>";
    }

    private static string Sheet(SheetSpec spec, bool hasChart)
    {
        var builder = new StringBuilder();
        builder.Append(Ooxml.Declaration);
        builder.Append($"<worksheet xmlns=\"{Ooxml.NsSpreadsheet}\" xmlns:r=\"{Ooxml.NsRel}\">");
        builder.Append("<sheetViews><sheetView workbookViewId=\"0\" rightToLeft=\"1\"/></sheetViews>");
        builder.Append("<sheetFormatPr defaultRowHeight=\"18\"/>");
        builder.Append("<sheetData>");
        for (var row = 0; row < spec.Rows.Count; row++)
        {
            builder.Append($"<row r=\"{row + 1}\">");
            var cells = spec.Rows[row];
            for (var column = 0; column < cells.Count; column++)
                builder.Append(Cell(Column(column) + (row + 1), cells[column]));
            builder.Append("</row>");
        }
        builder.Append("</sheetData>");
        builder.Append("<pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/>");
        if (hasChart) builder.Append("<drawing r:id=\"rId1\"/>");
        builder.Append("</worksheet>");
        return builder.ToString();
    }

    private static string Styles() =>
        Ooxml.Declaration +
        $"<styleSheet xmlns=\"{Ooxml.NsSpreadsheet}\">" +
        "<fonts count=\"3\">" +
        "<font><sz val=\"11\"/><name val=\"Tahoma\"/><family val=\"2\"/></font>" +
        "<font><b/><sz val=\"11\"/><name val=\"Tahoma\"/><family val=\"2\"/></font>" +
        "<font><b/><sz val=\"12\"/><color rgb=\"FFFFFFFF\"/><name val=\"Tahoma\"/><family val=\"2\"/></font>" +
        "</fonts>" +
        "<fills count=\"3\">" +
        "<fill><patternFill patternType=\"none\"/></fill>" +
        "<fill><patternFill patternType=\"gray125\"/></fill>" +
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF4C6FFF\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
        "</fills>" +
        "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
        "<cellXfs count=\"4\">" +
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
        "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
        "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>" +
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\">" +
        "<alignment horizontal=\"right\" readingOrder=\"2\"/></xf>" +
        "</cellXfs>" +
        "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
        "</styleSheet>";

    private static string Drawing() =>
        Ooxml.Declaration +
        $"<xdr:wsDr xmlns:xdr=\"{Ooxml.NsSheetDrawing}\" xmlns:a=\"{Ooxml.NsDrawing}\">" +
        "<xdr:twoCellAnchor>" +
        "<xdr:from><xdr:col>4</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>" +
        "<xdr:to><xdr:col>11</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>18</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>" +
        "<xdr:graphicFrame macro=\"\">" +
        "<xdr:nvGraphicFramePr><xdr:cNvPr id=\"2\" name=\"Chart 1\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>" +
        "<xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm>" +
        $"<a:graphic><a:graphicData uri=\"{Ooxml.NsChart}\">" +
        $"<c:chart xmlns:c=\"{Ooxml.NsChart}\" xmlns:r=\"{Ooxml.NsRel}\" r:id=\"rId1\"/>" +
        "</a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>";

    private static string Chart(SheetSpec spec)
    {
        var category = Column(spec.CategoryColumn);
        var value = Column(spec.ValueColumn);
        var last = spec.Rows.Count;
        var nameRef = $"Sheet1!${value}$1";
        var catRef = $"Sheet1!${category}$2:${category}${last}";
        var valRef = $"Sheet1!${value}$2:${value}${last}";
        return Ooxml.Declaration +
            $"<c:chartSpace xmlns:c=\"{Ooxml.NsChart}\" xmlns:a=\"{Ooxml.NsDrawing}\" xmlns:r=\"{Ooxml.NsRel}\">" +
            "<c:chart><c:title><c:tx><c:rich><a:bodyPr/><a:lstStyle/>" +
            $"<a:p><a:pPr><a:defRPr sz=\"1200\" b=\"1\"/></a:pPr><a:r><a:rPr lang=\"fa-IR\"/><a:t>{Ooxml.XmlEscape(spec.ChartTitle)}</a:t></a:r></a:p>" +
            "</c:rich></c:tx><c:overlay val=\"0\"/></c:title><c:autoTitleDeleted val=\"0\"/>" +
            "<c:plotArea><c:layout/><c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/>" +
            "<c:varyColors val=\"0\"/><c:ser><c:idx val=\"0\"/><c:order val=\"0\"/>" +
            $"<c:tx><c:strRef><c:f>{nameRef}</c:f></c:strRef></c:tx>" +
            $"<c:cat><c:strRef><c:f>{catRef}</c:f></c:strRef></c:cat>" +
            $"<c:val><c:numRef><c:f>{valRef}</c:f></c:numRef></c:val>" +
            "</c:ser><c:axId val=\"111111111\"/><c:axId val=\"222222222\"/></c:barChart>" +
            "<c:catAx><c:axId val=\"111111111\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling>" +
            "<c:delete val=\"0\"/><c:axPos val=\"b\"/><c:crossAx val=\"222222222\"/></c:catAx>" +
            "<c:valAx><c:axId val=\"222222222\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling>" +
            "<c:delete val=\"0\"/><c:axPos val=\"l\"/><c:crossAx val=\"111111111\"/></c:valAx>" +
            "</c:plotArea><c:plotVisOnly val=\"1\"/></c:chart></c:chartSpace>";
    }
}
