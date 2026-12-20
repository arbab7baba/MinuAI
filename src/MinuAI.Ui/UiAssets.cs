using System.Reflection;
using System.Text;

namespace MinuAI.Ui;

/// <summary>
/// Serves the dashboard from resources embedded in this assembly, so the
/// published single file needs no loose wwwroot folder.
/// </summary>
public static class UiAssets
{
    private static readonly Assembly Assembly = typeof(UiAssets).Assembly;
    private static readonly Dictionary<string, string> Resources = Build();

    private static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in Assembly.GetManifestResourceNames())
        {
            var normalized = name.Replace('\\', '/');
            var index = normalized.IndexOf("wwwroot/", StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            map[normalized[(index + "wwwroot/".Length)..]] = name;
        }
        return map;
    }

    public static Stream? Open(string relativePath)
    {
        var key = relativePath.Replace('\\', '/').TrimStart('/');
        return Resources.TryGetValue(key, out var name)
            ? Assembly.GetManifestResourceStream(name)
            : null;
    }

    public static string? ReadText(string relativePath)
    {
        using var stream = Open(relativePath);
        if (stream is null) return null;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static string ContentType(string relativePath) =>
        Path.GetExtension(relativePath).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".ico" => "image/x-icon",
            ".svg" => "image/svg+xml",
            ".ttf" => "font/ttf",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            _ => "application/octet-stream"
        };
}
