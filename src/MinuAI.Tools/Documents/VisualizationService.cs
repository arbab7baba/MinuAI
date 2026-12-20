using System.Globalization;
using System.Text;

namespace MinuAI.Tools.Documents;

/// <summary>Builds a standalone HTML page with an SVG bar chart and a data table.</summary>
public static class VisualizationService
{
    public static byte[] Build(string title, string body, bool persian = true)
    {
        var rows = new List<(string Label, double Value)>();
        foreach (var raw in (body ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var parts = raw.Split('|');
            if (parts.Length < 2) continue;
            if (!double.TryParse(parts[1].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
                continue;
            rows.Add((parts[0].Trim(), value));
        }
        if (rows.Count == 0) rows.Add((persian ? "بدون داده" : "No data", 0));

        var max = Math.Max(1, rows.Max(r => Math.Abs(r.Value)));
        var barWidth = 64;
        var gap = 26;
        var chartWidth = rows.Count * (barWidth + gap) + gap;
        var chartHeight = 320;
        var baseline = chartHeight - 40;
        var builder = new StringBuilder();
        builder.AppendLine("<!doctype html>");
        builder.AppendLine($"<html lang=\"{(persian ? "fa" : "en")}\" dir=\"{(persian ? "rtl" : "ltr")}\">");
        builder.AppendLine("<head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        builder.Append("<title>").Append(Escape(title)).AppendLine("</title>");
        builder.AppendLine("""
            <style>
            :root{color-scheme:light dark}
            body{font-family:Tahoma,"Segoe UI",sans-serif;margin:0;padding:32px;background:#f7f7fb;color:#1b1b22}
            h1{font-size:1.5rem;margin:0 0 6px}
            .sub{opacity:.6;margin-bottom:24px}
            .card{background:#fff;border-radius:16px;padding:20px;box-shadow:0 10px 30px rgba(20,20,40,.08);margin-bottom:24px}
            svg{max-width:100%;height:auto}
            table{border-collapse:collapse;width:100%}
            th,td{padding:10px 12px;border-bottom:1px solid #e8e8f0;text-align:start}
            th{background:#eef2ff;font-weight:700}
            @media (prefers-color-scheme:dark){
              body{background:#121218;color:#ececf2}
              .card{background:#1c1c24;box-shadow:none}
              th,td{border-color:#2c2c38}
              th{background:#242a3d}
            }
            </style></head><body>
            """);
        builder.Append("<h1>").Append(Escape(title)).AppendLine("</h1>");
        builder.Append("<div class=\"sub\">")
            .Append(persian ? "ساخته‌شده با MinuAI Pro · HTML مستقل" : "Built with MinuAI Pro · standalone HTML")
            .AppendLine("</div>");
        builder.AppendLine("<div class=\"card\">");
        builder.Append($"<svg viewBox=\"0 0 {chartWidth} {chartHeight}\" role=\"img\" aria-label=\"{Escape(title)}\">");
        builder.Append($"<line x1=\"0\" y1=\"{baseline}\" x2=\"{chartWidth}\" y2=\"{baseline}\" stroke=\"#c9c9d6\"/>");
        for (var i = 0; i < rows.Count; i++)
        {
            var (label, value) = rows[i];
            var height = Math.Max(2, Math.Abs(value) / max * (baseline - 40));
            var x = gap + i * (barWidth + gap);
            var y = baseline - height;
            builder.Append($"<rect x=\"{x}\" y=\"{y:0.##}\" width=\"{barWidth}\" height=\"{height:0.##}\" rx=\"8\" fill=\"#4c6fff\"/>");
            builder.Append($"<text x=\"{x + barWidth / 2}\" y=\"{y - 8:0.##}\" text-anchor=\"middle\" font-size=\"13\" fill=\"#4c6fff\">" +
                           $"{value.ToString(CultureInfo.InvariantCulture)}</text>");
            builder.Append($"<text x=\"{x + barWidth / 2}\" y=\"{baseline + 22}\" text-anchor=\"middle\" font-size=\"13\" fill=\"#6b6b7a\">" +
                           $"{Escape(Short(label))}</text>");
        }
        builder.AppendLine("</svg></div>");
        builder.AppendLine("<div class=\"card\"><table><thead><tr>");
        builder.Append("<th>").Append(persian ? "برچسب" : "Label").Append("</th>");
        builder.Append("<th>").Append(persian ? "مقدار" : "Value").AppendLine("</th></tr></thead><tbody>");
        foreach (var (label, value) in rows)
        {
            builder.Append("<tr><td>").Append(Escape(label)).Append("</td><td>")
                .Append(value.ToString(CultureInfo.InvariantCulture)).AppendLine("</td></tr>");
        }
        builder.AppendLine("</tbody></table></div></body></html>");
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    private static string Short(string label) =>
        label.Length <= 12 ? label : label[..11] + "…";

    private static string Escape(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
