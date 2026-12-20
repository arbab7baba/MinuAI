using System.Net;

namespace MinuAI.Core.Gateway;

/// <summary>
/// Reads the proxy from settings on every request, so changing it in the UI takes
/// effect immediately without rebuilding the HttpClient.
/// </summary>
public sealed class SettingsProxy : IWebProxy
{
    private readonly Func<(string Url, bool BypassLocal)> _read;

    public SettingsProxy(Func<(string Url, bool BypassLocal)> read) => _read = read;

    public ICredentials? Credentials { get; set; }

    public Uri? GetProxy(Uri destination)
    {
        var (url, bypassLocal) = _read();
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (bypassLocal && destination.IsLoopback) return null;
        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var proxy) &&
               proxy.Scheme is "http" or "https"
            ? proxy
            : null;
    }

    public bool IsBypassed(Uri host)
    {
        var (url, bypassLocal) = _read();
        if (string.IsNullOrWhiteSpace(url)) return true;
        return bypassLocal && host.IsLoopback;
    }
}
