using System.Text.RegularExpressions;
using MinuAI.Ui;

namespace MinuAI.Tests;

public sealed class UiAssetsTests
{
    [Fact]
    public void ServesTheDashboardFiles()
    {
        foreach (var file in new[] { "index.html", "app.js", "i18n.js", "styles.css" })
        {
            var text = UiAssets.ReadText(file);
            Assert.NotNull(text);
            Assert.NotEmpty(text!);
        }
    }

    [Fact]
    public void ServesTheBrandAssets()
    {
        foreach (var file in new[] { "assets/MinuAI-fa.png", "assets/MinuAI-en.png", "assets/MinuAI-symbol.png" })
        {
            using var stream = UiAssets.Open(file);
            Assert.NotNull(stream);
            Assert.True(stream!.Length > 1000);
        }
    }

    [Fact]
    public void MapsContentTypes()
    {
        Assert.StartsWith("text/html", UiAssets.ContentType("index.html"));
        Assert.StartsWith("text/javascript", UiAssets.ContentType("app.js"));
        Assert.Equal("image/png", UiAssets.ContentType("assets/x.png"));
        Assert.Equal("application/octet-stream", UiAssets.ContentType("x.bin"));
    }

    [Fact]
    public void UnknownFileIsNull()
    {
        Assert.Null(UiAssets.Open("missing.html"));
        Assert.Null(UiAssets.ReadText("missing.html"));
    }

    [Fact]
    public void EveryTranslationKeyUsedByTheUiExists()
    {
        var strings = Entries("i18n.js", "const strings = {");
        var html = UiAssets.ReadText("index.html")!;
        var script = UiAssets.ReadText("app.js")!;

        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(html, "data-i18n(?:-title)?=\"([A-Za-z0-9_]+)\""))
            used.Add(match.Groups[1].Value);
        foreach (Match match in Regex.Matches(script, "\\bs\\('([A-Za-z0-9_]+)'\\)"))
            used.Add(match.Groups[1].Value);

        var missing = used.Where(key => !strings.ContainsKey(key)).OrderBy(key => key).ToArray();
        Assert.True(missing.Length == 0, "Missing translation keys: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryTranslationEntryHasPersianAndEnglishText()
    {
        foreach (var (name, body) in Entries("i18n.js", "const strings = {"))
        {
            Assert.True(Regex.IsMatch(body, "[\u0600-\u06FF]"), $"{name} has no Persian text");
            Assert.True(Regex.IsMatch(body, "[A-Za-z]"), $"{name} has no English text");
        }
        foreach (var (name, body) in Entries("i18n.js", "const dict = {"))
        {
            Assert.True(Regex.IsMatch(body, "[\u0600-\u06FF]"), $"{name} has no Persian text");
            Assert.True(Regex.IsMatch(body, "[A-Za-z]"), $"{name} has no English text");
        }
    }

    [Fact]
    public void ShellOpensOnChatAndCarriesNoLegacyBrand()
    {
        var script = UiAssets.ReadText("app.js")!;
        var html = UiAssets.ReadText("index.html")!;
        Assert.Contains("const pages = ['chat', 'cowork', 'computer', 'tools', 'search', 'settings']", script);
        Assert.DoesNotContain("MinuRouter", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MinuRouter", html, StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> Entries(string file, string header)
    {
        var text = UiAssets.ReadText(file)!;
        var start = text.IndexOf(header, StringComparison.Ordinal);
        Assert.True(start >= 0, header + " not found");
        var end = text.IndexOf("\n  };", start, StringComparison.Ordinal);
        Assert.True(end > start, "unterminated block for " + header);
        var block = text[(start + header.Length)..end];

        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(block, @"(?m)^    (\w+): \[(.*?)\],?$", RegexOptions.Singleline))
            entries[match.Groups[1].Value] = match.Groups[2].Value;
        return entries;
    }
}
