using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;

namespace MinuAI.Tools.Pdf;

public sealed record PdfTextStyle(string FontFamily = "Tahoma", float Size = 11f, bool Bold = false);

public sealed record PdfParagraph(string Text, PdfTextStyle? Style = null, bool Heading = false);

public sealed record PdfDocumentSpec(string Title, IReadOnlyList<PdfParagraph> Paragraphs);

/// <summary>A drawn line plus the box it occupies, used for the invisible text layer.</summary>
public sealed record PdfTextLine(string Text, float X, float BaselineY, float Width, float FontSize);

public sealed record PdfPage(byte[] Jpeg, IReadOnlyList<PdfTextLine> Lines);

/// <summary>
/// Renders a document to a real PDF. Persian text is shaped by GDI+ (the same
/// engine Windows uses) and each page is embedded as a JPEG, so the output opens
/// everywhere and the letters are joined correctly. An invisible text layer with
/// an embedded font sits on top of every line, so the text can be selected,
/// searched and copied while looking exactly like the rendered page.
/// </summary>
public sealed class PdfRenderer
{
    private const int PageWidth = 1240;   // A4 at 150 dpi
    private const int PageHeight = 1754;
    private const int Margin = 92;
    private const float DpiScale = 150f / 72f;
    private const float PointsWidth = 595.28f;
    private const float PointsHeight = 841.89f;

    private readonly string _fontFamily;

    public PdfRenderer(string? fontFamily = null)
    {
        _fontFamily = FontExists(fontFamily) ? fontFamily! : "Tahoma";
    }

    public string FontFamily => _fontFamily;

    private static bool FontExists(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        try
        {
            using var font = new Font(name, 10f);
            return string.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private sealed record Line(string Text, PdfTextStyle Style, bool Heading, float Width);

    private List<Line> Layout(Graphics graphics, PdfDocumentSpec spec)
    {
        var lines = new List<Line>();
        var maxWidth = PageWidth - Margin * 2;
        var sf = new StringFormat(StringFormatFlags.DirectionRightToLeft)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Near
        };

        foreach (var paragraph in spec.Paragraphs)
        {
            var style = paragraph.Style ?? new PdfTextStyle(_fontFamily,
                paragraph.Heading ? 18f : 11f, paragraph.Heading);
            using var font = CreateFont(style);
            var text = (paragraph.Text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            var blocks = text.Split('\n');
            foreach (var block in blocks)
            {
                if (block.Length == 0)
                {
                    lines.Add(new Line("", style, paragraph.Heading, 0));
                    continue;
                }
                var words = block.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var current = "";
                foreach (var word in words)
                {
                    var candidate = current.Length == 0 ? word : current + " " + word;
                    var width = graphics.MeasureString(candidate, font, int.MaxValue, sf).Width;
                    if (width > maxWidth && current.Length > 0)
                    {
                        lines.Add(new Line(current, style, paragraph.Heading,
                            graphics.MeasureString(current, font, int.MaxValue, sf).Width));
                        current = word;
                    }
                    else
                    {
                        current = candidate;
                    }
                }
                if (current.Length > 0)
                    lines.Add(new Line(current, style, paragraph.Heading,
                        graphics.MeasureString(current, font, int.MaxValue, sf).Width));
            }
            if (paragraph.Heading) lines.Add(new Line("", style, true, 0));
        }
        return lines;
    }

    private static Font CreateFont(PdfTextStyle style)
    {
        var family = style.FontFamily;
        var fontStyle = style.Bold ? FontStyle.Bold : FontStyle.Regular;
        try
        {
            return new Font(family, style.Size * DpiScale, fontStyle, GraphicsUnit.Pixel);
        }
        catch
        {
            return new Font("Tahoma", style.Size * DpiScale, fontStyle, GraphicsUnit.Pixel);
        }
    }

    /// <summary>Renders every page and returns the JPEG bytes of each one.</summary>
    public List<byte[]> RenderPages(PdfDocumentSpec spec) =>
        RenderPageGroups(spec).Select(page => page.Jpeg).ToList();

    /// <summary>Renders every page with the text boxes that sit on top of it.</summary>
    public List<PdfPage> RenderPageGroups(PdfDocumentSpec spec)
    {
        var pages = new List<PdfPage>();
        using (var measureBitmap = new Bitmap(PageWidth, PageHeight))
        using (var measureGraphics = Graphics.FromImage(measureBitmap))
        {
            measureGraphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            var lines = Layout(measureGraphics, spec);

            var index = 0;
            var first = true;
            while (index < lines.Count || first)
            {
                first = false;
                var boxes = new List<PdfTextLine>();
                using var bitmap = new Bitmap(PageWidth, PageHeight);
                using var graphics = Graphics.FromImage(bitmap);
                graphics.Clear(Color.White);
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;

                var sf = new StringFormat(StringFormatFlags.DirectionRightToLeft)
                {
                    Alignment = StringAlignment.Near,
                    LineAlignment = StringAlignment.Near
                };

                var y = (float)Margin;
                if (pages.Count == 0 && !string.IsNullOrWhiteSpace(spec.Title))
                {
                    using var titleFont = new Font(_fontFamily, 24f * DpiScale, FontStyle.Bold, GraphicsUnit.Pixel);
                    using var titleBrush = new SolidBrush(Color.FromArgb(24, 24, 32));
                    graphics.DrawString(spec.Title, titleFont, titleBrush,
                        new PointF(PageWidth - Margin, y), sf);
                    boxes.Add(new PdfTextLine(spec.Title, PageWidth - Margin,
                        y + titleFont.GetHeight(graphics) * 0.8f,
                        graphics.MeasureString(spec.Title, titleFont, int.MaxValue, sf).Width, 24f));
                    y += titleFont.GetHeight(graphics) + 18f;
                    using var pen = new Pen(Color.FromArgb(214, 214, 224), 2f);
                    graphics.DrawLine(pen, Margin, y, PageWidth - Margin, y);
                    y += 22f;
                }

                var bottom = PageHeight - Margin;
                while (index < lines.Count)
                {
                    var line = lines[index];
                    using var font = CreateFont(line.Style);
                    var height = font.GetHeight(graphics) * 1.18f;
                    if (y + height > bottom) break;
                    if (line.Text.Length > 0)
                    {
                        using var brush = new SolidBrush(line.Heading
                            ? Color.FromArgb(20, 20, 28)
                            : Color.FromArgb(38, 38, 48));
                        graphics.DrawString(line.Text, font, brush,
                            new PointF(PageWidth - Margin, y), sf);
                        boxes.Add(new PdfTextLine(line.Text, PageWidth - Margin,
                            y + font.GetHeight(graphics) * 0.8f, line.Width, line.Style.Size));
                    }
                    y += height;
                    index++;
                }

                using var stream = new MemoryStream();
                var codec = ImageCodecInfo.GetImageEncoders()
                    .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
                if (codec is null)
                {
                    bitmap.Save(stream, ImageFormat.Jpeg);
                }
                else
                {
                    using var parameters = new EncoderParameters(1);
                    parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 86L);
                    bitmap.Save(stream, codec, parameters);
                }
                pages.Add(new PdfPage(stream.ToArray(), boxes));
            }
        }
        return pages;
    }

    /// <summary>First page as PNG, used by tests and the UI preview.</summary>
    public byte[] RenderPreviewPng(PdfDocumentSpec spec)
    {
        using var bitmap = RenderFirstPageBitmap(spec);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private Bitmap RenderFirstPageBitmap(PdfDocumentSpec spec)
    {
        var pages = RenderPages(spec);
        using var stream = new MemoryStream(pages[0]);
        using var loaded = new Bitmap(stream);
        // GDI+ keeps the source stream alive; copy the pixels before it is disposed.
        return new Bitmap(loaded);
    }

    public byte[] Build(PdfDocumentSpec spec)
    {
        var pages = RenderPageGroups(spec);
        TrueTypeFont? font = null;
        try { font = TrueTypeFont.LoadEmbedded(); }
        catch { font = null; }
        return Build(pages, font);
    }

    /// <summary>Wraps already-rendered JPEG pages into a minimal, valid PDF 1.4 file.</summary>
    public static byte[] Build(IReadOnlyList<byte[]> jpegPages) =>
        Build(jpegPages.Select(jpeg => new PdfPage(jpeg, Array.Empty<PdfTextLine>())).ToList(), null);

    /// <summary>
    /// Builds the PDF: one JPEG page per sheet plus an invisible text layer drawn
    /// with an embedded font, so the text stays selectable and searchable.
    /// </summary>
    public static byte[] Build(IReadOnlyList<PdfPage> pages, TrueTypeFont? font)
    {
        using var output = new MemoryStream();
        var offsets = new List<long> { 0 };
        var pageCount = Math.Max(1, pages.Count);
        var firstPage = pages.Count > 0 ? pages[0] : new PdfPage(Array.Empty<byte>(), Array.Empty<PdfTextLine>());

        var fontBase = 3 + pageCount * 3;
        var useText = font is not null && pages.Any(page => page.Lines.Count > 0);

        WriteAscii(output, "%PDF-1.4\n");
        output.Write(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });

        var kids = new StringBuilder();
        for (var i = 0; i < pageCount; i++) kids.Append(3 + i * 3).Append(" 0 R ");

        offsets.Add(output.Position);
        WriteAscii(output, "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        offsets.Add(output.Position);
        WriteAscii(output,
            $"2 0 obj\n<< /Type /Pages /Kids [{kids.ToString().Trim()}] /Count {pageCount} >>\nendobj\n");

        var usedGlyphs = new SortedDictionary<int, int>();
        for (var i = 0; i < pageCount; i++)
        {
            var page = 3 + i * 3;
            var image = page + 1;
            var content = page + 2;
            var source = i < pages.Count ? pages[i] : firstPage;
            var jpeg = source.Jpeg.Length > 0 ? source.Jpeg : firstPage.Jpeg;
            var (width, height) = JpegSize(jpeg);
            var text = useText ? TextOperations(source.Lines, font!, usedGlyphs) : "";
            var resources = useText
                ? $"/XObject << /Im0 {image} 0 R >> /Font << /F1 {fontBase} 0 R >>"
                : $"/XObject << /Im0 {image} 0 R >>";

            offsets.Add(output.Position);
            WriteAscii(output,
                $"{page} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PointsWidth:0.##} {PointsHeight:0.##}] " +
                $"/Resources << {resources} >> /Contents {content} 0 R >>\nendobj\n");

            offsets.Add(output.Position);
            WriteAscii(output,
                $"{image} 0 obj\n<< /Type /XObject /Subtype /Image /Width {width} /Height {height} " +
                "/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode " +
                $"/Length {jpeg.Length} >>\nstream\n");
            output.Write(jpeg);
            WriteAscii(output, "\nendstream\nendobj\n");

            var contentBytes = Encoding.Latin1.GetBytes(
                $"q\n{PointsWidth:0.##} 0 0 {PointsHeight:0.##} 0 0 cm\n/Im0 Do\nQ\n" + text);
            offsets.Add(output.Position);
            WriteAscii(output, $"{content} 0 obj\n<< /Length {contentBytes.Length} >>\nstream\n");
            output.Write(contentBytes);
            WriteAscii(output, "endstream\nendobj\n");
        }

        var total = 2 + pageCount * 3;
        if (useText)
        {
            var scale = 1000.0 / font!.UnitsPerEm;
            var widths = new StringBuilder();
            foreach (var glyph in usedGlyphs.Keys)
                widths.Append(glyph).Append(" [").Append(font.WidthOf(glyph)).Append("] ");
            var toUnicode = ToUnicodeCMap(usedGlyphs);
            var toUnicodeBytes = Encoding.Latin1.GetBytes(toUnicode);
            var fontBytes = font.Bytes;

            offsets.Add(output.Position);
            WriteAscii(output,
                $"{fontBase} 0 obj\n<< /Type /Font /Subtype /Type0 /BaseFont /Vazirmatn " +
                $"/Encoding /Identity-H /DescendantFonts [{fontBase + 1} 0 R] /ToUnicode {fontBase + 4} 0 R >>\nendobj\n");

            offsets.Add(output.Position);
            WriteAscii(output,
                $"{fontBase + 1} 0 obj\n<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Vazirmatn " +
                "/CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> " +
                $"/FontDescriptor {fontBase + 2} 0 R /DW 1000 /W [{widths.ToString().Trim()}] " +
                "/CIDToGIDMap /Identity >>\nendobj\n");

            offsets.Add(output.Position);
            WriteAscii(output,
                $"{fontBase + 2} 0 obj\n<< /Type /FontDescriptor /FontName /Vazirmatn " +
                $"/Flags {(font.IsBold ? 262176 : 32)} /FontBBox [{Math.Round(font.XMin * scale)} {Math.Round(font.YMin * scale)} " +
                $"{Math.Round(font.XMax * scale)} {Math.Round(font.YMax * scale)}] /ItalicAngle 0 " +
                $"/Ascent {Math.Round(font.Ascent * scale)} /Descent {Math.Round(font.Descent * scale)} " +
                $"/CapHeight {Math.Round(font.CapHeight * scale)} /StemV 80 /FontFile2 {fontBase + 3} 0 R >>\nendobj\n");

            offsets.Add(output.Position);
            WriteAscii(output,
                $"{fontBase + 3} 0 obj\n<< /Length {fontBytes.Length} /Length1 {fontBytes.Length} >>\nstream\n");
            output.Write(fontBytes);
            WriteAscii(output, "\nendstream\nendobj\n");

            offsets.Add(output.Position);
            WriteAscii(output, $"{fontBase + 4} 0 obj\n<< /Length {toUnicodeBytes.Length} >>\nstream\n");
            output.Write(toUnicodeBytes);
            WriteAscii(output, "\nendstream\nendobj\n");

            total += 5;
        }

        var xref = output.Position;
        WriteAscii(output, $"xref\n0 {total + 1}\n");
        WriteAscii(output, "0000000000 65535 f \n");
        for (var i = 1; i <= total; i++)
            WriteAscii(output, offsets[i].ToString("0000000000") + " 00000 n \n");
        WriteAscii(output,
            $"trailer\n<< /Size {total + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    /// <summary>
    /// Invisible (render mode 3) text for one page. Glyphs are emitted in logical
    /// order and the box is right-aligned and scaled to the measured line width,
    /// so selection lines up with the picture and copying yields the real text.
    /// </summary>
    private static string TextOperations(
        IReadOnlyList<PdfTextLine> lines, TrueTypeFont font, SortedDictionary<int, int> usedGlyphs)
    {
        if (lines.Count == 0) return "";
        var builder = new StringBuilder();
        var xScale = PointsWidth / PageWidth;
        var yScale = PointsHeight / PageHeight;
        foreach (var line in lines)
        {
            var glyphs = new List<int>();
            var natural = 0.0;
            var rtl = false;
            foreach (var rune in line.Text.EnumerateRunes())
            {
                var glyph = font.GlyphFor(rune.Value);
                if (glyph == 0) continue;
                glyphs.Add(glyph);
                natural += font.WidthOf(glyph);
                usedGlyphs[glyph] = rune.Value;
                if (IsRightToLeft(rune.Value)) rtl = true;
            }
            if (glyphs.Count == 0) continue;
            // PDF viewers (pdf.js, Acrobat) expect right-to-left text in visual
            // order and reorder it back to logical order when copying, so the
            // glyph run is reversed here for RTL lines.
            if (rtl) glyphs.Reverse();

            var size = Math.Clamp(line.FontSize, 4f, 72f);
            natural = natural / 1000.0 * size;
            var target = Math.Max(line.Width * xScale, size * 0.5);
            var tz = natural > 0.01 ? Math.Clamp(target / natural * 100.0, 10.0, 1000.0) : 100.0;
            var x = line.X * xScale - target;
            var y = (PageHeight - line.BaselineY) * yScale;

            builder.Append("BT\n3 Tr\n/F1 ").Append(size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
                .Append(" Tf\n").Append(tz.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
                .Append(" Tz\n1 0 0 1 ")
                .Append(x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)).Append(' ')
                .Append(y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
                .Append(" Tm\n<");
            foreach (var glyph in glyphs) builder.Append(glyph.ToString("X4"));
            builder.Append("> Tj\nET\n");
        }
        return builder.ToString();
    }

    private static bool IsRightToLeft(int codePoint) =>
        codePoint is >= 0x0590 and <= 0x08FF
            or >= 0xFB1D and <= 0xFDFF
            or >= 0xFE70 and <= 0xFEFF;

    private static string ToUnicodeCMap(SortedDictionary<int, int> glyphs)
    {
        var builder = new StringBuilder();
        builder.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n");
        builder.Append("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n");
        builder.Append("/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n");
        builder.Append("1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        var entries = glyphs.Select(pair =>
            "<" + pair.Key.ToString("X4") + "> <" + pair.Value.ToString("X4") + ">").ToList();
        for (var i = 0; i < entries.Count; i += 100)
        {
            var chunk = entries.Skip(i).Take(100).ToList();
            builder.Append(chunk.Count).Append(" beginbfchar\n");
            foreach (var entry in chunk) builder.Append(entry).Append('\n');
            builder.Append("endbfchar\n");
        }
        builder.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return builder.ToString();
    }

    private static void WriteAscii(Stream stream, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Reads the SOF marker of a JPEG to learn its pixel size.</summary>
    public static (int Width, int Height) JpegSize(byte[] jpeg)
    {
        var index = 2;
        while (index + 9 < jpeg.Length)
        {
            if (jpeg[index] != 0xFF) { index++; continue; }
            var marker = jpeg[index + 1];
            if (marker is 0xC0 or 0xC1 or 0xC2 or 0xC3 or 0xC5 or 0xC6 or 0xC7
                or 0xC9 or 0xCA or 0xCB or 0xCD or 0xCE or 0xCF)
            {
                var height = (jpeg[index + 5] << 8) | jpeg[index + 6];
                var width = (jpeg[index + 7] << 8) | jpeg[index + 8];
                return (width, height);
            }
            var length = (jpeg[index + 2] << 8) | jpeg[index + 3];
            if (length < 2) break;
            index += 2 + length;
        }
        return (PageWidth, PageHeight);
    }
}
