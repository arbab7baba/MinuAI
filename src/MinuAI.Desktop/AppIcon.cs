using System.Drawing;

namespace MinuAI.Desktop;

/// <summary>
/// The MinuAI window and tray icon, loaded from the .ico embedded in this
/// assembly so it also works in the published single file.
/// </summary>
internal static class AppIcon
{
    private const string Resource = "MinuAI.ico";
    private static Icon? _cached;

    public static Icon Load()
    {
        if (_cached is not null) return _cached;
        try
        {
            using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream(Resource);
            if (stream is not null)
            {
                using var source = new Icon(stream);
                _cached = new Icon(source, source.Width, source.Height);
                return _cached;
            }
        }
        catch
        {
            // fall through to the system icon
        }
        _cached = SystemIcons.Application;
        return _cached;
    }
}
