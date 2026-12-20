using System.Text;
using System.Drawing;
using MinuAI.Core.Chat;
using MinuAI.Tools.Export;
using MinuAI.Tools.Documents;
using MinuAI.Tools.Parity;
using MinuAI.Tools.Pdf;
using MinuAI.Tools.Browser;
using ChatMessage = MinuAI.Core.Chat.Message;

namespace MinuAI.Tests;

public sealed class ToolsTests
{
    private static string OutDir()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "tools-out");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void ParityCatalogCoversEveryRowWithAReason()
    {
        Assert.Equal(38, ParityCatalog.Rows.Count);
        Assert.Equal(38, ParityCatalog.Rows.Select(r => r.Id).Distinct().Count());
        foreach (var row in ParityCatalog.Rows)
        {
            Assert.False(string.IsNullOrWhiteSpace(row.Fa));
            Assert.False(string.IsNullOrWhiteSpace(row.En));
            Assert.False(string.IsNullOrWhiteSpace(row.ReasonFa));
            Assert.False(string.IsNullOrWhiteSpace(row.ReasonEn));
            Assert.False(string.IsNullOrWhiteSpace(row.Route));
            Assert.True(Enum.IsDefined(row.Status));
        }
        // The two rows the user cares about most must never regress to "missing".
        Assert.Equal(ParityStatus.Done, ParityCatalog.Rows.Single(r => r.Id == "computer").Status);
        Assert.Equal(ParityStatus.Done, ParityCatalog.Rows.Single(r => r.Id == "chat").Status);
    }

    private static (Conversation, List<ChatMessage>) Sample()
    {
        var conversation = new Conversation("cnv_test", "گفتگوی آزمایشی", "stub-model", 0, 0);
        var messages = new List<ChatMessage>
        {
            new("m1", "cnv_test", "user", "سلام! این یک پیام فارسی برای آزمایش صادرات است.", "", 0),
            new("m2", "cnv_test", "assistant",
                "سلام. این پاسخ مدل است و شامل متن انگلیسی هم می‌شود: Hello world.", "", 0)
        };
        return (conversation, messages);
    }

    [Fact]
    public void ExportProducesMarkdownHtmlAndARealPdf()
    {
        var (conversation, messages) = Sample();
        var service = new ExportService();

        var markdown = service.Export(conversation, messages, "md", true);
        var mdText = Encoding.UTF8.GetString(markdown.Bytes);
        Assert.Contains("گفتگوی آزمایشی", mdText);
        Assert.Contains("سلام!", mdText);

        var html = service.Export(conversation, messages, "html", true);
        var htmlText = Encoding.UTF8.GetString(html.Bytes);
        Assert.Contains("dir=\"rtl\"", htmlText);
        Assert.Contains("<!doctype html>", htmlText);

        var pdf = service.Export(conversation, messages, "pdf", true);
        var header = Encoding.Latin1.GetString(pdf.Bytes, 0, 8);
        Assert.Equal("%PDF-1.4", header);
        var tail = Encoding.Latin1.GetString(pdf.Bytes, pdf.Bytes.Length - 8, 8);
        Assert.Contains("%%EOF", tail);
        var text = Encoding.Latin1.GetString(pdf.Bytes);
        Assert.Contains("/Type /Page", text);
        Assert.Contains("/DCTDecode", text);

        File.WriteAllBytes(Path.Combine(OutDir(), "export.pdf"), pdf.Bytes);
    }

    [Fact]
    public void PdfPreviewRendersPersianTextToPixels()
    {
        var renderer = new PdfRenderer();
        var spec = new PdfDocumentSpec("گزارش مینو", new List<PdfParagraph>
        {
            new("این متن فارسی باید به‌درستی و چسبیده رندر شود.", Heading: true),
            new("خط دوم: ۱۲۳۴۵۶۷۸۹۰ و English words together."),
            new("")
        });
        var png = renderer.RenderPreviewPng(spec);
        Assert.True(png.Length > 5000);
        Assert.Equal(0x89, png[0]);
        Assert.Equal((byte)'P', png[1]);
        File.WriteAllBytes(Path.Combine(OutDir(), "preview.png"), png);

        var pdf = renderer.Build(spec);
        Assert.StartsWith("%PDF-1.4", Encoding.Latin1.GetString(pdf, 0, 8));
    }

    [Fact]
    public void DocumentsAreGeneratedAndReopened()
    {
        var service = new DocumentService();
        var dir = OutDir();
        var body = "# بخش اول\n- نکتهٔ اول\n- نکتهٔ دوم\nمتن پایانی.";

        var docx = service.Generate("docx", "سند آزمایشی", body, dir);
        Assert.True(docx.Ok, docx.Error);
        Assert.Contains("docx ok", docx.Verify);
        Assert.True(new FileInfo(docx.Path).Length > 1000);

        var xlsx = service.Generate("xlsx", "جدول آزمایشی", "نام|مقدار\nالف|10\nب|20\nج|=SUM(B2:B3)", dir);
        Assert.True(xlsx.Ok, xlsx.Error);
        Assert.Contains("xlsx ok", xlsx.Verify);
        Assert.Contains("formulas=1", xlsx.Verify);
        Assert.Contains("chart=yes", xlsx.Verify);

        var pptx = service.Generate("pptx", "ارائه آزمایشی", "# اسلاید یک\n- مورد اول\n- مورد دوم\n# اسلاید دو\n- مورد سوم", dir);
        Assert.True(pptx.Ok, pptx.Error);
        Assert.Contains("pptx ok", pptx.Verify);
        Assert.Contains("slides=3", pptx.Verify);

        var pdf = service.Generate("pdf", "PDF آزمایشی", "# عنوان\nمتن فارسی در PDF.", dir);
        Assert.True(pdf.Ok, pdf.Error);
        Assert.Contains("pdf ok", pdf.Verify);
    }

    [Fact]
    public void VisualizationIsStandaloneHtmlWithSvg()
    {
        var html = Encoding.UTF8.GetString(VisualizationService.Build(
            "فروش", "فروردین|120\nاردیبهشت|180\nخرداد|90"));
        Assert.Contains("<svg", html);
        Assert.Contains("فروردین", html);
        Assert.Contains("<table>", html);
        Assert.DoesNotContain("http://", html);
        Assert.DoesNotContain("https://", html);
    }

    [Fact]
    public void PdfEmbedsADecodablePageWithInk()
    {
        var renderer = new PdfRenderer();
        var spec = new PdfDocumentSpec("گزارش", new List<PdfParagraph>
        {
            new("متن فارسی برای بررسی رندر شدن.", Heading: true),
            new("خط دوم با عدد ۱۲۳ و English.")
        });
        var pdf = renderer.Build(spec);
        var text = Encoding.Latin1.GetString(pdf);
        var marker = text.IndexOf("/DCTDecode", StringComparison.Ordinal);
        Assert.True(marker > 0);
        var start = text.IndexOf("stream\n", marker, StringComparison.Ordinal) + "stream\n".Length;
        var end = text.IndexOf("\nendstream", start, StringComparison.Ordinal);
        var jpeg = pdf[start..end];
        Assert.Equal(0xFF, jpeg[0]);
        Assert.Equal(0xD8, jpeg[1]);

        using var stream = new MemoryStream(jpeg);
        using var bitmap = new Bitmap(stream);
        Assert.Equal(1240, bitmap.Width);
        Assert.Equal(1754, bitmap.Height);

        var ink = 0;
        for (var y = 0; y < bitmap.Height; y += 7)
            for (var x = 0; x < bitmap.Width; x += 7)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.R < 200 || pixel.G < 200 || pixel.B < 200) ink++;
            }
        Assert.True(ink > 100, "expected visible text pixels, got " + ink);

        // Every xref offset must point at the object it claims.
        var xref = text.LastIndexOf("\nxref\n", StringComparison.Ordinal);
        Assert.True(xref > 0);
        var lines = text[(xref + "\nxref\n".Length)..].Split('\n');
        var checkedCount = 0;
        // lines[0] is "0 N", lines[1] is the free entry, lines[2] is object 1.
        for (var i = 2; i < lines.Length && lines[i].Length > 18; i++)
        {
            var offset = int.Parse(lines[i][..10]);
            var expected = (i - 1) + " 0 obj";
            Assert.StartsWith(expected, text.Substring(offset, expected.Length));
            checkedCount++;
        }
        Assert.True(checkedCount >= 5);
    }

    [Fact]
    public void PdfCarriesASelectableTextLayer()
    {
        var renderer = new PdfRenderer();
        var spec = new PdfDocumentSpec("گزارش", new List<PdfParagraph>
        {
            new("متن فارسی برای انتخاب شدن."),
            new("English words stay searchable.")
        });
        var pdf = renderer.Build(spec);
        var text = Encoding.Latin1.GetString(pdf);

        Assert.Contains("/ToUnicode", text);
        Assert.Contains("/FontFile2", text);
        Assert.Contains("/Identity-H", text);
        Assert.Contains("3 Tr", text);

        var font = TrueTypeFont.LoadEmbedded();
        var glyph = font.GlyphFor('گ');
        Assert.True(glyph > 0);
        Assert.Contains("<" + glyph.ToString("X4") + "> <06AF>", text);

        var latin = font.GlyphFor('E');
        Assert.True(latin > 0);
        Assert.Contains("<" + latin.ToString("X4") + "> <0045>", text);
    }

    [Fact]
    public void BrowserLauncherKnowsChromiumFamilyAndRefusesFirefox()
    {
        var detected = BrowserLauncher.Detect();
        Assert.All(detected, b => Assert.False(string.IsNullOrWhiteSpace(b.Kind)));
        Assert.All(detected, b => Assert.True(File.Exists(b.Path), "detected path must exist: " + b.Path));
        Assert.All(detected, b => Assert.NotEqual("auto", b.Kind));

        // Firefox must never claim CDP support.
        var firefox = detected.FirstOrDefault(b => b.Kind == "firefox");
        if (firefox is not null) Assert.False(firefox.SupportsCdp);

        // Unknown kinds resolve to nothing rather than guessing.
        Assert.Null(BrowserLauncher.Find("netscape"));
        Assert.Null(BrowserLauncher.Find("custom", @"C:\definitely\not\here.exe"));

        // A real executable as a custom path is accepted.
        var self = Environment.ProcessPath!;
        var custom = BrowserLauncher.Find("custom", self);
        Assert.NotNull(custom);
        Assert.True(custom!.SupportsCdp);
    }
}
