using System.Text;
using System.Globalization;
using MinuAI.Core.Chat;
using MinuAI.Tools.Pdf;
using ChatMessage = MinuAI.Core.Chat.Message;

namespace MinuAI.Tools.Export;

public sealed record ExportResult(byte[] Bytes, string FileName, string ContentType);

/// <summary>Turns a stored conversation into Markdown, standalone HTML or a PDF.</summary>
public sealed class ExportService
{
    private readonly PdfRenderer _pdf;

    public ExportService(PdfRenderer? pdf = null) => _pdf = pdf ?? new PdfRenderer();

    public ExportResult Export(Conversation conversation, IReadOnlyList<ChatMessage> messages,
        string format, bool persian)
    {
        var safe = SafeName(conversation.Title);
        return format switch
        {
            "html" => new ExportResult(Html(conversation, messages, persian),
                safe + ".html", "text/html; charset=utf-8"),
            "pdf" => new ExportResult(Pdf(conversation, messages, persian),
                safe + ".pdf", "application/pdf"),
            _ => new ExportResult(Markdown(conversation, messages, persian),
                safe + ".md", "text/markdown; charset=utf-8")
        };
    }

    public byte[] Markdown(Conversation conversation, IReadOnlyList<ChatMessage> messages, bool persian)
    {
        var builder = new StringBuilder();
        builder.Append("# ").AppendLine(conversation.Title);
        builder.AppendLine();
        builder.AppendLine(persian
            ? $"_صادرشده از MinuAI Pro · {DateTimeOffset.Now:yyyy-MM-dd HH:mm}_"
            : $"_Exported from MinuAI Pro · {DateTimeOffset.Now:yyyy-MM-dd HH:mm}_");
        builder.AppendLine();
        foreach (var message in messages)
        {
            var who = message.Role == "user"
                ? (persian ? "شما" : "You")
                : (persian ? "مدل" : "Model");
            builder.Append("## ").AppendLine(who);
            builder.AppendLine();
            builder.AppendLine(message.Content);
            builder.AppendLine();
        }
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    public byte[] Html(Conversation conversation, IReadOnlyList<ChatMessage> messages, bool persian)
    {
        var direction = persian ? "rtl" : "ltr";
        var lang = persian ? "fa" : "en";
        var builder = new StringBuilder();
        builder.AppendLine("<!doctype html>");
        builder.AppendLine($"<html lang=\"{lang}\" dir=\"{direction}\"><head><meta charset=\"utf-8\">");
        builder.Append("<title>").Append(Escape(conversation.Title)).AppendLine("</title>");
        builder.AppendLine("""
            <style>
            :root{color-scheme:light dark}
            body{font-family:Tahoma,"Segoe UI",sans-serif;max-width:820px;margin:40px auto;padding:0 20px;
              line-height:1.9;background:#fff;color:#1b1b22}
            h1{font-size:1.6rem;border-bottom:2px solid #e3e3ea;padding-bottom:.4rem}
            .msg{margin:22px 0;padding:16px 18px;border-radius:12px;background:#f6f6fa;white-space:pre-wrap}
            .msg.user{background:#eef3ff}
            .who{font-weight:700;font-size:.85rem;opacity:.65;margin-bottom:6px}
            .foot{opacity:.55;font-size:.8rem;margin-top:40px}
            @media (prefers-color-scheme:dark){
              body{background:#141419;color:#ececf2}
              .msg{background:#1e1e26}.msg.user{background:#1b2436}
              h1{border-color:#2c2c38}
            }
            </style></head><body>
            """);
        builder.Append("<h1>").Append(Escape(conversation.Title)).AppendLine("</h1>");
        foreach (var message in messages)
        {
            var who = message.Role == "user"
                ? (persian ? "شما" : "You")
                : (persian ? "مدل" : "Model");
            builder.Append("<div class=\"msg ").Append(message.Role == "user" ? "user" : "model").AppendLine("\">");
            builder.Append("<div class=\"who\">").Append(Escape(who)).AppendLine("</div>");
            builder.Append(Escape(message.Content)).AppendLine("</div>");
        }
        builder.Append("<p class=\"foot\">")
            .Append(persian ? "صادرشده از MinuAI Pro" : "Exported from MinuAI Pro")
            .Append(" · ").Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm"))
            .AppendLine("</p></body></html>");
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    public byte[] Pdf(Conversation conversation, IReadOnlyList<ChatMessage> messages, bool persian)
    {
        var paragraphs = new List<PdfParagraph>();
        foreach (var message in messages)
        {
            var who = message.Role == "user"
                ? (persian ? "شما" : "You")
                : (persian ? "مدل" : "Model");
            paragraphs.Add(new PdfParagraph(who, new PdfTextStyle(_pdf.FontFamily, 13f, true), true));
            paragraphs.Add(new PdfParagraph(message.Content));
        }
        return _pdf.Build(new PdfDocumentSpec(conversation.Title, paragraphs));
    }

    /// <summary>Writes an export under the data folder and returns its full path.</summary>
    public string Save(string dataDir, ExportResult result)
    {
        var directory = Path.Combine(dataDir, "exports");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, result.FileName);
        File.WriteAllBytes(path, result.Bytes);
        return path;
    }

    private static string Escape(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
            .Replace("\"", "&quot;");

    private static string SafeName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(title.Select(ch => invalid.Contains(ch) ? '-' : ch).ToArray()).Trim();
        if (cleaned.Length == 0) cleaned = "conversation";
        if (cleaned.Length > 60) cleaned = cleaned[..60];
        return cleaned + "-"
            + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
    }
}
