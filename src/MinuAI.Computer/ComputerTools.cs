using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Agent;
using MinuAI.Core.Gateway;

namespace MinuAI.Computer;

/// <summary>
/// The desktop tools the agent may call. Every call is written to actions.log
/// with a short description; typed text is logged by length only.
/// </summary>
public sealed class ComputerTools : IToolRunner
{
    private readonly IComputerHost _host;
    private readonly ComputerSession _session;
    private readonly string _logPath;
    private readonly bool _autoMode;
    private readonly object _logGate = new();

    public ComputerTools(IComputerHost host, ComputerSession session, string logPath, bool autoMode)
    {
        _host = host;
        _session = session;
        _logPath = logPath;
        _autoMode = autoMode;
    }

    public IReadOnlyList<string> Names { get; } = new[]
    {
        "screen.capture", "window.list", "window.foreground", "window.focus",
        "mouse.move", "mouse.click", "mouse.scroll", "keyboard.type", "keyboard.key"
    };

    public async Task<ToolOutcome> RunAsync(string tool, JsonObject args, CancellationToken ct)
    {
        if (_session.Killed) return new ToolOutcome(false, "killed");

        var risk = ComputerPolicy.Classify(tool);
        if (risk == ActionRisk.Unknown) return new ToolOutcome(false, "unknown_tool: " + tool);

        var description = Describe(tool, args);
        if (ComputerPolicy.NeedsConfirmation(_autoMode, risk))
        {
            var approved = await _session.RequestAsync(tool, description, ct);
            if (!approved)
            {
                Log(tool, description, false, "denied");
                return new ToolOutcome(false, "denied_by_user");
            }
        }

        ToolOutcome outcome;
        try
        {
            outcome = Execute(tool, args);
        }
        catch (Exception ex)
        {
            outcome = new ToolOutcome(false, "tool_error: " + ex.GetType().Name + ": " + ex.Message);
        }
        Log(tool, description, outcome.Ok, outcome.Ok ? "ok" : outcome.Text);
        return outcome;
    }

    private ToolOutcome Execute(string tool, JsonObject args) => tool switch
    {
        "screen.capture" => Capture(),
        "window.list" => ListWindows(),
        "window.foreground" => new ToolOutcome(true, "foreground: " + _host.ForegroundTitle()),
        "window.focus" => Focus(args),
        "mouse.move" => Move(args),
        "mouse.click" => Click(args),
        "mouse.scroll" => Scroll(args),
        "keyboard.type" => TypeText(args),
        "keyboard.key" => SendKey(args),
        _ => new ToolOutcome(false, "unknown_tool: " + tool)
    };

    private ToolOutcome Capture()
    {
        var png = _host.Screenshot();
        var dataUrl = _session.VisionEnabled
            ? "data:image/png;base64," + Convert.ToBase64String(png)
            : null;
        var note = _session.VisionEnabled
            ? "screenshot attached as an image"
            : "screenshot captured but this model cannot see images; use window.list and window.foreground";
        return new ToolOutcome(true, $"screenshot {png.Length} bytes; {note}", dataUrl);
    }

    private ToolOutcome ListWindows()
    {
        var windows = _host.Windows();
        if (windows.Count == 0) return new ToolOutcome(true, "(no visible windows)");
        var builder = new StringBuilder();
        foreach (var window in windows.Take(40))
            builder.AppendLine($"{window.Title} | pid={window.ProcessId} | " +
                $"{window.X},{window.Y} {window.Width}x{window.Height}");
        return new ToolOutcome(true, builder.ToString().TrimEnd());
    }

    private ToolOutcome Focus(JsonObject args)
    {
        var title = args.Str("title");
        return _host.Focus(title)
            ? new ToolOutcome(true, "focused: " + _host.ForegroundTitle())
            : new ToolOutcome(false, "window_not_found");
    }

    private ToolOutcome Move(JsonObject args)
    {
        var (x, y) = Point(args);
        _host.Move(x, y);
        return new ToolOutcome(true, $"moved to {x},{y}");
    }

    private ToolOutcome Click(JsonObject args)
    {
        var (x, y) = Point(args);
        var button = args.Str("button", "left");
        var count = Math.Clamp(args.Int("count", 1), 1, 3);
        _host.Click(x, y, button, count);
        return new ToolOutcome(true, $"clicked {button} x{count} at {x},{y}");
    }

    private ToolOutcome Scroll(JsonObject args)
    {
        var (x, y) = Point(args);
        var delta = Math.Clamp(args.Int("delta", -120), -1200, 1200);
        _host.Scroll(x, y, delta);
        return new ToolOutcome(true, $"scrolled {delta} at {x},{y}");
    }

    private ToolOutcome TypeText(JsonObject args)
    {
        var text = args.Str("text");
        if (text.Length == 0) return new ToolOutcome(false, "empty_text");
        if (text.Length > 2000) return new ToolOutcome(false, "text_too_long");
        _host.Type(text);
        return new ToolOutcome(true, $"typed {text.Length} characters");
    }

    private ToolOutcome SendKey(JsonObject args)
    {
        var chord = args.Str("keys");
        if (KeyChord.Parse(chord).Count == 0) return new ToolOutcome(false, "invalid_chord");
        _host.Key(chord);
        return new ToolOutcome(true, "pressed " + chord);
    }

    private static (int X, int Y) Point(JsonObject args) =>
        (Math.Clamp(args.Int("x"), 0, 20000), Math.Clamp(args.Int("y"), 0, 20000));

    private static string Describe(string tool, JsonObject args) => tool switch
    {
        "mouse.click" => $"click {args.Str("button", "left")} at {args.Int("x")},{args.Int("y")}",
        "mouse.scroll" => $"scroll at {args.Int("x")},{args.Int("y")}",
        "mouse.move" => $"move to {args.Int("x")},{args.Int("y")}",
        "keyboard.type" => $"type {args.Str("text").Length} characters",
        "keyboard.key" => "press " + args.Str("keys"),
        "window.focus" => "focus window: " + args.Str("title"),
        "screen.capture" => "take a screenshot",
        "window.list" => "list windows",
        "window.foreground" => "read the foreground window",
        _ => tool
    };

    private void Log(string tool, string description, bool ok, string detail)
    {
        var line = $"{DateTimeOffset.UtcNow:O}\t{tool}\tok={ok}\t{description}\t{Trim(detail)}";
        lock (_logGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
                File.AppendAllText(_logPath, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch
            {
                // logging must never break the run
            }
        }
    }

    private static string Trim(string text)
    {
        var clean = text.Replace('\n', ' ').Replace('\r', ' ');
        return clean.Length <= 120 ? clean : clean[..120] + "…";
    }
}
